#if UWP
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
#else
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
#endif
using RabbitEars.Core.Requests;
using RabbitEars.Core.Session;

namespace RabbitEars.Ui;

/// <summary>The profile menu's Requests entry: shown while requests are on, and off, saying why, while the server is known unreachable.</summary>
public static class RequestsMenu
{
    /// <summary>Sets item as the menu opens.</summary>
    public static void Set(MenuFlyoutItem item, SignedIn? signedIn)
    {
        var offered = signedIn is not null && RequestsScreenViewModel.Offered(signedIn);
        item.Visibility = offered ? Visibility.Visible : Visibility.Collapsed;
        if (!offered) return;
        item.IsEnabled = !signedIn!.Offline;
        ToolTipService.SetToolTip(item, item.IsEnabled ? null : SignedIn.NeedsServer);
    }
}
