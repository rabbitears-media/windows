namespace RabbitEars.Ui;

/// <summary>
/// A short message the shell shows over whatever page is up, as a player's "Moved to X" after it has
/// gone back: a page calls Show, and each app's ShellPage draws what Shown carries.
/// </summary>
public static class Toasts
{
    public static event Action<string>? Shown;

    public static void Show(string text) => Shown?.Invoke(text);
}
