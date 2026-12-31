using System.ComponentModel;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using RabbitEars.Core.Session;
using RabbitEars.Core.Shell;

namespace RabbitEars.Desktop;

/// <summary>The one window: the root screen of the session's phase, and the app's foreground state.</summary>
public sealed partial class MainWindow : Window
{
    private readonly AppSession session;

    public MainWindow(AppSession session)
    {
        this.session = session;
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        session.PropertyChanged += OnSessionChanged;
        Show(session.Phase);
    }

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSession.Phase)) Show(session.Phase);
    }

    private void Show(Phase phase)
    {
        switch (phase)
        {
            case Phase.Ready when session.SignedIn is { } signedIn:
                RootFrame.Navigate(typeof(ShellPage), new ShellViewModel(signedIn));
                break;
        }
        RootFrame.BackStack.Clear();
    }
}
