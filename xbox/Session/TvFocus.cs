using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

/// <summary>Moves the controller's focus onto a page's primary control once the page has laid out.</summary>
public static class TvFocus
{
    public static void Later(Control control) =>
        _ = control.Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => control.Focus(FocusState.Programmatic));

    /// <summary>The list's first item, or the list when none has been made yet.</summary>
    public static void LaterFirst(ListViewBase list) =>
        _ = list.Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
        {
            if (list.ContainerFromIndex(0) is Control item) item.Focus(FocusState.Programmatic);
            else list.Focus(FocusState.Programmatic);
        });
}
