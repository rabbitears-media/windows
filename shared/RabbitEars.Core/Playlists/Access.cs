using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Playlists;

internal static class Access
{
    /// <summary>Only an adult makes, edits and shares stations and playlists; a kid only reads.</summary>
    public static bool IsAdult(this SignedIn signedIn) => signedIn.Profile.Kind == AccountKind.Adult;

    /// <summary>Every item of a paged listing, one page after another.</summary>
    public static async Task<List<T>> AllAsync<T>(Func<int, Task<(List<T>? Items, int? Next)>> page)
    {
        var all = new List<T>();
        var offset = 0;
        while (true)
        {
            var (items, next) = await page(offset);
            all.AddRange(items ?? []);
            // A server that does not advance would loop for good.
            if (next is not { } at || at <= offset) return all;
            offset = at;
        }
    }

    /// <summary>The first <paramref name="max"/> characters (Unicode scalars), as the server counts a name.</summary>
    public static string Truncate(string text, int max)
    {
        var runes = text.EnumerateRunes().Take(max + 1).ToList();
        return runes.Count <= max ? text : string.Concat(runes.Take(max));
    }

    /// <summary>A failure as a screen that writes says it: a refusal made before queuing in its own words, an unanswered call as the references say it.</summary>
    public static string Say(Exception e) => e switch
    {
        PlaylistRefusalException or WatchRefusalException => e.Message,
        HttpRequestException or TimeoutException or TaskCanceledException => AppSession.CantReach,
        _ => ScreenViewModel.Describe(e),
    };

    public static IReadOnlyList<FieldFailure> FieldsOf(Exception e) => e is ApiFailure f ? f.Fields : [];
}
