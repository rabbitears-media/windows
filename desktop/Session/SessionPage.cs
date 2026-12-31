using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace RabbitEars.Desktop;

/// <summary>A root page: the window hands it its phase's view model as the navigation parameter.</summary>
public abstract class SessionPage : Page
{
    protected object? Parameter { get; private set; }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // Set before the page loads, when x:Bind first reads it.
        Parameter = e.Parameter;
    }
}
