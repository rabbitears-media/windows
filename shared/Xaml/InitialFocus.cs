#if UWP
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
#else
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
#endif
using RabbitEars.Core;

namespace RabbitEars.Ui;

/// <summary>
/// <c>ui:InitialFocus.Of="{x:Bind ViewModel}"</c> on a page's content root: once the screen has loaded
/// and its content is laid out, focus goes to the first focusable element inside, unless focus has
/// already entered it. A controller has no pointer, so a page without it opens with nothing focused.
/// </summary>
public static class InitialFocus
{
    // Layout passes to wait for the loaded content's controls before giving up.
    private const int Passes = 20;

    public static readonly DependencyProperty OfProperty = DependencyProperty.RegisterAttached(
        "Of", typeof(ScreenViewModel), typeof(InitialFocus), new PropertyMetadata(null, OnChanged));

    public static ScreenViewModel? GetOf(FrameworkElement scope) => (ScreenViewModel?)scope.GetValue(OfProperty);

    public static void SetOf(FrameworkElement scope, ScreenViewModel? value) => scope.SetValue(OfProperty, value);

    private static void OnChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        var scope = (FrameworkElement)o;
        scope.Loaded -= Begin;
        if (e.NewValue is not null) scope.Loaded += Begin;
    }

    private static void Begin(object sender, RoutedEventArgs e)
    {
        var scope = (FrameworkElement)sender;
        scope.Loaded -= Begin;
        if (GetOf(scope) is { } screen) _ = new Taking(scope, screen);
    }

    // Held alive by its subscriptions to the scope, which it drops once focus is placed or taken.
    private sealed class Taking
    {
        private readonly FrameworkElement scope;
        private readonly ScreenViewModel screen;
        private int passes;

        public Taking(FrameworkElement scope, ScreenViewModel screen)
        {
            (this.scope, this.screen) = (scope, screen);
            scope.GotFocus += Stop;
            scope.Unloaded += Stop;
            scope.LayoutUpdated += Try;
        }

        private void Try(object? sender, object e)
        {
            if (screen.IsLoading) return;
            if (++passes > Passes || FocusManager.FindFirstFocusableElement(scope) is Control target && target.Focus(FocusState.Programmatic))
                Done();
        }

        private void Stop(object sender, RoutedEventArgs e) => Done();

        private void Done()
        {
            scope.GotFocus -= Stop;
            scope.Unloaded -= Stop;
            scope.LayoutUpdated -= Try;
        }
    }
}
