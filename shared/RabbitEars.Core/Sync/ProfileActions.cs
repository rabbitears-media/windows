using RabbitEars.Api.Models;

namespace RabbitEars.Core.Sync;

/// <summary>A profile's settings, each changed in the replica at once and queued as the setProfilePreferences that changes it on the server.</summary>
public static class ProfileActions
{
    /// <summary>Turns Autoplay on or off for the profile id on every device.</summary>
    public static Task SetAutoplayAsync(this ActionQueue queue, Guid id, bool on, Guid profileId) =>
        queue.ActAsync(profileId, "setProfilePreferences",
            _ => queue.Api.Profiles[id].Preferences.ToPutRequestInformation(new ProfilePreferences { Autoplay = on }),
            [ActionQueue.Touch("account", id)],
            (db, _) => db.Execute("UPDATE account SET no_autoplay = ?2 WHERE id = ?1", id, !on));
}
