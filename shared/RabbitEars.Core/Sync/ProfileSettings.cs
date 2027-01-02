using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Sync;

/// <summary>
/// What the replica holds of each profile's settings, which include this device's unsent changes,
/// laid over a Me the server answered.
/// </summary>
internal static class ProfileSettings
{
    private sealed record Row(
        string? Color, bool Hide, bool Stopped, bool NoGravatar, int? Forward, int? Back, SkipMode? Intro, SkipMode? Credits,
        string? Audio, string? Subtitle, IReadOnlyList<HomeRowSetting>? HomeRows, SubtitleMode? Mode = null);

    /// <summary>
    /// Replaces in me's account and each profile that has a row in the replica its color, Autoplay,
    /// skip seconds and modes, languages and Home rows, and an adult's Hide kids' content and Use
    /// Gravatar; a profile the replica lacks, or a replica with nothing yet, keeps the server's.
    /// </summary>
    internal static async Task LayOverAsync(Me me, Replica replica)
    {
        var people = new[] { me.Account }.Concat(me.Profiles ?? []).OfType<Account>().Where(p => p.Id is not null).ToList();
        Dictionary<Guid, Row> rows;
        try
        {
            rows = await replica.ReadAsync(db => Read(db, [.. people.Select(p => p.Id!.Value).Distinct()])).ConfigureAwait(false);
        }
        catch (ReplicaException)
        {
            return;
        }
        foreach (var person in people)
            if (rows.TryGetValue(person.Id!.Value, out var row)) LayOver(person, row);
    }

    private static Dictionary<Guid, Row> Read(SqliteConnection db, IReadOnlyList<Guid> ids) =>
        db.Rows($"""
            SELECT id, color, hide_kids_content, no_autoplay, no_gravatar, skip_forward_seconds, skip_back_seconds, intro_skip,
                credits_skip, audio_language, subtitle_language, subtitle_mode FROM account WHERE {ReplicaRows.InIds("id", "?1")}
            """,
            r => (Id: ReplicaRows.Id(r, "id")!.Value, Row: new Row(
                ReplicaRows.Text(r, "color"), ReplicaRows.Long(r, "hide_kids_content") == 1, ReplicaRows.Long(r, "no_autoplay") == 1,
                ReplicaRows.Long(r, "no_gravatar") == 1, (int?)ReplicaRows.Long(r, "skip_forward_seconds"), (int?)ReplicaRows.Long(r, "skip_back_seconds"),
                ReplicaRows.Known<SkipMode>(ReplicaRows.Text(r, "intro_skip")), ReplicaRows.Known<SkipMode>(ReplicaRows.Text(r, "credits_skip")),
                ReplicaRows.Text(r, "audio_language"), ReplicaRows.Text(r, "subtitle_language"), null,
                ReplicaRows.Known<SubtitleMode>(ReplicaRows.Text(r, "subtitle_mode")))),
            ReplicaRows.Json(ids))
        .ToDictionary(r => r.Id, r => r.Row with { HomeRows = Rows(HomeRows.Settings(db, r.Id)) });

    /// <summary>The kinds this build knows, in the profile's order; one it does not is left out.</summary>
    private static List<HomeRowSetting> Rows(IEnumerable<HomeSetting>? settings) =>
        [.. (settings ?? []).Select(s => (Kind: ReplicaRows.Known<HomeRowSetting_kind>(s.Kind), s.Enabled)).Where(s => s.Kind is not null)
            .Select(s => new HomeRowSetting { Kind = s.Kind, Enabled = s.Enabled })];

    private static void LayOver(Account profile, Row row)
    {
        // As the server's shown color: none of its own wears the palette's for its id.
        profile.Color = row.Color ?? SessionText.Color(null, profile.Id);
        profile.Autoplay = !row.Stopped;
        profile.SkipForwardSeconds = row.Forward ?? profile.SkipForwardSeconds;
        profile.SkipBackSeconds = row.Back ?? profile.SkipBackSeconds;
        profile.IntroSkip = row.Intro ?? profile.IntroSkip;
        profile.CreditsSkip = row.Credits ?? profile.CreditsSkip;
        profile.HomeRows = [.. row.HomeRows!];
        profile.AudioLanguage = row.Audio;
        profile.SubtitleLanguage = row.Subtitle;
        profile.SubtitleMode = row.Mode ?? profile.SubtitleMode;
        if (profile.Kind != AccountKind.Adult) return;
        profile.HideKidsContent = row.Hide;
        profile.UseGravatar = !row.NoGravatar;
        // Off here at once; on again waits for the server to say where the picture is.
        if (row.NoGravatar) profile.AvatarUrl = null;
    }
}
