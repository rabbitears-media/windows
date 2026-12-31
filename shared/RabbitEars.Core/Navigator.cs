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

    public event Action? BackRequested;

    public void Go(Route route) => Requested?.Invoke(route);

    public void Back() => BackRequested?.Invoke();
}
