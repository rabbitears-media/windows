using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core;
using RabbitEars.Core.Downloads;
using RabbitEars.Core.Session;

namespace RabbitEars.Desktop;

/// <summary>
/// Download, or Remove download once the profile asked for it: <see cref="MenuAction.Download"/> of the
/// menus <see cref="ItemMenu"/> reads, and the entry of the menus built by hand, as a playlist's. Download
/// needs the server and asks first when big; Remove download does not.
/// </summary>
public static class DownloadMenu
{
    /// <summary>A right-click menu's entry for target; null where nothing downloads.</summary>
    public static MenuFlyoutItem? Item(FrameworkElement at, KeepTarget? target)
    {
        var item = new MenuFlyoutItem();
        if (!Set(item, target)) return null;
        item.Click += (_, _) => Choose(at, target);
        return item;
    }

    /// <summary>Shows a page's own entry as its menu opens, as target's; hidden where nothing downloads.</summary>
    public static bool Set(MenuFlyoutItem item, KeepTarget? target)
    {
        var shows = target is not null && App.Session.SignedIn is { Downloads: not null };
        item.Visibility = shows ? Visibility.Visible : Visibility.Collapsed;
        if (!shows) return false;
        var signedIn = App.Session.SignedIn!;
        var asked = signedIn.Downloads!.Request(target!, signedIn.ProfileId) is not null;
        item.Text = new MenuEntry(MenuAction.Download, asked).Title;
        item.IsEnabled = asked || !signedIn.Offline;
        ToolTipService.SetToolTip(item, item.IsEnabled ? null : SignedIn.NeedsServer);
        return true;
    }

    public static async void Choose(FrameworkElement at, KeepTarget? target)
    {
        if (target is null || App.Session.SignedIn is not { Downloads: { } store } signedIn) return;
        var profile = signedIn.ProfileId;
        if (store.Request(target, profile) is not null)
        {
            store.Remove(target, profile);
            return;
        }
        try
        {
            if (await store.DownloadAsync(target, profile) is not { } plan) return;
            var dialog = new ContentDialog
            {
                XamlRoot = at.XamlRoot,
                Title = DownloadText.BigTitle,
                Content = new TextBlock { Text = DownloadText.Message(plan), TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = DownloadText.Download,
                SecondaryButtonText = DownloadText.DontAskAgain,
                CloseButtonText = DownloadText.Cancel,
                DefaultButton = ContentDialogButton.Primary,
            };
            var answer = await dialog.ShowAsync();
            if (answer != ContentDialogResult.None) store.Keep(plan, dontAskAgain: answer == ContentDialogResult.Secondary);
        }
        catch (Exception e)
        {
            await StationDialogs.SayAsync(at.XamlRoot, DownloadText.Failed, ScreenViewModel.Describe(e));
        }
    }
}
