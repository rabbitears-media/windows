using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Settings;

/// <summary>
/// A household member. AvatarUrl is server-relative, for the page to load through the session's
/// connection; without one the page shows Initial on Color. Invited: an adult who has not joined yet.
/// </summary>
public sealed record MemberRow(Guid Id, string Name, string Initial, string Color, string? AvatarUrl, bool Invited)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Name;
}

/// <summary>An offer to the adult of another household's profile: the profile's name and face, and what the offer says.</summary>
public sealed record OfferRow(Guid Id, string Name, string Text, string Initial, string Color);

/// <summary>An offer of one of the household's profiles as it was sent: the email, and `Robin · Sent Mar 1, 2026 · Expires Mar 31, 2026`.</summary>
public sealed record SentOfferRow(Guid Id, string Email, string Dates);

/// <summary>
/// Settings' Household for an adult: its name, its adults and kids. On the desktop an adult whose
/// own household it is also renames it, answers offers of other households' profiles, withdraws
/// the offers sent of its own, offers one of its profiles, and opens it on the web; an adult only
/// visiting sees the name and who is in it, as on the Xbox. Its offers are read from the replica,
/// which it follows, and its name and members from Me, read again as the replica's household
/// changes. Accepting an offer and renaming are made on the server; an offer declined or
/// withdrawn, or sent with no server to take it, is queued and made here at once.
/// </summary>
public sealed partial class HouseholdSettingsViewModel : ScreenViewModel
{
    public const string Title = "Household";
    public const string NameLabel = "Name";
    public const string RenameText = "Rename";
    public const string AdultsCaption = "Adults";
    public const string KidsCaption = "Kids";
    public const string InvitedText = "Invited";
    public const string OffersCaption = "Pending offers";
    public const string ShareText = "Share a Profile…";
    public const string WebText = "Manage your household on the web";

    private readonly AppSession session;
    private readonly SignedIn signedIn;
    private readonly bool desktop;

    /// <summary>Offers the server said cannot be accepted, or were, until the replica drops them.</summary>
    private readonly HashSet<Guid> gone = [];

    private bool read;

    public HouseholdSettingsViewModel(AppSession session)
    {
        this.session = session;
        signedIn = session.SignedIn ?? throw new InvalidOperationException("No profile is browsing.");
        desktop = session.Client.Name == ClientName.Windows;
        Apply();
        signedIn.MeChanged += Apply;
        if (desktop) FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Household);
        Follow(signedIn.OnReach(() =>
        {
            OnPropertyChanged(nameof(RenameNote));
            RenameCommand.NotifyCanExecuteChanged();
        }));
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
    public partial string Name { get; private set; } = "";

    /// <summary>The Name field; Rename saves it once it differs.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
    public partial string NewName { get; set; } = "";

    /// <summary>On the desktop, the adult's own household: the Name field, offers, Share a Profile and the web link show.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
    public partial bool Manages { get; private set; }

    public ObservableCollection<MemberRow> Adults { get; } = [];

    public ObservableCollection<MemberRow> Kids { get; } = [];

    /// <summary>Offers to the adult, each to accept or decline.</summary>
    public ObservableCollection<OfferRow> ReceivedOffers { get; } = [];

    /// <summary>Offers of the household's profiles, each to withdraw, under <see cref="SentOffersTitle"/>.</summary>
    public ObservableCollection<SentOfferRow> SentOffers { get; } = [];

    /// <summary>`Offers Sent (2)`.</summary>
    [ObservableProperty]
    public partial string SentOffersTitle { get; private set; } = "";

    /// <summary>Pending offers, with its notice and error, shows while there is an offer either way.</summary>
    [ObservableProperty]
    public partial bool ShowsOffers { get; private set; }

    /// <summary>A line to show for a while, as after an offer is sent.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    /// <summary>Why the last answer to an offer failed.</summary>
    [ObservableProperty]
    public partial string? ActionError { get; private set; }

    [ObservableProperty]
    public partial string? RenameError { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
    public partial bool IsRenaming { get; private set; }

    /// <summary>Share a Profile…: there is a profile the adult may offer.</summary>
    [ObservableProperty]
    public partial bool OffersShare { get; private set; }

    /// <summary>The web client's Household, at the server's public address when it names one; null unless managed.</summary>
    [ObservableProperty]
    public partial Uri? WebUrl { get; private set; }

    private bool CanRename => Manages && !IsRenaming && NewName != Name && !signedIn.Offline;

    /// <summary>"Needs the server" by Rename while offline turns it off; else null.</summary>
    public string? RenameNote => Manages && signedIn.Offline ? SignedIn.NeedsServer : null;

    partial void OnManagesChanged(bool value) => OnPropertyChanged(nameof(RenameNote));

    [RelayCommand(CanExecute = nameof(CanRename))]
    public async Task RenameAsync()
    {
        IsRenaming = true;
        try
        {
            var household = await signedIn.Api.Household.PutAsync(new HouseholdNameInput { Name = NewName.Trim() });
            RenameError = null;
            if (household is not null) session.UpdateHousehold(household);
            await CaughtUpAsync();
        }
        catch (Exception e)
        {
            RenameError = Access.Say(e);
        }
        finally
        {
            IsRenaming = false;
        }
    }

    /// <summary>The profile joins the adult's own household. One no longer listed goes silently; one no longer to be had says so.</summary>
    [RelayCommand]
    public async Task AcceptOfferAsync(OfferRow offer)
    {
        try
        {
            await signedIn.Api.Household.Offers[offer.Id].Accept.PostAsync();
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
            Notice = FriendsText.ProfileNoLongerAdded(offer.Name);
        }
        catch (Exception e)
        {
            ActionError = Access.Say(e);
            return;
        }
        gone.Add(offer.Id);
        Changed();
    }

    [RelayCommand]
    public Task DeclineOfferAsync(OfferRow offer) => QueueAsync(queue => queue.DeclineProfileOfferAsync(offer.Id, signedIn.ProfileId));

    [RelayCommand]
    public Task WithdrawOfferAsync(SentOfferRow offer) => QueueAsync(queue => queue.WithdrawProfileOfferAsync(offer.Id, signedIn.ProfileId));

    /// <summary>The Share a Profile form, for a dialog the page opens; an offer sent says so here.</summary>
    public ShareProfileViewModel CreateShareProfile() => new(signedIn, Shareable(), () => Notice = FriendsText.OfferSent);

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        // Me is read again once the replica's household has changed since it was first read.
        if (read) _ = session.RereadAsync();
        read = true;
        if (!Manages)
        {
            ShowOffers([], []);
            return;
        }
        var now = signedIn.Time.GetUtcNow();
        var me = signedIn.ProfileId;
        var (received, sent) = await signedIn.Sync.Replica.ReadAsync(db => (FriendRows.OffersReceived(db, me, now), FriendRows.OffersSent(db, now)));
        if (!cancel.IsCancellationRequested) ShowOffers(received, sent);
    }

    public override void Dispose()
    {
        signedIn.MeChanged -= Apply;
        base.Dispose();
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

    /// <summary>A catch-up brings what the server made of an answer; one that fails is the next pass's.</summary>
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

    private void Apply()
    {
        var me = signedIn.Me;
        var name = me.Household?.Name ?? "";
        if (name != Name) NewName = name;
        Name = name;
        var adult = signedIn.Profile.Kind == AccountKind.Adult;
        var manages = desktop && adult && signedIn.Profile.Present != true;
        if (manages != Manages)
        {
            Manages = manages;
            Changed();
        }
        var members = me.Profiles?.Where(p => p.Id is not null && !string.IsNullOrEmpty(p.Name) && p.RevokedAt is null).ToList() ?? [];
        Adults.Patch([.. members.Where(p => p.Kind == AccountKind.Adult && p.Present != true).Select(Member)], m => m.Id);
        Kids.Patch([.. members.Where(p => p.Kind == AccountKind.Kid).Select(Member)], m => m.Id);
        OffersShare = Manages && Shareable().Count > 0;
        WebUrl = Manages ? Web() : null;
    }

    private void ShowOffers(IReadOnlyList<ReceivedOffer> offers, IReadOnlyList<SentOffer> offered)
    {
        var received = offers.Where(o => !gone.Contains(o.Id)).Select(o => new OfferRow(
            o.Id, o.Profile.Name, $"{o.FromName} offers to share {o.Profile.Name} with your household",
            SessionText.Initial(o.Profile.Name), SessionText.Color(o.Profile.Color, o.Profile.Id))).ToList();
        var sent = offered.Select(o => new SentOfferRow(
            o.Id, o.Email, $"{o.ProfileName} · {FriendsText.Dates(o.CreatedAt, o.ExpiresAt, signedIn.Time)}")).ToList();
        ReceivedOffers.Patch(received, o => o.Id);
        SentOffers.Patch(sent, o => o.Id);
        SentOffersTitle = $"Offers Sent ({sent.Count})";
        ShowsOffers = received.Count > 0 || sent.Count > 0;
    }

    /// <summary>What the adult may offer: kids, themself, and adults whose own household this is.</summary>
    private List<Choice<Guid>> Shareable() =>
        Manages ? [.. session.Profiles.Where(p => p.Kind == AccountKind.Kid || p.Present != true).Select(p => new Choice<Guid>(p.Id!.Value, p.Name!))] : [];

    private Uri Web()
    {
        var endpoint = signedIn.Server.Endpoint;
        var named = Uri.TryCreate(session.Known(endpoint)?.PublicUrl, UriKind.Absolute, out var url)
            && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps) && url.Host.Length > 0;
        var at = (named ? url! : endpoint.MediaBase).ToString().TrimEnd('/');
        return new Uri(at + "/#/preferences/household");
    }

    private static MemberRow Member(Account p) =>
        new(p.Id!.Value, p.Name!, SessionText.Initial(p.Name!), SessionText.Color(p), p.AvatarUrl, p.Pending == true);
}

/// <summary>Share a Profile: one of the household's profiles offered to whoever holds an email, for their own household.</summary>
public sealed partial class ShareProfileViewModel : ObservableObject
{
    public const string Title = "Share a Profile";
    public const string EmailLabel = "Email of an adult in the other household";
    public const string SendText = "Send Offer";

    private readonly SignedIn signedIn;
    private readonly Action sent;

    internal ShareProfileViewModel(SignedIn signedIn, IReadOnlyList<Choice<Guid>> profiles, Action sent)
    {
        this.signedIn = signedIn;
        this.sent = sent;
        Profiles = profiles;
        ProfileId = profiles.Count > 0 ? profiles[0].Value : Guid.Empty;
    }

    /// <summary>The profiles to pick from, by name.</summary>
    public IReadOnlyList<Choice<Guid>> Profiles { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Help))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial Guid ProfileId { get; set; }

    /// <summary>What offering the picked profile does.</summary>
    public string Help => Chosen is { } chosen ? FriendsText.OfferHelp(chosen.Label) : "";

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

    private Choice<Guid>? Chosen => Profiles.FirstOrDefault(p => p.Value == ProfileId);

    private bool CanSend => !IsBusy && Chosen is not null && FriendsText.IsEmail(Email);

    [RelayCommand(CanExecute = nameof(CanSend))]
    public async Task SendAsync()
    {
        IsBusy = true;
        Error = null;
        var (profile, email, me) = (ProfileId, Email.Trim(), signedIn.ProfileId);
        try
        {
            await Sending.SendAsync(signedIn, (db, now) => FriendRows.OfferStands(db, profile, email, now),
                () => signedIn.Api.Household.Offers.PostAsync(new ProfileOfferInput { Id = Guid.CreateVersion7(), ProfileId = profile, Email = email }),
                queue => queue.SendProfileOfferAsync(Guid.CreateVersion7(), profile, email, me));
            sent();
            Done = true;
        }
        catch (ApiFailure f) when (f.Status == 400)
        {
            Error = FriendsText.InvalidEmail;
        }
        catch (ApiFailure f) when (f.Status == 429)
        {
            Error = FriendsText.TooManyOffers;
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
