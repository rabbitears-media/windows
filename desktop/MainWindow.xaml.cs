using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using RabbitEars.Core.Session;

namespace RabbitEars.Desktop;

public sealed partial class MainWindow : Window
{
    public MainWindow(AppSession session)
    {
        Session = session;
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
    }

    public AppSession Session { get; }

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
    }
}
