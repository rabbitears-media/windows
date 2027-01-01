using RabbitEars.Api;
using RabbitEars.Api.Models;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Live;
using RabbitEars.Core.Server;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Session;

/// <summary>What every screen behind sign-in works with: the server, as the active profile.</summary>
public sealed class SignedIn
{
    public required ServerConnection Server { get; init; }

    public RabbitEarsApiClient Api => Server.Api;

    /// <summary>What an action that needs the server says while <see cref="Offline"/> turns it off.</summary>
    public const string NeedsServer = "Needs the server";

    /// <summary>
    /// Known offline: the last request to end got no answer. This alone turns off what needs the
    /// server; before the server first answers nothing is known and everything stays on.
    /// </summary>
    public bool Offline => Server.Reached == false;

    /// <summary>The server answered the last request to end: false before its first answer this launch, and offline.</summary>
    public bool Answered => Server.Reached == true;

    /// <summary>
    /// Whether Play, Resume or Start over of item can start now: every Play asks this. Offline, only
    /// a title kept on this device plays.
    /// </summary>
    public bool Plays(Guid item) => !Offline || Downloads?.Holds(item) == true;

    /// <summary>Calls changed, on the UI context, each time <see cref="Offline"/> or <see cref="Answered"/> changes, until disposed.</summary>
    public IDisposable OnReach(Action changed)
    {
        Server.ReachedChanged += changed;
        return new Unfollow(() => Server.ReachedChanged -= changed);
    }

    private sealed class Unfollow(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    /// <summary>The server's replica, its queue and engine: screens read and write through it, as the active profile, its <see cref="Replica.Viewer"/>.</summary>
    public required SyncSession Sync { get; init; }

    public required ServerFeatures Features { get; init; }

    /// <summary>The device's downloads, attached to this session; null where nothing downloads, as on Xbox.</summary>
    public DownloadStore? Downloads { get; init; }

    /// <summary>The device's Me as last read; replaced when the household or the active profile changes.</summary>
    public required Me Me
    {
        get;
        set
        {
            field = value;
            MeChanged?.Invoke();
        }
    }

    /// <summary>Raised each time Me is replaced, as after a household change made elsewhere or a profile's preferences saved.</summary>
    public event Action? MeChanged;

    public Guid ProfileId => Me.ActiveProfileId ?? throw new InvalidOperationException("Me names no active profile.");

    public Account Profile => Me.Profiles?.FirstOrDefault(p => p.Id == ProfileId)
        ?? throw new InvalidOperationException("The active profile is not among Me's profiles.");

    public required LiveEvents Live { get; init; }

    public required Navigator Navigator { get; init; }

    public required IAppStore Store { get; init; }

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>The zone the server keeps station days and hours in, as it last named it; the device's when it names none.</summary>
    public TimeZoneInfo ServerZone
    {
        get => field ?? Time.LocalTimeZone;
        set;
    }

    /// <summary>The splash over the start of browsing, which Home says it is ready to; none under test.</summary>
    public LaunchProgress? Launching { get; init; }

    /// <summary>Where a screen reports a field it could not read or a failure nothing expected.</summary>
    public ErrorReporter Reporter { get; init; } = new();

    /// <summary>The authority of the address signed in at, which what this device keeps per server is keyed by wherever the server is reached now.</summary>
    internal string? Identity { get; init; }

    internal string ServerIdentity => Identity ?? Server.Endpoint.BaseUri.Authority;
}
