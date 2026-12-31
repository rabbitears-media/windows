using RabbitEars.Core.Session;

namespace RabbitEars.Core.Settings;

/// <summary>
/// What this device keeps for the profile browsing, as a sort order or a last tab, under a name of
/// the caller's; each profile on each server has its own.
/// </summary>
public sealed class ProfileValues(SignedIn signedIn)
{
    public string? Get(string name) => signedIn.Store.Get(Key(name));

    /// <summary>Null forgets it.</summary>
    public void Set(string name, string? value) => signedIn.Store.Set(Key(name), value);

    private string Key(string name) => $"profile {signedIn.Server.Endpoint.BaseUri.Authority} {signedIn.ProfileId} {name}";
}
