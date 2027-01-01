using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Together;

/// <summary>
/// The banner over every screen but the player that offers the newest open Watch Together this
/// device is not in: "Helga and Jason are in a Watch Together for Dune." with Join and Dismiss. It
/// asks again on every watch_together event and resync; the shell calls RefreshAsync as it shows
/// a profile and disposes it at a change of profile.
/// </summary>
public sealed partial class WatchTogetherBanner : ObservableObject, IDisposable
{
    private readonly SignedIn signedIn;
    private readonly List<IDisposable> follows = [];
    // Dismissed on this device until the app quits.
    private readonly HashSet<Guid> dismissed = [];
    private List<WatchTogether> open = [];
    private WatchTogether? shown;
    private int asked;

    public WatchTogetherBanner(SignedIn signedIn)
    {
        this.signedIn = signedIn;
        follows.Add(signedIn.Live.On(EventKind.Watch_together, e => _ = RefreshAsync()));
        follows.Add(signedIn.Live.OnResync(() => _ = RefreshAsync()));
    }

    /// <summary>"Helga and Jason are in a Watch Together for Dune."; null hides the banner.</summary>
    [ObservableProperty]
    public partial string? Text { get; private set; }

    /// <summary>Why Join failed, as the server says it; the shell shows it as a message.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>Each person in it, earliest first, with their picture.</summary>
    public ObservableCollection<MemberRow> Faces { get; } = [];

    /// <summary>Lists what the profile finds now; offline, or on a failure, what shows stays.</summary>
    public async Task RefreshAsync()
    {
        if (signedIn.Offline) return;
        var mine = ++asked;
        try
        {
            var page = await signedIn.Api.WatchTogether.GetAsync();
            if (mine != asked) return;
            open = page?.Items ?? [];
            Pick();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
        }
    }

    [RelayCommand]
    private void Dismiss()
    {
        if (shown?.Id is { } id) dismissed.Add(id);
        Pick();
    }

    /// <summary>Joins the one shown on this device, which waits for everyone, and opens the title's details, where it plays.</summary>
    [RelayCommand]
    private async Task JoinAsync()
    {
        if (shown is not { Id: { } id } before) return;
        // Cleared first, so the same failure twice still tells the shell.
        Error = null;
        try
        {
            var joined = await signedIn.Api.WatchTogether[id].Join.PostAsync(q => q.QueryParameters.Waits = true);
            open = [.. open.Select(w => w.Id == id && joined is not null ? joined : w)];
            Pick();
            var title = joined ?? before;
            if (title.ItemId is { } item) signedIn.Navigator.Go(title.Kind == WatchTogetherKind.Video ? new VideoRoute(item) : new ItemRoute(item));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Error = ScreenViewModel.Describe(e);
        }
    }

    /// <summary>The newest open one of a status and kind this client knows, not dismissed, with no member on this device.</summary>
    private void Pick()
    {
        shown = open.FirstOrDefault(w => w.Id is { } id && w.Status is WatchTogetherStatus.Waiting or WatchTogetherStatus.Joined && w.Kind is not null
            && !dismissed.Contains(id) && w.Members?.Any(m => m.ThisDevice == true) != true);
        Text = shown is null ? null : TogetherText.Banner(shown, signedIn.ProfileId);
        Faces.Patch(shown is null ? [] : TogetherText.Members(shown, signedIn.ProfileId), m => m.Key);
    }

    public void Dispose()
    {
        foreach (var follow in follows) follow.Dispose();
        follows.Clear();
    }
}
