using Microsoft.UI.Xaml.Controls;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>
/// Asks for a playlist's name; a new playlist also asks its kind and whether it is smart. Primary runs
/// <c>submit</c> (kind, name) unless Smart is checked: it returns why that failed, which the dialog
/// shows and stays open for, or null when done. After ShowAsync, read <see cref="PlaylistName"/>,
/// <see cref="Kind"/> and <see cref="Smart"/>. A new playlist's kind starts at <c>kind</c> when given.
/// </summary>
public sealed partial class NameDialog : ContentDialog
{
    private readonly Func<PlaylistKind, string, Task<string?>> submit;

    public NameDialog(string title, string confirm, string name, bool isNew, Func<PlaylistKind, string, Task<string?>> submit, PlaylistKind? kind = null)
    {
        this.submit = submit;
        IsNew = isNew;
        AsksKind = isNew && kind is null;
        // Rules need the server: offline, Smart is off and says so.
        Online = App.Session.SignedIn?.Offline != true;
        InitializeComponent();
        Title = title;
        PrimaryButtonText = confirm;
        NameBox.Text = name;
        IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name);
        KindBox.ItemsSource = Kinds;
        KindBox.SelectedIndex = kind is { } preset ? Math.Max(0, Kinds.ToList().FindIndex(c => c.Value == preset)) : 0;
    }

    /// <summary>A new playlist: its kind and Smart are asked.</summary>
    public bool IsNew { get; }

    /// <summary>The kind is asked only when the caller names none, as macOS never asks it.</summary>
    public bool AsksKind { get; }

    public IReadOnlyList<Choice<PlaylistKind>> Kinds { get; } =
    [
        new(PlaylistKind.Movies, "Movies"),
        new(PlaylistKind.Tv, "TV"),
        new(PlaylistKind.Music, "Music"),
        new(PlaylistKind.Youtube, "YouTube"),
    ];

    public bool Online { get; }

    public string SmartNote => Online ? SmartRulesViewModel.SmartNote : SignedIn.NeedsServer;

    public string PlaylistName => NameBox.Text;

    public PlaylistKind Kind => (KindBox.SelectedItem as Choice<PlaylistKind>)?.Value ?? PlaylistKind.Movies;

    public bool Smart => IsNew && SmartBox.IsOn;

    private void NameChanged(object sender, TextChangedEventArgs e) => IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(NameBox.Text);

    private async void Submit(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (Smart) return;
        var deferral = args.GetDeferral();
        try
        {
            var error = await submit(Kind, PlaylistName);
            ErrorText.Text = error ?? "";
            ErrorText.Visibility = Show.Text(error);
            args.Cancel = error is not null;
        }
        finally
        {
            deferral.Complete();
        }
    }
}
