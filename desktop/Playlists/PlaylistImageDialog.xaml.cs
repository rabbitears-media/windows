using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Stations;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace RabbitEars.Desktop;

/// <summary>Set image, for a playlist's owner: it closes once the server keeps the change; a refusal stays and says why.</summary>
public sealed partial class PlaylistImageDialog : ContentDialog
{
    // What the server takes.
    private static readonly string[] Types = [".jpg", ".jpeg", ".png", ".gif", ".webp"];

    public PlaylistImageDialog(PlaylistImageViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public PlaylistImageViewModel ViewModel { get; }

    private void Appear(ContentDialog sender, ContentDialogOpenedEventArgs args) => _ = ViewModel.AppearAsync();

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private async void ChooseFile(object sender, RoutedEventArgs e)
    {
        if (App.Window is not { } window) return;
        byte[]? bytes = null;
        try
        {
            var picker = new FileOpenPicker();
            foreach (var type in Types) picker.FileTypeFilter.Add(type);
            InitializeWithWindow.Initialize(picker, Win32Interop.GetWindowFromWindowId(window.AppWindow.Id));
            if (await picker.PickSingleFileAsync() is not { } file) return;
            using var stream = await file.OpenStreamForReadAsync();
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            bytes = copy.ToArray();
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // An unreadable file goes on as none, which the view model refuses as no image.
        }
        Done(await ViewModel.SetFileAsync(bytes));
    }

    private async void Pick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ArtChoice choice) Done(await ViewModel.SetChoiceAsync(choice));
    }

    private async void UseLink(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(LinkBox.Text)) Done(await ViewModel.SetLinkAsync(LinkBox.Text));
    }

    private void LinkChanged(object sender, TextChangedEventArgs e) => UseLinkButton.IsEnabled = !string.IsNullOrWhiteSpace(LinkBox.Text);

    private void LinkKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        UseLink(sender, e);
    }

    private async void Remove(object sender, RoutedEventArgs e) => Done(await ViewModel.RemoveAsync());

    private void Done(bool kept)
    {
        if (kept) Hide();
    }
}
