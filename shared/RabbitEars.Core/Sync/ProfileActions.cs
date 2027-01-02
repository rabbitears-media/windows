using RabbitEars.Api.Models;

namespace RabbitEars.Core.Sync;

/// <summary>A profile's settings, each changed in the replica at once and queued as the setProfilePreferences that changes it on the server.</summary>
public static class ProfileActions
{
    /// <summary>Turns Autoplay on or off for the profile id on every device.</summary>
    public static Task SetAutoplayAsync(this ActionQueue queue, Guid id, bool on, Guid profileId) =>
        queue.SetPreferencesAsync(id, new ProfilePreferences { Autoplay = on }, profileId);

    /// <summary>
    /// Changes what preferences gives, and nothing else, of profile id acting as profileId; an
    /// empty language clears it. A list of Home rows replaces the profile's, numbered in its order,
    /// and a color is mirrored into the profile's card.
    /// </summary>
    public static Task SetPreferencesAsync(this ActionQueue queue, Guid id, ProfilePreferences preferences, Guid profileId)
    {
        // The subtitle mode goes only to a server that lists it, as the action is recorded.
        if (!queue.Lists(Server.ServerFeatures.SubtitleMode)) preferences.SubtitleMode = null;
        var touched = new List<SyncTouched> { ActionQueue.Touch("account", id) };
        if (preferences.Color is not null) touched.Add(ActionQueue.Touch("account_card", id));
        foreach (var row in preferences.HomeRows ?? []) touched.Add(ActionQueue.Touch("home_row", id, Wire(row.Kind)!));
        return queue.ActAsync(profileId, "setProfilePreferences",
            _ => queue.Api.Profiles[id].Preferences.ToPutRequestInformation(preferences),
            touched,
            (db, _) =>
            {
                db.Execute("""
                    UPDATE account SET color = COALESCE(?2, color), hide_kids_content = COALESCE(?3, hide_kids_content),
                        no_autoplay = COALESCE(?4, no_autoplay), skip_forward_seconds = COALESCE(?5, skip_forward_seconds),
                        skip_back_seconds = COALESCE(?6, skip_back_seconds),
                        audio_language = CASE WHEN ?7 IS NULL THEN audio_language ELSE NULLIF(?7, '') END,
                        subtitle_language = CASE WHEN ?8 IS NULL THEN subtitle_language ELSE NULLIF(?8, '') END,
                        no_gravatar = COALESCE(?9, no_gravatar), intro_skip = COALESCE(?10, intro_skip),
                        credits_skip = COALESCE(?11, credits_skip), subtitle_mode = COALESCE(?12, subtitle_mode)
                    WHERE id = ?1
                    """, id, preferences.Color, preferences.HideKidsContent, Not(preferences.Autoplay), preferences.SkipForwardSeconds,
                    preferences.SkipBackSeconds, preferences.AudioLanguage, preferences.SubtitleLanguage, Not(preferences.UseGravatar),
                    Wire(preferences.IntroSkip), Wire(preferences.CreditsSkip), Wire(preferences.SubtitleMode));
                if (preferences.HomeRows is { } rows)
                {
                    db.Execute("DELETE FROM home_row WHERE account_id = ?1", id);
                    for (var position = 0; position < rows.Count; position++)
                        db.Execute("INSERT INTO home_row(account_id, kind, position, enabled) VALUES (?1, ?2, ?3, ?4)",
                            id, Wire(rows[position].Kind), position, rows[position].Enabled != false);
                }
                if (preferences.Color is not null) db.Execute("UPDATE account_card SET color = ?2 WHERE id = ?1", id, preferences.Color);
            });
    }

    private static bool? Not(bool? value) => value is { } flag ? !flag : null;

    /// <summary>An enum as the server names it: its generated name, in lower case.</summary>
    private static string? Wire<T>(T? value) where T : struct, Enum => value?.ToString().ToLowerInvariant();
}
