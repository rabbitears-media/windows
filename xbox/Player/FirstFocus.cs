using System.ComponentModel;
using RabbitEars.Core;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

/// <summary>
/// Focuses a page's first control once its screen has loaded and shown it: a controller has no
/// pointer, so a page opens with nothing focused otherwise.
/// </summary>
public static class FirstFocus
{
    public static void Take(Control target, ScreenViewModel screen)
    {
        if (!screen.IsLoading)
        {
            Soon(target);
            return;
        }
        void Loaded(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(ScreenViewModel.IsLoading) || screen.IsLoading) return;
            screen.PropertyChanged -= Loaded;
            Soon(target);
        }
        screen.PropertyChanged += Loaded;
    }

    // After the bindings the same change moves have shown the target.
    private static void Soon(Control target) =>
        _ = target.Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => target.Focus(FocusState.Programmatic));
}
