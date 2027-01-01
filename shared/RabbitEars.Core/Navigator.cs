namespace RabbitEars.Core;

/// <summary>A screen the apps can show, by what it shows. Each app maps a route to its own page.</summary>
public abstract record Route;

/// <summary>
/// How a view model asks for another screen. The app's frame keeps the back stack; this only
/// carries the request to it.
/// </summary>
public sealed class Navigator
{
    public event Action<Route>? Requested;

    public event Action<Route>? ReplaceRequested;

    public event Action? BackRequested;

    public void Go(Route route) => Requested?.Invoke(route);

    /// <summary>Opens route in place of the page in view, so Back skips the page replaced.</summary>
    public void Replace(Route route) => ReplaceRequested?.Invoke(route);

    public void Back() => BackRequested?.Invoke();
}
