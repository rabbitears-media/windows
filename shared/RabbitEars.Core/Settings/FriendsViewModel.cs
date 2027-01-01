using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Settings;

/// <summary>
/// A request to the adult from another: their name and face. AvatarUrl is server-relative; without
/// one the page shows Initial on Color.
/// </summary>
public sealed record FriendRequestRow(Guid Id, string Name, string Initial, string Color, string? AvatarUrl);

/// <summary>A friend: their face, email, and `Friends 12d`.</summary>
public sealed record FriendRow(Guid Id, string Name, string Initial, string Color, string? AvatarUrl, string? Email, string? Since);

/// <summary>A request the adult sent, as they wrote it: the email, and `Sent Mar 1, 2026 · Expires Mar 31, 2026`.</summary>
public sealed record SentRequestRow(Guid Id, string Email, string Dates);

/// <summary>
/// Settings' Friends, the adult's own, read from the replica: requests received to accept or
/// decline, friends to remove, and requests sent to withdraw; Add Friend sends one by email. What
/// the replica holds of the adult is what shows, and nothing says whether an email belongs to
/// anyone. Accepting is made on the server, as it does not replay; every other change is queued and
/// made here at once. Reads again whenever the replica's household changes.
/// </summary>
public sealed partial class FriendsViewModel : ScreenViewModel
{
    public const string Title = "Friends";
    public const string AddText = "Add Friend…";
    public const string RequestsCaption = "Requests";
    public const string FriendsCaption = "Friends";
    public const string RemoveText = "Remove Friend";
    public const string RemoveButton = "Remove";
    public const string WithdrawText = "Withdraw";

    private readonly SignedIn signedIn;

    /// <summary>Requests the server said cannot be accepted, or were, until the replica drops them.</summary>
    private readonly HashSet<Guid> gone = [];

    public FriendsViewModel(SignedIn signedIn)
    {
        this.signedIn = signedIn;
        FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Household);
        Follow(signedIn.OnReach(() =>
        {
            OnPropertyChanged(nameof(Online));
            OnPropertyChanged(nameof(ServerNote));
        }));
    }

    /// <summary>Not known offline: the page's actions are on.</summary>
    public bool Online => !signedIn.Offline;

    /// <summary>"Needs the server" over the page while offline turns it off; else null.</summary>
    public string? ServerNote => signedIn.Offline ? SignedIn.NeedsServer : null;

    public ObservableCollection<FriendRequestRow> Received { get; } = [];

    public ObservableCollection<FriendRow> Friends { get; } = [];

    /// <summary>Requests sent, under <see cref="SentTitle"/>.</summary>
    public ObservableCollection<SentRequestRow> Sent { get; } = [];

    /// <summary>`Sent (2)`.</summary>
    [ObservableProperty]
    public partial string SentTitle { get; private set; } = "";

    /// <summary>A line to show for a while, as after a request is sent.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    /// <summary>Why the last answer, withdrawal or removal failed.</summary>
    [ObservableProperty]
    public partial string? ActionError { get; private set; }

    /// <summary>They are friends. One no longer listed goes silently; one who can no longer be a friend says so.</summary>
    [RelayCommand]
    public async Task AcceptAsync(FriendRequestRow request)
    {
        try
        {
            await signedIn.Api.FriendRequests[request.Id].Accept.PostAsync();
            ActionError = null;
            await CaughtUpAsync();
        }
        catch (ApiFailure f) when (f.NotFound)
        {
            ActionError = null;
        }
        catch (ApiFailure f) when (f.Status == 409)
        {
            ActionError = null;
            Notice = FriendsText.NoLongerAdded;
        }
        catch (Exception e)
        {
            ActionError = Access.Say(e);
            return;
        }
        gone.Add(request.Id);
        Changed();
    }

    [RelayCommand]
    public Task DeclineAsync(FriendRequestRow request) => QueueAsync(queue => queue.DeclineFriendRequestAsync(request.Id, signedIn.ProfileId));

    [RelayCommand]
    public Task WithdrawAsync(SentRequestRow request) => QueueAsync(queue => queue.WithdrawFriendRequestAsync(request.Id, signedIn.ProfileId));

    /// <summary>Ends the friendship once the page has asked <see cref="FriendsText.RemoveTitle"/>.</summary>
    [RelayCommand]
    public Task RemoveAsync(FriendRow friend) => QueueAsync(queue => queue.DeleteFriendAsync(friend.Id, signedIn.ProfileId));

    /// <summary>The Add Friend form, for a dialog the page opens; a request sent says so here.</summary>
    public AddFriendViewModel CreateAddFriend() => new(signedIn, () => Notice = FriendsText.Sent);

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var now = signedIn.Time.GetUtcNow();
        var me = signedIn.ProfileId;
        var (requests, friends, sent) = await signedIn.Sync.Replica.ReadAsync(db =>
            (FriendRows.Received(db, me, now), FriendRows.Friends(db, me), FriendRows.Sent(db, me, now)));
        if (cancel.IsCancellationRequested) return;
        Received.Patch([.. requests.Where(r => !gone.Contains(r.Id)).Select(r =>
            new FriendRequestRow(r.Id, r.From.Name, SessionText.Initial(r.From.Name), SessionText.Color(r.From.Color, r.From.Id), FriendsText.Avatar(r.From)))], r => r.Id);
        Friends.Patch([.. friends.Select(f =>
            new FriendRow(f.Person.Id, f.Person.Name, SessionText.Initial(f.Person.Name), SessionText.Color(f.Person.Color, f.Person.Id), FriendsText.Avatar(f.Person), f.Email,
                f.Since is { } since ? FriendsText.Friendship(since, now) : null))], f => f.Id);
        Sent.Patch([.. sent.Select(r => new SentRequestRow(r.Id, r.Email, FriendsText.Dates(r.CreatedAt, r.ExpiresAt, signedIn.Time)))], r => r.Id);
        SentTitle = $"Sent ({sent.Count})";
    }

    /// <summary>A catch-up brings the friendship an accepted request made; one that fails is the next pass's.</summary>
    private async Task CaughtUpAsync()
    {
        try
        {
            await signedIn.Sync.Engine.CatchUpAsync();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The follow loop catches up again.
        }
    }

    private async Task QueueAsync(Func<ActionQueue, Task> act)
    {
        try
        {
            await act(signedIn.Sync.Queue);
            ActionError = null;
        }
        catch (Exception e)
        {
            ActionError = Describe(e);
        }
    }
}

/// <summary>
/// A request or an offer sent as Friends sends it: nothing when an equal one of the household
/// stands, else the server asked first, and the queue when it does not answer.
/// </summary>
internal static class Sending
{
    /// <summary>stands reads the replica for an equal live one; post asks the server; queue makes it here and queues it.</summary>
    internal static async Task SendAsync(SignedIn signedIn, Func<SqliteConnection, DateTimeOffset, bool> stands, Func<Task> post, Func<ActionQueue, Task> queue)
    {
        var now = signedIn.Time.GetUtcNow();
        var stood = false;
        try
        {
            stood = await signedIn.Sync.Replica.ReadAsync(db => stands(db, now));
        }
        catch (ReplicaException)
        {
            // Nothing to compare with before a snapshot: the server decides.
        }
        if (stood) return;
        try
        {
            await post();
        }
        catch (Exception e) when (ActionQueue.Unreached(e))
        {
            await queue(signedIn.Sync.Queue);
            return;
        }
        try
        {
            await signedIn.Sync.Engine.CatchUpAsync();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The follow loop catches up again.
        }
    }
}

/// <summary>Add Friend: one email; every send the server takes closes it with the same line.</summary>
public sealed partial class AddFriendViewModel : ObservableObject
{
    public const string Title = "Add Friend";
    public const string EmailLabel = "Email";
    public const string SendText = "Send Request";

    private readonly SignedIn signedIn;
    private readonly Action sent;

    internal AddFriendViewModel(SignedIn signedIn, Action sent)
    {
        this.signedIn = signedIn;
        this.sent = sent;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial string Email { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Shown under the email field.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>Sent: the page closes the dialog.</summary>
    [ObservableProperty]
    public partial bool Done { get; private set; }

    private bool CanSend => !IsBusy && FriendsText.IsEmail(Email);

    [RelayCommand(CanExecute = nameof(CanSend))]
    public async Task SendAsync()
    {
        IsBusy = true;
        Error = null;
        var email = Email.Trim();
        var me = signedIn.ProfileId;
        try
        {
            await Sending.SendAsync(signedIn, (db, now) => FriendRows.RequestStands(db, me, email, now), () => PostAsync(email),
                queue => queue.SendFriendRequestAsync(Guid.CreateVersion7(), email, me));
            sent();
            Done = true;
        }
        catch (ApiFailure f) when (f.Status == 400)
        {
            Error = FriendsText.InvalidEmail;
        }
        catch (ApiFailure f) when (f.Status == 429)
        {
            Error = FriendsText.TooMany;
        }
        catch (Exception e)
        {
            Error = ScreenViewModel.Describe(e);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>A client id in use is the only conflict, so one more under a new id is taken, whatever it answers.</summary>
    private async Task PostAsync(string email)
    {
        try
        {
            await signedIn.Api.FriendRequests.PostAsync(new FriendRequestInput { Id = Guid.CreateVersion7(), Email = email });
        }
        catch (ApiFailure f) when (f.Status == 409)
        {
            try
            {
                await signedIn.Api.FriendRequests.PostAsync(new FriendRequestInput { Id = Guid.CreateVersion7(), Email = email });
            }
            catch (ApiFailure again) when (again.Status == 409)
            {
            }
        }
    }
}
