using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Settings;

/// <summary>One option of a picker: Value is what is saved, and the row's id.</summary>
public sealed record Choice<T>(T Value, string Label);

/// <summary>A Home row after Continue watching, in the profile's order, with whether Home shows it.</summary>
public sealed record HomeRowChoice(HomeRowSetting_kind Kind, string Label, bool Enabled)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Label;
}

public sealed record AboutRow(string Label, string Value)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Words.List([Label, Value]);
}

/// <summary>
/// Settings for the profile browsing: its preferences, each made in the replica as it changes and
/// queued for the server, offline too; what this device remembers; and the adult's account. On the
/// desktop it also holds the section shown beside the list, <see cref="Pane"/>, and the screen of a
/// section with a page of its own. Reads again whenever the session's Me changes, and Me again
/// whenever the replica's household does, as after a change made on another device.
/// </summary>
public sealed partial class SettingsViewModel : ScreenViewModel
{
    public const string HomeRowsNote = "Drag a row to move it. Continue watching is always first.";
    public const string AutoplayDetail = "Play what’s up next 10 seconds after a title ends.";
    public const string HideKidsContentDetail = "Leave movies, shows and channels for kids out of your browsing.";
    public const string IntroDetail = "What the player does in a title’s intro, once the server has found it.";
    public const string CreditsDetail = "What the player does in the credits; skipping credits that run to the end goes on to what’s up next.";
    public const string LinkTvDetail = "Sign in a TV with the code it shows.";
    public const string LeaveTitle = "Leave this household?";
    public const string LeaveMessage = "You stay in your own household, and nothing of yours is deleted.";

    public static readonly IReadOnlyList<Choice<int>> SkipChoices = [.. new[] { 10, 20, 30, 60 }.Select(s => new Choice<int>(s, $"{s} seconds"))];

    public static readonly IReadOnlyList<Choice<SkipMode>> IntroChoices = Modes("Intro");

    public static readonly IReadOnlyList<Choice<SkipMode>> CreditsChoices = Modes("Credits");

    public static readonly IReadOnlyList<Choice<string>> Colors = [.. SessionText.Palette.Select(c => new Choice<string>(c, $"Color {c}"))];

    internal const string UnknownHomeRows = "Home has a row this version of the app doesn’t know. Update the app to change Home’s rows.";

    private static readonly HomeRowSetting_kind[] DefaultRows = Enum.GetValues<HomeRowSetting_kind>();

    private readonly AppSession session;
    private readonly SignedIn signedIn;
    private bool applying;
    private bool unknownRows;
    private bool read;
    private int saves;
    private Task saving = Task.CompletedTask;

    public SettingsViewModel(AppSession session)
    {
        this.session = session;
        signedIn = session.SignedIn ?? throw new InvalidOperationException("No profile is browsing.");
        var device = SessionText.Device(session.Client);
        DeviceTitle = session.Client.Name == ClientName.Windows ? "This device" : $"This {device}";
        RememberDetail = $"Open as the last profile used on this {device}, without Who’s watching.";
        Apply();
        signedIn.MeChanged += Apply;
        // A request or an offer received or answered elsewhere changes what Friends and Household count.
        if (session.Client.Name == ClientName.Windows) FollowReplica(signedIn.Sync.Replica, ReplicaGroup.Household);
    }

    internal static List<AboutRow> AboutRows(AppSession session, ServerEndpoint endpoint) =>
    [
        new("App", session.Client.AppVersion),
        new("Server", session.NameOf(endpoint)),
        new("Server address", endpoint.Encrypted ? endpoint.Display : $"{endpoint.Display} (not encrypted)"),
        new("Server version", session.VersionOf(endpoint) ?? "Unknown"),
        new("Built for API", ClientInfo.ApiVersion),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Initial))]
    public partial string ProfileName { get; private set; } = "";

    /// <summary>The avatar preview's picture, server-relative; without one it shows Initial on Color.</summary>
    [ObservableProperty]
    public partial string? AvatarUrl { get; private set; }

    public string Initial => SessionText.Initial(ProfileName);

    /// <summary>Hide kids' content, This device, Downloads, Password and Link a TV are an adult's.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersChangePassword), nameof(OffersLinkTv), nameof(Sections))]
    public partial bool IsAdult { get; private set; }

    [ObservableProperty]
    public partial bool Autoplay { get; set; }

    [ObservableProperty]
    public partial bool HideKidsContent { get; set; }

    [ObservableProperty]
    public partial int SkipForwardSeconds { get; set; }

    [ObservableProperty]
    public partial int SkipBackSeconds { get; set; }

    /// <summary>Intros and Credits show only where the server finds them.</summary>
    [ObservableProperty]
    public partial bool ShowsSegments { get; private set; }

    [ObservableProperty]
    public partial SkipMode IntroSkip { get; set; }

    [ObservableProperty]
    public partial SkipMode CreditsSkip { get; set; }

    /// <summary>A language code, or empty for the title's own default.</summary>
    [ObservableProperty]
    public partial string AudioLanguage { get; set; } = "";

    [ObservableProperty]
    public partial string SubtitleLanguage { get; set; } = "";

    /// <summary>When the player shows subtitles the viewer has not chosen.</summary>
    [ObservableProperty]
    public partial SubtitleMode SubtitleMode { get; set; } = SubtitleMode.Foreign;

    /// <summary>Show subtitles is offered: the server has the setting.</summary>
    public bool OffersSubtitleMode => signedIn.Features.Has(ServerFeatures.SubtitleMode);

    public static IReadOnlyList<Choice<SubtitleMode>> SubtitleModes { get; } =
        [new(SubtitleMode.Always, "Always"), new(SubtitleMode.Foreign, "For foreign speech"), new(SubtitleMode.Never, "Never")];

    /// <summary>Default, then the languages of the library's audio tracks, by name.</summary>
    public ObservableCollection<Choice<string>> AudioLanguages { get; } = [];

    public ObservableCollection<Choice<string>> SubtitleLanguages { get; } = [];

    public ObservableCollection<HomeRowChoice> HomeRows { get; } = [];

    /// <summary>The profile's monogram color, `#RRGGBB`.</summary>
    [ObservableProperty]
    public partial string Color { get; set; } = "";

    /// <summary>Use Gravatar shows for an adult where the server offers it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsColors))]
    public partial bool OffersGravatar { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsColors))]
    public partial bool UseGravatar { get; set; }

    /// <summary>The colors show unless the Gravatar stands in for the monogram.</summary>
    public bool ShowsColors => !(OffersGravatar && UseGravatar);

    /// <summary>Why the last change was not saved, which is put back, or why leaving the household failed.</summary>
    [ObservableProperty]
    public partial string? SaveError { get; private set; }

    /// <summary>PIN…, on the desktop: an adult of the device household sets their own.</summary>
    [ObservableProperty]
    public partial bool OffersPin { get; private set; }

    /// <summary>Leave this household…, on the desktop: the adult browsing only visits it.</summary>
    [ObservableProperty]
    public partial bool OffersLeave { get; private set; }

    /// <summary>Delete account…, on the desktop, for an adult.</summary>
    [ObservableProperty]
    public partial bool OffersDeleteAccount { get; private set; }

    /// <summary>Admin, on the desktop, for an adult who administers the server: its admin pages in the browser; null otherwise.</summary>
    [ObservableProperty]
    public partial Uri? AdminUrl { get; private set; }

    /// <summary>Friends, on the desktop, for an adult.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Sections))]
    public partial bool OffersFriends { get; private set; }

    /// <summary>Household, for an adult with a household to show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Sections))]
    public partial bool OffersHousehold { get; private set; }

    /// <summary>On the desktop, the count of friend requests waiting on the adult, beside Friends; null at none.</summary>
    [ObservableProperty]
    public partial string? FriendsBadge { get; private set; }

    /// <summary>Friends as a screen reader names it: `Friends, 2 waiting` while requests wait.</summary>
    [ObservableProperty]
    public partial string FriendsLabel { get; private set; } = "Friends";

    /// <summary>On the desktop, the count of profile offers waiting on the adult whose own household it is, beside Household; null at none.</summary>
    [ObservableProperty]
    public partial string? HouseholdBadge { get; private set; }

    /// <summary>Household as a screen reader names it: `Household, 1 waiting` while offers wait.</summary>
    [ObservableProperty]
    public partial string HouseholdLabel { get; private set; } = "Household";

    /// <summary>The installed app's version, shown beside What's new.</summary>
    public string AppVersion => session.Client.AppVersion;

    /// <summary>`This device` on the desktop, as on a Mac, or `This Xbox`: Remember profile and Skip PIN.</summary>
    public string DeviceTitle { get; }

    public string RememberDetail { get; }

    public const string SkipPinDetail = "Don’t ask for that profile’s PIN when Rabbit Ears opens.";

    [ObservableProperty]
    public partial bool RememberProfile { get; set; }

    /// <summary>Shown under Remember profile while it is on.</summary>
    [ObservableProperty]
    public partial bool SkipPin { get; set; }

    public bool OffersChangePassword => IsAdult && session.Client.Name == ClientName.Windows;

    public bool OffersLinkTv => IsAdult && session.Client.Name == ClientName.Windows;

    /// <summary>
    /// The sections the desktop lists, in three groups: Downloads for an adult where this device
    /// downloads, Friends and Household where offered, and This device for an adult; a kid's middle
    /// group is Account alone.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<SettingsSection>> Sections
    {
        get
        {
            List<SettingsSection> browsing = [SettingsSection.Browsing];
            if (IsAdult && signedIn.Downloads is not null) browsing.Add(SettingsSection.Downloads);
            browsing.Add(SettingsSection.Playback);
            List<SettingsSection> account = [SettingsSection.Account];
            if (IsAdult)
            {
                if (OffersFriends) account.Add(SettingsSection.Friends);
                if (OffersHousehold) account.Add(SettingsSection.Household);
                account.Add(SettingsSection.Device);
            }
            return [browsing, account, [SettingsSection.Credits, SettingsSection.Troubleshooting, SettingsSection.WhatsNew]];
        }
    }

    /// <summary>The section shown beside the list on the desktop; one no longer listed gives way to Browsing.</summary>
    [ObservableProperty]
    public partial SettingsSection Pane { get; set; }

    /// <summary>
    /// The route and screen of <see cref="Pane"/> where it is a page of its own (Downloads, Friends,
    /// Household, Credits, Troubleshooting, What's new), set before Pane's change is told; null for the
    /// sections this view model shows. This view model disposes the screen.
    /// </summary>
    public Route? PaneRoute { get; private set; }

    public ScreenViewModel? PaneScreen { get; private set; }

    /// <summary>A section's name, in the list and over its page.</summary>
    public string SectionTitle(SettingsSection section) => section switch
    {
        SettingsSection.Browsing => "Browsing",
        SettingsSection.Downloads => DownloadsViewModel.Title,
        SettingsSection.Playback => "Playback",
        SettingsSection.Account => "Account",
        SettingsSection.Friends => FriendsViewModel.Title,
        SettingsSection.Household => HouseholdSettingsViewModel.Title,
        SettingsSection.Device => DeviceTitle,
        SettingsSection.Credits => CreditsViewModel.Title,
        SettingsSection.Troubleshooting => TroubleshootingViewModel.Title,
        SettingsSection.WhatsNew => WhatsNewViewModel.Title,
        _ => throw new ArgumentOutOfRangeException(nameof(section)),
    };

    /// <summary>The Change password form, for a dialog the page opens.</summary>
    public ChangePasswordViewModel CreateChangePassword() => new(signedIn);

    /// <summary>The Link a TV form, for a dialog the page opens.</summary>
    public LinkTvViewModel CreateLinkTv() => new(signedIn);

    /// <summary>The PIN… form, for a dialog the page opens.</summary>
    public OwnPinViewModel CreatePin() => new(session);

    /// <summary>The Delete account… confirmation, for a dialog the page opens.</summary>
    public DeleteAccountViewModel CreateDeleteAccount() => new(session);

    /// <summary>Leaves the household once the page has asked <see cref="LeaveTitle"/>.</summary>
    [RelayCommand]
    public async Task LeaveAsync()
    {
        SaveError = null;
        try
        {
            await session.LeaveHouseholdAsync();
        }
        catch (Exception e)
        {
            SaveError = Access.Say(e);
        }
    }

    public void OpenHousehold() => signedIn.Navigator.Go(new HouseholdSettingsRoute());

    public void OpenCredits() => signedIn.Navigator.Go(new CreditsRoute());

    public void OpenTroubleshooting() => signedIn.Navigator.Go(new TroubleshootingRoute());

    public void OpenWhatsNew() => signedIn.Navigator.Go(new WhatsNewRoute());

    [RelayCommand]
    public void ToggleHomeRow(HomeRowChoice row) => SaveHomeRows(rows => rows.Select(r => r.Kind == row.Kind ? r with { Enabled = !r.Enabled } : r).ToList());

    [RelayCommand]
    public void MoveHomeRowUp(HomeRowChoice row) => Move(row, -1);

    [RelayCommand]
    public void MoveHomeRowDown(HomeRowChoice row) => Move(row, 1);

    /// <summary>Saves Home's rows in the order a drag on the page has left <see cref="HomeRows"/>.</summary>
    [RelayCommand]
    public void SaveHomeRowOrder() => SaveHomeRows(rows => rows);

    /// <summary>A section's own screen is hidden with Settings, as its page is left with Settings' page.</summary>
    public override void Disappear()
    {
        PaneScreen?.Disappear();
        base.Disappear();
    }

    /// <summary>
    /// What waits on Friends and Household, counted in the replica, and Default and the library's
    /// track languages; a server that does not answer leaves Default and the profile's own. Me is
    /// read again once the replica's household has changed since it was first read.
    /// </summary>
    protected override async Task LoadAsync(CancellationToken cancel)
    {
        if (read) _ = session.RereadAsync();
        read = true;
        var desktop = session.Client.Name == ClientName.Windows;
        var (me, now) = (signedIn.ProfileId, signedIn.Time.GetUtcNow());
        var countFriends = desktop && OffersFriends;
        var countOffers = desktop && OffersHousehold && signedIn.Profile.Present != true;
        var (requests, offers) = await signedIn.Sync.Replica.ReadAsync(db =>
            (countFriends ? FriendRows.Received(db, me, now).Count : 0, countOffers ? FriendRows.OffersReceived(db, me, now).Count : 0));
        if (countFriends)
        {
            FriendsBadge = requests > 0 ? $"{requests}" : null;
            FriendsLabel = requests > 0 ? $"Friends, {requests} waiting" : "Friends";
        }
        if (countOffers)
        {
            HouseholdBadge = offers > 0 ? $"{offers}" : null;
            HouseholdLabel = offers > 0 ? $"Household, {offers} waiting" : "Household";
        }
        TrackLanguages? languages = null;
        try
        {
            languages = await signedIn.Api.TrackLanguages.GetAsync(cancellationToken: cancel);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The pickers still offer Default and what the profile has.
        }
        FillLanguages(languages);
    }

    public override void Dispose()
    {
        signedIn.MeChanged -= Apply;
        PaneScreen?.Dispose();
        base.Dispose();
    }

    partial void OnPaneChanged(SettingsSection value)
    {
        PaneScreen?.Dispose();
        PaneRoute = value switch
        {
            SettingsSection.Downloads => new DownloadsRoute(),
            SettingsSection.Friends => new FriendsRoute(),
            SettingsSection.Household => new HouseholdSettingsRoute(),
            SettingsSection.Credits => new CreditsRoute(),
            SettingsSection.Troubleshooting => new TroubleshootingRoute(),
            SettingsSection.WhatsNew => new WhatsNewRoute(),
            _ => null,
        };
        PaneScreen = PaneRoute is { } route ? Screens.Create(route, session) : null;
    }

    partial void OnAutoplayChanged(bool value) => Save(new ProfilePreferences { Autoplay = value });

    partial void OnHideKidsContentChanged(bool value) => Save(new ProfilePreferences { HideKidsContent = value });

    partial void OnSkipForwardSecondsChanged(int value) => Save(new ProfilePreferences { SkipForwardSeconds = value });

    partial void OnSkipBackSecondsChanged(int value) => Save(new ProfilePreferences { SkipBackSeconds = value });

    partial void OnIntroSkipChanged(SkipMode value) => Save(new ProfilePreferences { IntroSkip = value });

    partial void OnCreditsSkipChanged(SkipMode value) => Save(new ProfilePreferences { CreditsSkip = value });

    partial void OnAudioLanguageChanged(string value) => Save(new ProfilePreferences { AudioLanguage = value });

    partial void OnSubtitleLanguageChanged(string value) => Save(new ProfilePreferences { SubtitleLanguage = value });

    partial void OnSubtitleModeChanged(SubtitleMode value) => Save(new ProfilePreferences { SubtitleMode = value });

    partial void OnColorChanged(string value) => Save(new ProfilePreferences { Color = value.ToUpperInvariant() });

    partial void OnUseGravatarChanged(bool value) => Save(new ProfilePreferences { UseGravatar = value });

    partial void OnRememberProfileChanged(bool value)
    {
        if (!applying) session.Memory = session.Memory with { Remember = value };
    }

    partial void OnSkipPinChanged(bool value)
    {
        if (!applying) session.Memory = session.Memory with { SkipPin = value };
    }

    /// <summary>Shows the profile as Me now has it; the preferences wait while one of them is being saved.</summary>
    private void Apply()
    {
        var profile = signedIn.Profile;
        var settled = Volatile.Read(ref saves) == 0;
        applying = true;
        try
        {
            ProfileName = profile.Name ?? "";
            AvatarUrl = profile.AvatarUrl;
            IsAdult = profile.Kind == AccountKind.Adult;
            ShowsSegments = signedIn.Me.SkipSegments == true;
            OffersGravatar = IsAdult && signedIn.Me.Gravatar == true;
            var desktop = session.Client.Name == ClientName.Windows;
            OffersPin = desktop && IsAdult && profile.Present != true;
            OffersLeave = desktop && IsAdult && profile.Present == true;
            OffersDeleteAccount = desktop && IsAdult;
            // As media is reached: plain http on the server's own network, which a browser opens without the pinned key.
            AdminUrl = desktop && IsAdult && profile.IsAdmin == true ? new Uri(signedIn.Server.Endpoint.MediaBase, "/admin/") : null;
            OffersFriends = desktop && IsAdult;
            OffersHousehold = IsAdult && signedIn.Me.Household is not null;
            if (!Sections.Any(group => group.Contains(Pane))) Pane = SettingsSection.Browsing;
            var memory = session.Memory;
            RememberProfile = memory.Remember;
            SkipPin = memory.SkipPin;
            var rows = profile.HomeRows ?? [.. DefaultRows.Select(k => new HomeRowSetting { Kind = k, Enabled = true })];
            unknownRows = rows.Any(r => r.Kind is null);
            if (settled) ApplyPreferences(profile, rows);
            FillLanguages(null);
        }
        finally
        {
            applying = false;
        }
    }

    private void ApplyPreferences(Account profile, List<HomeRowSetting> rows)
    {
        Autoplay = profile.Autoplay ?? true;
        HideKidsContent = profile.HideKidsContent == true;
        SkipForwardSeconds = profile.SkipForwardSeconds ?? 10;
        SkipBackSeconds = profile.SkipBackSeconds ?? 10;
        IntroSkip = profile.IntroSkip ?? SkipMode.Button;
        CreditsSkip = profile.CreditsSkip ?? SkipMode.Button;
        AudioLanguage = profile.AudioLanguage ?? "";
        SubtitleLanguage = profile.SubtitleLanguage ?? "";
        SubtitleMode = profile.SubtitleMode ?? SubtitleMode.Foreign;
        Color = SessionText.Color(profile).ToUpperInvariant();
        UseGravatar = profile.UseGravatar ?? true;
        ShowHomeRows(rows);
    }

    private void ShowHomeRows(List<HomeRowSetting> rows) =>
        HomeRows.Patch([.. rows.Where(r => r.Kind is not null).Select(r => new HomeRowChoice(r.Kind!.Value, RowLabel(r.Kind.Value), r.Enabled != false))], r => r.Kind);

    private TrackLanguages? languages;

    private void FillLanguages(TrackLanguages? fresh)
    {
        languages = fresh ?? languages;
        AudioLanguages.Patch(LanguageChoices(languages?.Audio, AudioLanguage), c => c.Value);
        SubtitleLanguages.Patch(LanguageChoices(languages?.Subtitle, SubtitleLanguage), c => c.Value);
    }

    private static List<Choice<string>> LanguageChoices(List<string>? codes, string current) =>
        [new("", "Default"), .. (codes ?? []).Append(current).Where(c => c.Length > 0).Distinct().Select(c => new Choice<string>(c, Languages.Name(c))).OrderBy(c => c.Label, StringComparer.CurrentCulture)];

    private void Move(HomeRowChoice row, int by) => SaveHomeRows(rows =>
    {
        var at = rows.FindIndex(r => r.Kind == row.Kind);
        if (at < 0 || at + by < 0 || at + by >= rows.Count) return rows;
        (rows[at], rows[at + by]) = (rows[at + by], rows[at]);
        return rows;
    });

    /// <summary>Refused while the profile has a row this build does not know, which a save would drop.</summary>
    private void SaveHomeRows(Func<List<HomeRowChoice>, List<HomeRowChoice>> change)
    {
        if (unknownRows)
        {
            SaveError = UnknownHomeRows;
            // A row a drag has moved goes back.
            ShowHomeRows(signedIn.Profile.HomeRows ?? []);
            return;
        }
        var rows = change([.. HomeRows]);
        HomeRows.Patch(rows, r => r.Kind);
        Save(new ProfilePreferences { HomeRows = [.. rows.Select(r => new HomeRowSetting { Kind = r.Kind, Enabled = r.Enabled })] });
    }

    /// <summary>Queues in the order changed, each made in the replica at once; Me is then read again with it laid over.</summary>
    private void Save(ProfilePreferences preferences)
    {
        if (applying) return;
        Interlocked.Increment(ref saves);
        saving = SaveAfterAsync(saving, preferences);
    }

    private async Task SaveAfterAsync(Task before, ProfilePreferences preferences)
    {
        await before;
        SaveError = null;
        try
        {
            await signedIn.Sync.Queue.SetPreferencesAsync(signedIn.ProfileId, preferences, signedIn.ProfileId);
        }
        catch (Exception e)
        {
            SaveError = Describe(e);
        }
        // Once the last one is in, Me shows them all, or puts back one that could not be made.
        if (Interlocked.Decrement(ref saves) == 0) await session.RereadAsync();
    }

    private static string RowLabel(HomeRowSetting_kind kind) => kind switch
    {
        HomeRowSetting_kind.Next_up => "Next up",
        HomeRowSetting_kind.On_now => "On now",
        HomeRowSetting_kind.Occasion => "Occasions",
        HomeRowSetting_kind.Recently_added => "Recently added",
        _ => "New from your channels",
    };

    private static IReadOnlyList<Choice<SkipMode>> Modes(string kind) =>
        [new(SkipMode.Button, $"Show Skip {kind}"), new(SkipMode.Auto, "Skip automatically"), new(SkipMode.Off, "Off")];
}
