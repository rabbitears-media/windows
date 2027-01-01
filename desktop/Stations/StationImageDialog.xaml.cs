using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RabbitEars.Core.Stations;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace RabbitEars.Desktop;

/// <summary>Set image, for a station's owner: it closes once the server keeps the change; a refusal stays and says why.</summary>
public sealed partial class StationImageDialog : ContentDialog
{
    // What the server takes.
    private static readonly string[] Types = [".jpg", ".jpeg", ".png", ".gif", ".webp"];

    public StationImageDialog(StationViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public StationViewModel ViewModel { get; }

    private void Appear(ContentDialog sender, ContentDialogOpenedEventArgs args) => _ = ViewModel.LoadArtChoicesAsync();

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
        Done(await ViewModel.SetImageFromFileAsync(bytes, "application/octet-stream"));
    }

    private async void Pick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ArtChoice choice) Done(await ViewModel.SetImageFromChoiceAsync(choice));
    }

    private async void UseLink(object sender, RoutedEventArgs e) => Done(await ViewModel.SetImageFromLinkAsync(LinkBox.Text));

    private void LinkKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        UseLink(sender, e);
    }

    private async void Remove(object sender, RoutedEventArgs e)
    {
        await ViewModel.RemoveImageCommand.ExecuteAsync(null);
        Done(ViewModel.ImageError is null);
    }

    private void Done(bool kept)
    {
        if (kept) Hide();
    }
}
