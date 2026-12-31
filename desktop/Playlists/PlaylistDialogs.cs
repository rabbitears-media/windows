using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;

namespace RabbitEars.Desktop;

/// <summary>The owner's dialogs of a playlist, from its page's More or its tile's menu.</summary>
public static class PlaylistDialogs
{
    public static async Task RenameAsync(XamlRoot root, PlaylistViewModel playlist)
    {
        async Task<string?> Rename(PlaylistKind kind, string name) =>
            (await playlist.RenameAsync(name)) ? null : playlist.ActionError ?? "Enter a name.";
        await new NameDialog("Rename playlist", "Save", playlist.Name, false, Rename) { XamlRoot = root }.ShowAsync();
    }

    public static async Task SetImageAsync(XamlRoot root, PlaylistViewModel playlist)
    {
        if (playlist.CreateImageEditor() is not { } image) return;
        await new PlaylistImageDialog(image) { XamlRoot = root }.ShowAsync();
        image.Dispose();
    }

    public static async Task ShowSharesAsync(XamlRoot root, PlaylistViewModel playlist)
    {
        if (playlist.CreateShares() is not { } shares) return;
        await new PlaylistSharesDialog(shares) { XamlRoot = root }.ShowAsync();
        shares.Dispose();
    }

    public static async Task EditRulesAsync(XamlRoot root, PlaylistViewModel playlist)
    {
        if (playlist.CreateRulesEditor() is { } rules) await new SmartRulesDialog(rules) { XamlRoot = root }.ShowAsync();
    }

    /// <summary>Asks <see cref="PlaylistViewModel.DeleteQuestion"/> first.</summary>
    public static async Task DeleteAsync(XamlRoot root, PlaylistViewModel playlist)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = playlist.DeleteQuestion,
            Content = PlaylistViewModel.DeleteMessage,
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) await playlist.DeleteCommand.ExecuteAsync(null);
    }
}
