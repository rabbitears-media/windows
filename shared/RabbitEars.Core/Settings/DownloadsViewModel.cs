using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Settings;

/// <summary>
/// Settings' Downloads: the active profile's downloads and how they are kept, and the space every
/// profile's take on this PC. Each change takes effect as it is made.
/// </summary>
public sealed partial class DownloadsViewModel : ScreenViewModel
{
    public const string Title = "Downloads";
    public const string PlayDownloads = "Play downloads";
    public const string PlayDownloadsDetail = "Play from downloads when possible.";
    public const string AskBig = "Ask before big downloads";
    public const string AskBigDetail = "Over 50 titles or 20% of free space.";
    public const string Everyone = "On this PC, for every profile";
    public const string SpaceTitle = "Space";
    public const string Downloaded = "Downloaded";
    public const string Empty = "Nothing downloaded. Download is beside a title’s Play or in its More menu.";
    public const string TryAgain = "Try Again";
    public const string Remove = "Remove";

    private readonly SignedIn signedIn;
    private readonly DownloadStore store;
    private readonly Guid profile;

    public DownloadsViewModel(SignedIn signedIn)
    {
        this.signedIn = signedIn;
        store = signedIn.Downloads ?? throw new InvalidOperationException("Nothing downloads here.");
        profile = signedIn.ProfileId;
        Heading = $"For {signedIn.Profile.Name}";
        Follow(Following(store, Show));
        Show();
    }

    /// <summary>"For Alex".</summary>
    public string Heading { get; }

    public bool PreferLocal
    {
        get => store.Settings(profile).PreferLocal;
        set => Set(s => s with { PreferLocal = value });
    }

    public bool ConfirmBig
    {
        get => store.Settings(profile).ConfirmBig;
        set => Set(s => s with { ConfirmBig = value });
    }

    /// <summary>A Quality pick per library, by name.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<LibraryQuality> Qualities { get; private set; } = [];

    /// <summary>A Keep watched switch per library but music's, which keeps what was heard.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<LibraryKeep> Keeps { get; private set; } = [];

    /// <summary>"3.2 GB used".</summary>
    [ObservableProperty]
    public partial string SpaceText { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<DownloadRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [RelayCommand]
    private void Retry(DownloadRow row) => store.Retry(store.Request(row.Target, profile) is { } request ? store.Failed(request) : []);

    [RelayCommand]
    private void RemoveRow(DownloadRow row) => store.Remove(row.Target, profile);

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var libraries = await signedIn.Sync.Replica.ReadAsync(db => db.Rows("SELECT id, name, kind FROM library ORDER BY name, id",
            r => (Id: Sql.Id((byte[])r[0]), Name: r.GetString(1), Kind: DownloadStore.KindOfLibrary(r.GetString(2))))
            .Where(l => l.Kind is not null).Select(l => (l.Id, l.Name, Kind: l.Kind!.Value)).ToList());
        Qualities = [.. libraries.Select(l => new LibraryQuality(l.Name, l.Kind == LibraryKind.Music, () => store.Settings(profile).Quality(l.Id, l.Kind),
            quality => Set(s => s with { Qualities = new Dictionary<Guid, DownloadQuality>(s.Qualities) { [l.Id] = quality } })))];
        Keeps = [.. libraries.Where(l => l.Kind != LibraryKind.Music).Select(l => new LibraryKeep(l.Name, () => store.Settings(profile).Keeps(l.Id, l.Kind),
            keep => Set(s => s with { Keep = new Dictionary<Guid, bool>(s.Keep) { [l.Id] = keep } })))];
        Show();
    }

    private void Set(Func<DownloadSettings, DownloadSettings> change)
    {
        store.SetSettings(profile, change(store.Settings(profile)));
        OnPropertyChanged(nameof(PreferLocal));
        OnPropertyChanged(nameof(ConfirmBig));
    }

    /// <summary>The space used and each request as the store holds it now.</summary>
    private void Show()
    {
        SpaceText = $"{MediaText.FileSize(store.UsedBytes)} used";
        Rows = [.. store.Requests(profile).Select(r => new DownloadRow(r.Target, r.Target.Name,
            $"{MediaText.FileSize(store.SizeBytes(r))} · {DownloadText.Label(r.Quality)} · {store.StateText(r)}", store.Failed(r).Count > 0))];
        IsEmpty = Rows.Count == 0;
    }

    private static IDisposable Following(DownloadStore store, Action show)
    {
        store.Changed += show;
        return new Unfollow(() => store.Changed -= show);
    }

    private sealed class Unfollow(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
}

/// <summary>One request in the Downloaded list: "Lantern", "2.1 GB · 1080p · On this device".</summary>
public sealed record DownloadRow(KeepTarget Target, string Name, string Detail, bool CanRetry)
{
    public string RemoveName => $"Remove {Name}";
}

/// <summary>"Quality: Movies" and its pick: Original or AAC 256 for music, else the picture sizes.</summary>
public sealed partial class LibraryQuality : ObservableObject
{
    private readonly Action<DownloadQuality> set;

    public LibraryQuality(string library, bool music, Func<DownloadQuality> get, Action<DownloadQuality> set)
    {
        this.set = set;
        Title = $"Quality: {library}";
        Choices = DownloadText.Choices(music);
        Labels = [.. Choices.Select(DownloadText.Label)];
        Selected = Math.Max(0, Choices.ToList().IndexOf(get()));
    }

    public string Title { get; }

    public IReadOnlyList<DownloadQuality> Choices { get; }

    public IReadOnlyList<string> Labels { get; }

    [ObservableProperty]
    public partial int Selected { get; set; }

    partial void OnSelectedChanged(int value)
    {
        if (value >= 0 && value < Choices.Count) set(Choices[value]);
    }
}

/// <summary>"Keep watched: TV" and its switch.</summary>
public sealed partial class LibraryKeep : ObservableObject
{
    private readonly Action<bool> set;

    public LibraryKeep(string library, Func<bool> get, Action<bool> set)
    {
        this.set = set;
        Title = $"Keep watched: {library}";
        Keeps = get();
    }

    public string Title { get; }

    [ObservableProperty]
    public partial bool Keeps { get; set; }

    partial void OnKeepsChanged(bool value) => set(value);
}
