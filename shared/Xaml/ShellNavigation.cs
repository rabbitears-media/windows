#if UWP
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
#else
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
#endif
using RabbitEars.Core;
using RabbitEars.Core.Session;

namespace RabbitEars.Ui;

/// <summary>
/// Shows each route the signed-in shell is asked for in its content frame: the route's view model
/// as the parameter of the app's page for it. A top-level section starts the frame's history over.
/// </summary>
public sealed class ShellNavigation
{
    private readonly Frame frame;
    private readonly AppSession session;
    private readonly SignedIn signedIn;
    private readonly Func<Route, Type> pageFor;

    public ShellNavigation(Frame frame, AppSession session, Func<Route, Type> pageFor)
    {
        (this.frame, this.session, this.pageFor) = (frame, session, pageFor);
        signedIn = session.SignedIn ?? throw new InvalidOperationException("No profile is browsing.");
        Music = new MusicSession(signedIn, session.Client);
        frame.Navigated += HandNavigator;
        signedIn.Navigator.Requested += Go;
        signedIn.Navigator.BackRequested += Back;
    }

    public Route? Current { get; private set; }

    /// <summary>The profile's music player, which outlives every screen but the shell.</summary>
    public MusicSession Music { get; }

    private void HandNavigator(object sender, NavigationEventArgs e)
    {
        if (e.Content is ScreenPage page) page.Navigator = signedIn.Navigator;
    }

    public void Go(Route route)
    {
        Current = route;
        frame.Navigate(pageFor(route), Screens.Create(route, session));
    }

    /// <summary>Shows route with nothing to go back to, disposing what the history held.</summary>
    public void Start(Route route)
    {
        Go(route);
        foreach (var entry in frame.BackStack) (entry.Parameter as IDisposable)?.Dispose();
        frame.BackStack.Clear();
    }

    public void Back()
    {
        if (frame.CanGoBack) frame.GoBack();
    }

    /// <summary>Stops following the navigator, disposes every screen and ends the music, as at sign-out or a change of profile.</summary>
    public void Close()
    {
        signedIn.Navigator.Requested -= Go;
        signedIn.Navigator.BackRequested -= Back;
        frame.Navigated -= HandNavigator;
        foreach (var entry in frame.BackStack) (entry.Parameter as IDisposable)?.Dispose();
        frame.BackStack.Clear();
        (frame.Content as ScreenPage)?.Screen?.Dispose();
        frame.Content = null;
        _ = Music.CloseAsync();
    }
}
