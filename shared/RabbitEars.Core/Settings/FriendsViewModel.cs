using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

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
/// Settings' Friends, the adult's own: requests received to accept or decline, friends to remove,
/// and requests sent to withdraw; Add Friend sends one by email. Only what the server lists to the
/// adult shows, and nothing says whether an email belongs to anyone. Follows household events.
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

    // listFriends' largest page; a friends list runs to a few pages at most.
    private const int PageSize = 200;
    private const int MaxPages = 10;

    private readonly SignedIn signedIn;

    public FriendsViewModel(SignedIn signedIn)
    {
        this.signedIn = signedIn;
        FollowLive(signedIn.Live, EventKind.Household, _ => true);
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
    public Task AcceptAsync(FriendRequestRow request) => ActAsync(async () =>
    {
        try
        {
            await signedIn.Api.FriendRequests[request.Id].Accept.PostAsync();
        }
        catch (ApiFailure f) when (f.NotFound)
        {
        }
        catch (ApiFailure f) when (f.Status == 409)
        {
            Notice = FriendsText.NoLongerAdded;
        }
    });

    [RelayCommand]
    public Task DeclineAsync(FriendRequestRow request) => ActAsync(() => signedIn.Api.FriendRequests[request.Id].DeleteAsync());

    [RelayCommand]
    public Task WithdrawAsync(SentRequestRow request) => ActAsync(() => signedIn.Api.FriendRequests[request.Id].DeleteAsync());

    /// <summary>Ends the friendship once the page has asked <see cref="FriendsText.RemoveTitle"/>.</summary>
    [RelayCommand]
    public Task RemoveAsync(FriendRow friend) => ActAsync(() => signedIn.Api.Friends[friend.Id].DeleteAsync());

    /// <summary>The Add Friend form, for a dialog the page opens; a request sent says so here.</summary>
    public AddFriendViewModel CreateAddFriend() => new(signedIn, () =>
    {
        Notice = FriendsText.Sent;
        Changed();
    });

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var requests = signedIn.Api.FriendRequests.GetAsync(cancellationToken: cancel);
        var friends = new List<Account>();
        for (var page = 0; page < MaxPages; page++)
        {
            var answer = await signedIn.Api.Friends.GetAsync(q =>
            {
                q.QueryParameters.Limit = PageSize;
                q.QueryParameters.Offset = friends.Count;
            }, cancel);
            friends.AddRange(answer?.Items ?? []);
            if (answer?.NextOffset is null) break;
        }
        Show(await requests, friends);
    }

    private void Show(FriendRequestList? requests, List<Account> friends)
    {
        var now = signedIn.Time.GetUtcNow();
        Received.Patch([.. (requests?.Incoming ?? []).Where(r => r.Id is not null && !string.IsNullOrEmpty(r.FromName)).Select(r =>
            new FriendRequestRow(r.Id!.Value, r.FromName!, SessionText.Initial(r.FromName!), SessionText.Color(r.FromColor, r.FromProfileId), r.FromAvatarUrl))], r => r.Id);
        Friends.Patch([.. friends.Where(f => f.Id is not null && !string.IsNullOrEmpty(f.Name)).Select(f =>
            new FriendRow(f.Id!.Value, f.Name!, SessionText.Initial(f.Name!), SessionText.Color(f), f.AvatarUrl, f.Email,
                f.FriendsSince is { } since ? FriendsText.Friendship(since, now) : null))], f => f.Id);
        var sent = (requests?.Outgoing ?? []).Where(r => r.Id is not null).Select(r =>
            new SentRequestRow(r.Id!.Value, r.Email ?? "", FriendsText.Dates(r.CreatedAt, r.ExpiresAt, signedIn.Time))).ToList();
        Sent.Patch(sent, r => r.Id);
        SentTitle = $"Sent ({sent.Count})";
    }

    private async Task ActAsync(Func<Task> act)
    {
        try
        {
            await act();
            ActionError = null;
        }
        catch (Exception e)
        {
            ActionError = Describe(e);
        }
        Changed();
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
        try
        {
            await signedIn.Api.FriendRequests.PostAsync(new FriendRequestInput { Email = Email.Trim() });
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
}
