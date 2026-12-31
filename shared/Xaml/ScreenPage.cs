#if UWP
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
#else
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
#endif
using RabbitEars.Core;

namespace RabbitEars.Ui;

/// <summary>
/// A page showing one screen view model, which the frame hands it as the navigation parameter and
/// keeps in its back stack: the page is made anew on every visit, the view model is not. It is
/// shown while the page is, and disposed once the page is left by going back.
/// </summary>
public abstract class ScreenPage : Page
{
    public ScreenViewModel? Screen { get; private set; }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // Set before the page loads, when x:Bind first reads it.
        Screen = (ScreenViewModel)e.Parameter;
        _ = Screen.AppearAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Screen?.Disappear();
        if (e.NavigationMode == NavigationMode.Back) Screen?.Dispose();
    }
}
