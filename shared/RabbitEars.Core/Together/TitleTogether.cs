using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Api.WatchTogether.Item;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Together;

/// <summary>
/// Watch Together on one title, before its player: More's Watch Together opens a lobby (Open), Join
/// joins the open one, Leave leaves it, and a member sees the lobby and Play Together. A member
/// follows the shared state with held polls while shown and opens the player once it plays or
/// everyone is waited for; hidden any other way, this device leaves, as Leave does. A device in
/// none hears of new ones through watch_together events. For a kid, the server lists only those on
/// titles the kid may see.
/// </summary>
public sealed partial class TitleTogether : ObservableObject, IDisposable
{
    private readonly SignedIn signedIn;
    private readonly List<IDisposable> follows = [];
    private WatchTogether? current;
    private WatchTogether? invite;
    private CancellationTokenSource? following;
    private Action? release;
    private readonly Func<Guid, Guid?>? audioFor;
    private bool shown;
    // Gone into the player, which leaves when it closes.
    private bool playing;

    /// <summary>On itemId, or on nothing yet (null): nothing to open or join until Target names one.</summary>
    /// <param name="audioFor">The audio track a start of a title carries into the player, as the details page picked it.</param>
    public TitleTogether(SignedIn signedIn, Guid? itemId, Func<Guid, Guid?>? audioFor = null)
    {
        this.signedIn = signedIn;
        this.audioFor = audioFor;
        ItemId = itemId;
        CanOpen = itemId is not null;
        follows.Add(signedIn.Live.On(EventKind.Watch_together, _ => Heard()));
        follows.Add(signedIn.Live.OnResync(Heard));
    }

    /// <summary>
    /// On what a details page's Play plays, as it loads and changes: the movie or episode itself, a
    /// show's or season's next up, nothing while nothing plays.
    /// </summary>
    public static TitleTogether For(SignedIn signedIn, ItemViewModel details) =>
        For(signedIn, details, () => PlayTarget(details), item => item == details.ItemId ? details.TogetherAudioTrackId : null);

    /// <summary>
    /// On what a page's Play plays, as playTarget reads it each time the page changes: a collection's,
    /// playlist's or channel's, which a Watch Together there plays alone, outside the page's place.
    /// </summary>
    public static TitleTogether For(SignedIn signedIn, INotifyPropertyChanged page, Func<Guid?> playTarget, Func<Guid, Guid?>? audioFor = null)
    {
        var together = new TitleTogether(signedIn, playTarget(), audioFor);
        PropertyChangedEventHandler retarget = (_, _) => together.Target(playTarget());
        page.PropertyChanged += retarget;
        together.release = () => page.PropertyChanged -= retarget;
        return together;
    }

    private static Guid? PlayTarget(ItemViewModel details) =>
        !details.CanPlay ? null : details.Kind is DetailKind.Movie or DetailKind.Episode ? details.ItemId : details.NextUp?.Id;

    public Guid? ItemId { get; private set; }

    /// <summary>Now on itemId: this device leaves the one on the title before, as hiding does, unless it went into its player.</summary>
    public void Target(Guid? itemId)
    {
        if (itemId == ItemId) return;
        var wasShown = shown;
        Disappear();
        ItemId = itemId;
        invite = null;
        Receive(null);
        if (wasShown) _ = AppearAsync();
    }

    /// <summary>This device is in the title's open one: Play is Play Together, and Leave shows.</summary>
    [ObservableProperty]
    public partial bool InSync { get; private set; }

    /// <summary>A member of one nobody has played yet: the lobby shows in place of the details actions.</summary>
    [ObservableProperty]
    public partial bool InLobby { get; private set; }

    /// <summary>None to join and none this device is in: More offers Watch Together (OpenCommand).</summary>
    [ObservableProperty]
    public partial bool CanOpen { get; private set; } = true;

    /// <summary>"Join Helga" while one on the title is open to join; null otherwise.</summary>
    [ObservableProperty]
    public partial string? JoinLabel { get; private set; }

    /// <summary>"In sync with Helga and Jason", or "Watch Together" alone in it; null outside one.</summary>
    [ObservableProperty]
    public partial string? SyncLabel { get; private set; }

    /// <summary>"Watch Together · 3 here", over the lobby; null outside one.</summary>
    [ObservableProperty]
    public partial string? LobbyHeading { get; private set; }

    /// <summary>Why the last action failed, as the server says it; null after one that succeeds.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>Each person in it, earliest first, this device as "You".</summary>
    public ObservableCollection<MemberRow> Members { get; } = [];

    /// <summary>A play button's label: Play Together while in one, else label.</summary>
    public string PlayLabel(string label) => InSync ? TogetherText.PlayTogether : label;

    private Guid Me => signedIn.ProfileId;

    /// <summary>The page shows: lists the title's open ones, and follows the one this device is in.</summary>
    public async Task AppearAsync()
    {
        shown = true;
        playing = false;
        await RefreshAsync();
    }

    /// <summary>The page hides: this device leaves the one it is in, unless it went into its player.</summary>
    public void Disappear()
    {
        shown = false;
        StopFollowing();
        if (playing || current?.Id is not { } id) return;
        Receive(null);
        _ = QuitAsync(id);
    }

    private void Heard()
    {
        if (shown && current is null) _ = RefreshAsync();
    }

    /// <summary>Keeps what shows when the server can't say; the next event asks again.</summary>
    private async Task RefreshAsync()
    {
        if (ItemId is not { } itemId) return;
        try
        {
            var page = await signedIn.Api.WatchTogether.GetAsync(q => q.QueryParameters.ItemId = itemId);
            if (itemId != ItemId) return;
            var open = (page?.Items ?? []).Where(w => w.Status != WatchTogetherStatus.Ended && w.Id is not null).ToList();
            var mine = open.FirstOrDefault(w => TogetherText.IsMember(w, Me));
            invite = mine is null ? open.FirstOrDefault() : null;
            Receive(mine);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
        }
    }

    /// <summary>The state of the one this device is in, or null for none.</summary>
    private void Receive(WatchTogether? next)
    {
        if (next is not null && (next.Status == WatchTogetherStatus.Ended || !TogetherText.IsMember(next, Me))) next = null;
        if (next is not null && current is not null && current.Id == next.Id && next.Version < current.Version) return;
        current = next;
        if (next is not null) invite = null;
        InSync = next is not null;
        InLobby = next?.Started == false;
        CanOpen = next is null && invite is null && ItemId is not null;
        JoinLabel = next is null && invite is not null ? TogetherText.JoinLabel(invite, Me) : null;
        SyncLabel = next is null ? null : TogetherText.SyncLabel(next, Me);
        LobbyHeading = next is null ? null : TogetherText.LobbyHeading(next, Me);
        Members.Patch(next is null ? [] : TogetherText.Members(next, Me), m => m.Key);
        if (next is null || !shown) return;
        // Another member's play, or joining one that plays, takes this member into the player, as waiting for everyone does.
        if (next.Playing == true || next.Hold is not null)
        {
            playing = true;
            StopFollowing();
            var target = next.ItemId ?? ItemId!.Value;
            signedIn.Navigator.Go(new PlayerRoute(new PlayRequest(target)
            {
                WatchTogetherId = next.Id,
                AudioTrackId = audioFor?.Invoke(target),
                PositionMs = next.Hold?.PositionMs ?? next.PositionMs,
            }));
            return;
        }
        if (following is null)
        {
            var cancel = (following = new CancellationTokenSource()).Token;
            _ = FollowAsync(cancel);
        }
    }

    private void StopFollowing()
    {
        following?.Cancel();
        following = null;
    }

    /// <summary>Held polls for each change while a member; a failed one waits longer each time, up to 15 s.</summary>
    private async Task FollowAsync(CancellationToken cancel)
    {
        var retry = WatchTogetherSync.RetryFirst;
        try
        {
            while (!cancel.IsCancellationRequested && current is { Id: { } id } held)
            {
                try
                {
                    var next = await signedIn.Api.WatchTogether[id].GetAsync(q =>
                    {
                        q.QueryParameters.AfterVersion = held.Version;
                        q.QueryParameters.Waits = true;
                    }, cancel);
                    if (cancel.IsCancellationRequested) return;
                    retry = WatchTogetherSync.RetryFirst;
                    if (next is null) continue;
                    Receive(next);
                    if (next.Version == held.Version) await Task.Delay(TimeSpan.FromSeconds(1), signedIn.Time, cancel);
                }
                catch (ApiFailure f) when (f.NotFound)
                {
                    // Ended, or this profile may no longer see its title.
                    Receive(null);
                    await RefreshAsync();
                    // A list that still names this device a member is asked again only after a wait.
                    await Task.Delay(retry, signedIn.Time, cancel);
                    retry = retry * 2 < WatchTogetherSync.RetryAtMost ? retry * 2 : WatchTogetherSync.RetryAtMost;
                }
                catch (ApiFailure f) when (f.SignedOut || f.DeviceLocked)
                {
                    return;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    await Task.Delay(retry, signedIn.Time, cancel);
                    retry = retry * 2 < WatchTogetherSync.RetryAtMost ? retry * 2 : WatchTogetherSync.RetryAtMost;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (following?.Token == cancel) following = null;
        }
    }

    /// <summary>Opens a lobby on the title; opening takes the profile out of any other.</summary>
    [RelayCommand]
    private Task OpenAsync() => ItemId is { } itemId
        ? ActAsync(() => signedIn.Api.WatchTogether.PostAsync(new WatchTogetherInput { ItemId = itemId }))
        : Task.CompletedTask;

    [RelayCommand]
    private Task JoinAsync() => invite?.Id is { } id ? JoinAsync(id) : Task.CompletedTask;

    /// <summary>Joins on this device, which waits for everyone.</summary>
    internal Task JoinAsync(Guid id) => ActAsync(() => signedIn.Api.WatchTogether[id].Join.PostAsync(q => q.QueryParameters.Waits = true));

    /// <summary>Play Together: every member starts at the shared position, each opening its player.</summary>
    [RelayCommand]
    private Task PlayTogetherAsync() => current is { Id: { } id } wt
        ? ActAsync(() => signedIn.Api.WatchTogether[id].State.PutAsync(new WatchTogetherStateInput { Playing = true, PositionMs = wt.PositionMs ?? 0 },
            q => q.QueryParameters.Waits = true))
        : Task.CompletedTask;

    /// <summary>Takes this device out; the rest go on, and the last to leave ends it.</summary>
    [RelayCommand]
    private async Task LeaveAsync()
    {
        if (current?.Id is not { } id) return;
        StopFollowing();
        Receive(null);
        await QuitAsync(id);
        await RefreshAsync();
    }

    /// <summary>A failed request still leaves: the server drops a member that stops polling.</summary>
    private async Task QuitAsync(Guid id)
    {
        try
        {
            await signedIn.Api.WatchTogether[id].DeleteAsync(q => q.QueryParameters.Scope = DeleteScopeQueryParameterType.Self);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
        }
    }

    private async Task ActAsync(Func<Task<WatchTogether?>> request)
    {
        var target = ItemId;
        try
        {
            var next = await request();
            // An answer about the title before Target moved on.
            if (target != ItemId) return;
            Error = null;
            Receive(next);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Error = ScreenViewModel.Describe(e);
        }
    }

    public void Dispose()
    {
        release?.Invoke();
        release = null;
        StopFollowing();
        foreach (var follow in follows) follow.Dispose();
        follows.Clear();
    }
}
