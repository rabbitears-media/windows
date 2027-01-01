using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Requests;

/// <summary>
/// What the three Requests screens share. Requests are live: nothing here is kept in the replica
/// and no write is queued, so while the server is known to be unreachable the screen shows
/// <see cref="SignedIn.NeedsServer"/> and turns its actions off. Each visit reads again, and while
/// the screen is shown a request event of any change reads it again without a spinner. The screen
/// leaves once Me says requests are off, or the server answers `requests_off`.
/// </summary>
public abstract class RequestsScreenViewModel : ScreenViewModel
{
    protected readonly SignedIn signedIn;
    private readonly SynchronizationContext? context = SynchronizationContext.Current;
    private readonly List<IDisposable> shownFollows = [];
    private bool leaving;

    protected RequestsScreenViewModel(SignedIn signedIn)
    {
        this.signedIn = signedIn;
        signedIn.MeChanged += Check;
        Follow(signedIn.OnReach(Reached));
    }

    /// <summary>Requests are on for the profile and the server can take a withdrawal.</summary>
    public static bool Offered(SignedIn signedIn) => signedIn.Me.Requests == true && signedIn.Features.Has(ServerFeatures.RequestWithdraw);

    /// <summary>Not known offline: the screen's actions are on.</summary>
    public bool Online => !signedIn.Offline;

    /// <summary>"Needs the server" over the screen while offline turns it off; else null.</summary>
    public string? ServerNote => signedIn.Offline ? SignedIn.NeedsServer : null;

    public override Task AppearAsync()
    {
        if (!IsShown)
        {
            // Every visit reads again.
            Changed();
            shownFollows.Add(signedIn.Live.On(EventKind.Request, _ => Changed()));
            shownFollows.Add(signedIn.Live.OnResync(Changed));
        }
        var appear = base.AppearAsync();
        Check();
        return appear;
    }

    public override void Disappear()
    {
        leaving = false;
        Unfollow();
        base.Disappear();
    }

    public override void Dispose()
    {
        signedIn.MeChanged -= Check;
        Unfollow();
        base.Dispose();
    }

    protected sealed override async Task LoadAsync(CancellationToken cancel)
    {
        if (!Offered(signedIn)) return;
        try
        {
            await ReadAsync(cancel);
        }
        catch (ApiFailure f) when (RequestsOff(f))
        {
        }
    }

    /// <summary>Reads what the screen shows from the server.</summary>
    protected abstract Task ReadAsync(CancellationToken cancel);

    /// <summary>Whether f is the server saying requests are off, which Me then follows: the screen leaves.</summary>
    protected bool RequestsOff(ApiFailure f)
    {
        if (f.Code != "requests_off") return false;
        signedIn.Me.Requests = false;
        signedIn.Me = signedIn.Me;
        return true;
    }

    private void Reached()
    {
        OnPropertyChanged(nameof(Online));
        OnPropertyChanged(nameof(ServerNote));
        if (!signedIn.Offline) Changed();
    }

    // Back goes after this visit's own navigation is done, and once more at each screen under it that says requests are off.
    private void Check()
    {
        if (!IsShown || leaving || Offered(signedIn)) return;
        leaving = true;
        void Leave()
        {
            if (IsShown && !Offered(signedIn)) signedIn.Navigator.Back();
        }
        if (context is null) Leave();
        else context.Post(_ => Leave(), null);
    }

    private void Unfollow()
    {
        foreach (var follow in shownFollows) follow.Dispose();
        shownFollows.Clear();
    }
}
