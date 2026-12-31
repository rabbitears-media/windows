using CommunityToolkit.Mvvm.ComponentModel;

namespace RabbitEars.Core.Session;

/// <summary>Where the app is, from launch to sign-out; each app shows one root screen per phase.</summary>
public enum Phase
{
    Starting,
    Server,
    Unencrypted,
    SignIn,
    Link,
    Household,
    Who,
    Ready,
    Mismatched,
    Unreachable,
}

/// <summary>The app from launch to sign-out: which server, the device's sign-in and the active profile.</summary>
public sealed partial class AppSession(ClientInfo client, IAppStore store) : ObservableObject
{
    [ObservableProperty]
    public partial Phase Phase { get; private set; }

    public ClientInfo Client => client;

    /// <summary>The signed-in state while Ready.</summary>
    public SignedIn? SignedIn { get; private set; }

    public IAppStore Store => store;

    public Task LaunchAsync()
    {
        Phase = Phase.Server;
        return Task.CompletedTask;
    }
}
