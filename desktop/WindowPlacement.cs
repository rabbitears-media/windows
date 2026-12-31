using Microsoft.UI.Windowing;
using Windows.Graphics;
using Windows.Storage;

namespace RabbitEars.Desktop;

/// <summary>
/// The window's restored bounds, in screen pixels, and whether it was maximized,
/// kept in the package's local settings from one launch to the next.
/// </summary>
internal sealed class WindowPlacement
{
    private const string Key = "windowPlacement";
    private readonly AppWindow window;
    private readonly OverlappedPresenter presenter;
    private RectInt32 restored;

    // As last seen not minimized: a minimized window's state no longer says whether it was maximized.
    private bool maximized;

    public WindowPlacement(AppWindow window, OverlappedPresenter presenter)
    {
        this.window = window;
        this.presenter = presenter;
        restored = new RectInt32(window.Position.X, window.Position.Y, window.Size.Width, window.Size.Height);
        // A maximized, minimized or full-screen window's bounds are not the ones to restore.
        window.Changed += (_, change) =>
        {
            if (window.Presenter != presenter || presenter.State == OverlappedPresenterState.Minimized)
                return;
            maximized = presenter.State == OverlappedPresenterState.Maximized;
            if ((change.DidPositionChange || change.DidSizeChange) && !maximized)
                restored = new RectInt32(window.Position.X, window.Position.Y, window.Size.Width, window.Size.Height);
        };
    }

    /// <summary>Puts the window where it was, if that is still on a display; true if it was.</summary>
    public bool Restore()
    {
        if (ApplicationData.Current.LocalSettings.Values[Key] is not ApplicationDataCompositeValue saved)
            return false;
        var bounds = new RectInt32((int)saved["x"], (int)saved["y"], (int)saved["width"], (int)saved["height"]);
        if (DisplayArea.GetFromRect(bounds, DisplayAreaFallback.None) is null)
            return false;
        window.MoveAndResize(bounds);
        maximized = (bool)saved["maximized"];
        if (maximized)
            presenter.Maximize();
        return true;
    }

    public void Save()
    {
        ApplicationData.Current.LocalSettings.Values[Key] = new ApplicationDataCompositeValue
        {
            ["x"] = restored.X,
            ["y"] = restored.Y,
            ["width"] = restored.Width,
            ["height"] = restored.Height,
            ["maximized"] = maximized,
        };
    }
}
