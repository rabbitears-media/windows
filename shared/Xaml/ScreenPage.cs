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
/// A page showing one screen view model, which the frame hands it as the navigation parameter: the
/// page is made anew on every visit, the view model is not. It is shown while the page is; whoever
/// navigates disposes it once no page reaches it.
/// </summary>
public abstract class ScreenPage : Page
{
    protected ScreenPage()
    {
        // A tile or row that a page gives no menu of its own gets its More menu.
        ContextRequested += OnContextRequested;
#if UWP
        KeyDown += OnPlayKey;
#endif
    }

    public ScreenViewModel? Screen { get; private set; }

    /// <summary>The signed-in shell's navigator, which ShellNavigation hands each page it shows.</summary>
    public Navigator? Navigator { get; internal set; }

    /// <summary>ItemClick of a list of cards: plays a card the screen plays, else shows the chosen card's route.</summary>
    protected void OpenCard(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not Card card) return;
        if (Screen?.Plays(card) == true) Screen.PlayChosen(card);
        else Navigator?.Go(card.Route);
    }

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e) => AddMenu.Open(this, e);

#if UWP
    /// <summary>Whether a remote's play key plays what has the focus here (<see cref="AddMenu.PlayKey"/>); a player answers its keys itself.</summary>
    protected virtual bool TakesPlayKey => true;

    private void OnPlayKey(object sender, KeyRoutedEventArgs e)
    {
        if (!e.Handled && TakesPlayKey) e.Handled = AddMenu.PlayKey(this, e.Key);
    }
#endif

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
    }
}
