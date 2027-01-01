using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Kiota.Abstractions.Serialization;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Browse;

/// <summary>
/// The server's Home answer as this device keeps it and shows it: kept per server and profile in the
/// replica's queue file, and laid over the replica on every showing, so a change made here shows
/// before the server has it.
/// </summary>
internal static class HomeAnswer
{
    /// <summary>The kinds in the server's order, which a kind in a watch-rows answer is placed by in the kept one.</summary>
    private static readonly HomeRowKind[] Order =
        [HomeRowKind.Continue_watching, HomeRowKind.Next_up, HomeRowKind.On_now, HomeRowKind.Occasion, HomeRowKind.Recently_added, HomeRowKind.New_videos];

    internal static string Key(Guid profile, string server) => $"home {profile} {server}";

    internal static async Task<byte[]> EncodeAsync(Home home) => Encoding.UTF8.GetBytes(await KiotaJsonSerializer.SerializeAsStringAsync(home).ConfigureAwait(false));

    /// <summary>The answer kept, or null when none is or it does not read.</summary>
    internal static async Task<Home?> DecodeAsync(byte[]? kept)
    {
        if (kept is null) return null;
        try
        {
            return await KiotaJsonSerializer.DeserializeAsync(Encoding.UTF8.GetString(kept), Home.CreateFromDiscriminatorValue).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// answer's rows of kinds replaced by fresh's, each placed by its kind's order among the rest,
    /// or gone when fresh has none of it.
    /// </summary>
    internal static Home Patched(Home answer, IEnumerable<HomeRow> fresh, IReadOnlyCollection<HomeRowKind> kinds)
    {
        static int Place(HomeRowKind? kind) => kind is { } known ? Array.IndexOf(Order, known) : Order.Length;
        var rows = (answer.Rows ?? []).Where(r => r.Kind is not { } kind || !kinds.Contains(kind)).ToList();
        foreach (var row in fresh.Where(r => r.Kind is { } kind && kinds.Contains(kind)))
        {
            var at = rows.FindIndex(r => Place(r.Kind) > Place(row.Kind));
            rows.Insert(at < 0 ? rows.Count : at, row);
        }
        return new Home { Rows = rows };
    }

    /// <summary>
    /// rows laid over the replica, as <see cref="Laid"/> reads it; with the replica unread, as it is
    /// less its empty rows.
    /// </summary>
    internal static async Task<List<HomeRow>> LaidAsync(Replica replica, Guid profile, List<HomeRow> rows)
    {
        var ids = rows.SelectMany(r => r.Entries ?? []).Select(e => e.Item?.Id ?? e.Video?.Id).OfType<Guid>().ToHashSet();
        try
        {
            return Laid(rows, await replica.ReadAsync(db => HomeRows.Read(db, profile, ids)).ConfigureAwait(false));
        }
        catch (Exception e) when (e is ReplicaException or SqliteException)
        {
            return [.. rows.Where(r => r.Entries is { Count: > 0 })];
        }
    }

    /// <summary>
    /// rows in the profile's order without the kinds it turned off, each entry whose title or video
    /// it may no longer open, or whose title is of a kind this build does not know, dropped and a
    /// row left empty with them, and the replica's watch state standing over the entry's where newer.
    /// Changes entries in place.
    /// </summary>
    internal static List<HomeRow> Laid(IEnumerable<HomeRow> rows, HomeLocal local)
    {
        foreach (var row in rows) row.Entries = [.. (row.Entries ?? []).Where(e => Lay(e, local))];
        return [.. Arranged(rows, local.Settings).Where(r => r.Entries is { Count: > 0 })];
    }

    private static bool Lay(HomeEntry entry, HomeLocal local)
    {
        if (entry.Item is { } item)
        {
            if (item.Id is not { } id || item.Kind is null || !local.Open.Contains(id)) return false;
            if (local.States.TryGetValue(id, out var state) && (entry.WatchState is not { } kept || Changed(state) > Changed(kept))) entry.WatchState = state;
        }
        else if (entry.Video is { } video)
        {
            if (video.Id is not { } id || !local.Open.Contains(id)) return false;
            if (local.States.TryGetValue(id, out var state))
            {
                video.Watched = state.Watched;
                video.PositionMs = state.PositionMs;
                video.LastPlayedAt = state.LastPlayedAt;
                video.WatchStep = WatchSteps.Title(state.Watched == true, state.PositionMs ?? 0, video.DurationMs);
            }
        }
        return true;
    }

    private static DateTimeOffset Changed(WatchState state) => state.ChangedAt ?? DateTimeOffset.MinValue;

    /// <summary>
    /// rows in the order settings give, without the kinds they turn off; Continue watching, which
    /// they do not place, stays first, and a kind's rows, as an occasion's, keep their order. With no
    /// settings, rows as they are.
    /// </summary>
    internal static List<HomeRow> Arranged(IEnumerable<HomeRow> rows, IReadOnlyList<HomeSetting>? settings)
    {
        if (settings is null) return [.. rows];
        var place = new Dictionary<string, int>();
        for (var i = 0; i < settings.Count; i++) place.TryAdd(settings[i].Kind, i);
        var off = settings.Where(s => !s.Enabled).Select(s => s.Kind).ToHashSet();
        return [.. rows.Select((row, i) => (Row: row, Kind: row.Kind?.ToString().ToLowerInvariant() ?? "", Index: i))
            .Where(r => !off.Contains(r.Kind))
            .OrderBy(r => place.GetValueOrDefault(r.Kind, -1)).ThenBy(r => r.Index)
            .Select(r => r.Row)];
    }
}
