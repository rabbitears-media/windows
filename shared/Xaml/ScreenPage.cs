#if UWP
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;
#else
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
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
    protected ScreenPage()
    {
        // A tile or row that a page gives no menu of its own gets Add to playlist and Add to station.
        ContextRequested += OnContextRequested;
    }

    public ScreenViewModel? Screen { get; private set; }

    /// <summary>The signed-in shell's navigator, which ShellNavigation hands each page it shows.</summary>
    public Navigator? Navigator { get; internal set; }

    /// <summary>ItemClick of a list of cards: shows the chosen card's route.</summary>
    protected void OpenCard(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Card card) Navigator?.Go(card.Route);
    }

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e) => AddMenu.Open(this, e);

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // Set before the page loads, when x:Bind first reads it.
        Screen = (ScreenViewModel)e.Parameter;
        Appear(Screen);
    }

    /// <summary>Shows the screen; a page that must hand its view model something first, as a player its platform player, shows it once it has.</summary>
    protected virtual void Appear(ScreenViewModel screen) => _ = screen.AppearAsync();

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Screen?.Disappear();
        if (e.NavigationMode == NavigationMode.Back) Screen?.Dispose();
    }
}
