namespace RabbitEars.Core.Shell;

public sealed record Shortcut(string Keys, string Does);

public sealed record ShortcutGroup(string Title, IReadOnlyList<Shortcut> Rows);

/// <summary>The desktop's keyboard shortcuts dialog: the keys the window takes while no player covers it.</summary>
public static class Shortcuts
{
    public static IReadOnlyList<ShortcutGroup> Groups { get; } =
    [
        new("Anywhere",
        [
            new("Ctrl+F", "Search"),
            new("F5 or Ctrl+R", "Refresh"),
            new("Alt+Left", "Back"),
            new("Alt+Right", "Forward"),
            .. ShellViewModel.NumberedSections.Select((s, i) => new Shortcut($"Ctrl+{i + 1}", s.Title)),
            new("Ctrl+,", "Settings"),
            new("? or F1", "Keyboard shortcuts"),
        ]),
    ];
}
