using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace RabbitEars.Desktop;

/// <summary>The station pages' question and notice dialogs.</summary>
public static class StationDialogs
{
    /// <summary>True when the yes button is chosen; the no button, Esc and a closed window answer no.</summary>
    public static async Task<bool> AskAsync(XamlRoot root, string title, string message, string yes, string no, bool noIsDefault = false)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = yes,
            CloseButtonText = no,
            DefaultButton = noIsDefault ? ContentDialogButton.Close : ContentDialogButton.Primary,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public static async Task SayAsync(XamlRoot root, string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = "OK",
        };
        await dialog.ShowAsync();
    }
}
