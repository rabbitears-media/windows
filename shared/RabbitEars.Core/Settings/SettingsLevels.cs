using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Settings;

/// <summary>A section of Settings, in the order the full list draws them.</summary>
public enum SettingsSection { Browsing, Downloads, Playback, Account, Friends, Household, Device, Credits, Troubleshooting, WhatsNew }

public enum SettingsLevel { Sections, Rows, Choices }

/// <summary>
/// A line of a Settings panel: a section, a setting or a choice. Checked is a choice's mark or, with
/// Box, a box's, null for neither; Opens marks a line that leads on; Swatch is a color's `#RRGGBB`.
/// </summary>
public sealed record SettingsLine(string Key, string Label, string? Value = null, bool? Checked = null, bool Enabled = true, bool Opens = false, string? Swatch = null, bool Box = false)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Words.List([Label, Value]);
}

/// <summary>
/// Settings on a TV, in three levels as every TV client has them: the sections, a section's
/// settings, then the choices a setting opens. Left holds the level focus is on, or the settings
/// while their choices have it; Right previews what the focused line opens and holds the choices at
/// the last level. Right or Select moves in and Left or Back out, focus coming back to the line it
/// left; Back from the sections leaves Settings. Select flips a box and picks a choice, which saves
/// through <see cref="SettingsViewModel"/> and leaves the list open. Credits, Troubleshooting,
/// What's new and Household open screens of their own.
/// </summary>
public sealed partial class SettingsLevels : ObservableObject, IDisposable
{
    private readonly SettingsViewModel settings;
    private SettingsSection section = SettingsSection.Browsing;
    private string? row;
    private int choice;

    public SettingsLevels(SettingsViewModel settings)
    {
        this.settings = settings;
        settings.PropertyChanged += OnSettingsChanged;
        settings.HomeRows.CollectionChanged += OnListChanged;
        settings.AudioLanguages.CollectionChanged += OnListChanged;
        settings.SubtitleLanguages.CollectionChanged += OnListChanged;
        Show();
    }

    public ObservableCollection<SettingsLine> Left { get; } = [];

    public ObservableCollection<SettingsLine> Right { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RightActive))]
    public partial SettingsLevel Level { get; private set; }

    /// <summary>The line focus is on: in Right at the choices, in Left otherwise.</summary>
    [ObservableProperty]
    public partial int Focus { get; private set; }

    /// <summary>"Settings", "Settings › Playback", "Settings › Playback › Skip forward".</summary>
    [ObservableProperty]
    public partial string Crumbs { get; private set; } = "Settings";

    public bool RightActive => Level == SettingsLevel.Choices;

    /// <summary>Focus moved to a line of the active panel.</summary>
    public void Focused(int index)
    {
        switch (Level)
        {
            case SettingsLevel.Sections when Sections() is var all && index >= 0 && index < all.Count:
                section = all[index];
                break;
            case SettingsLevel.Rows when Rows() is var rows && index >= 0 && index < rows.Count:
                row = rows[index].Key;
                break;
            case SettingsLevel.Choices when index >= 0 && index < Right.Count:
                choice = index;
                break;
            default:
                return;
        }
        Show();
    }

    /// <summary>Right: a section to its first setting, a setting with a list to its checked choice or else its first enabled one.</summary>
    public void Enter()
    {
        switch (Level)
        {
            case SettingsLevel.Sections:
                if (Opens() is { } open)
                {
                    open();
                    return;
                }
                if (Rows() is not [var first, ..]) return;
                (Level, row) = (SettingsLevel.Rows, first.Key);
                break;
            case SettingsLevel.Rows:
                if (Current() is not { Choices: { Count: > 0 } choices }) return;
                Level = SettingsLevel.Choices;
                choice = choices.FindIndex(c => c.Checked && c.Enabled) is var at and >= 0 ? at : Math.Max(0, choices.FindIndex(c => c.Enabled));
                break;
            default:
                return;
        }
        Show();
    }

    /// <summary>Select: as Right, but a box flips and a choice is picked.</summary>
    public void Select()
    {
        if (Level == SettingsLevel.Choices)
        {
            if (Current()?.Choices is { } choices && choice < choices.Count && choices[choice].Enabled) choices[choice].Pick();
        }
        else if (Level == SettingsLevel.Rows && Current() is { Flip: { } flip }) flip();
        else Enter();
    }

    /// <summary>Left or Back: out a level; false at the sections, where Back leaves Settings.</summary>
    public bool Leave()
    {
        switch (Level)
        {
            case SettingsLevel.Sections:
                return false;
            case SettingsLevel.Rows:
                (Level, row) = (SettingsLevel.Sections, null);
                break;
            default:
                (Level, choice) = (SettingsLevel.Rows, 0);
                break;
        }
        Show();
        return true;
    }

    public void Dispose()
    {
        settings.PropertyChanged -= OnSettingsChanged;
        settings.HomeRows.CollectionChanged -= OnListChanged;
        settings.AudioLanguages.CollectionChanged -= OnListChanged;
        settings.SubtitleLanguages.CollectionChanged -= OnListChanged;
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e) => Show();

    private void OnListChanged(object? sender, NotifyCollectionChangedEventArgs e) => Show();

    // Puts the levels right for the settings as they now are, then draws both panels: a section
    // that went away leaves focus on the first, a row that went away on the section's last, a list
    // that emptied moves out to its row, and a choice turned off gives focus to the first enabled.
    private void Show()
    {
        var sections = Sections();
        if (!sections.Contains(section)) (Level, section, row) = (SettingsLevel.Sections, sections[0], null);
        var rows = Level == SettingsLevel.Sections ? [] : Rows();
        if (Level != SettingsLevel.Sections && rows.Count == 0) (Level, row) = (SettingsLevel.Sections, null);
        else if (Level != SettingsLevel.Sections && !rows.Exists(r => r.Key == row)) (Level, row) = (SettingsLevel.Rows, rows[^1].Key);
        var choices = Current()?.Choices ?? [];
        if (Level == SettingsLevel.Choices && choices.Count == 0) Level = SettingsLevel.Rows;
        else if (Level == SettingsLevel.Choices && (choice >= choices.Count || !choices[choice].Enabled)) choice = Math.Max(0, choices.FindIndex(c => c.Enabled));

        List<SettingsLine> left, right;
        if (Level == SettingsLevel.Sections)
        {
            left = [.. sections.Select(SectionLine)];
            right = Opens() is null ? [.. Rows().Select(r => r.Line)] : [];
            Focus = sections.IndexOf(section);
            Crumbs = "Settings";
        }
        else
        {
            left = [.. rows.Select(r => r.Line)];
            right = [.. choices.Select(c => c.Line)];
            Focus = Level == SettingsLevel.Choices ? choice : rows.FindIndex(r => r.Key == row);
            Crumbs = Level == SettingsLevel.Choices ? $"Settings › {Title(section)} › {Current()!.Line.Label}" : $"Settings › {Title(section)}";
        }
        Left.Patch(left, l => l.Key);
        Right.Patch(right, l => l.Key);
    }

    private List<SettingsSection> Sections()
    {
        List<SettingsSection> sections = [SettingsSection.Browsing, SettingsSection.Playback, SettingsSection.Account];
        if (settings.OffersHousehold) sections.Add(SettingsSection.Household);
        if (settings.IsAdult) sections.Add(SettingsSection.Device);
        sections.AddRange([SettingsSection.Credits, SettingsSection.Troubleshooting, SettingsSection.WhatsNew]);
        return sections;
    }

    private SettingsLine SectionLine(SettingsSection s) =>
        new(s.ToString(), Title(s), s == SettingsSection.WhatsNew ? settings.AppVersion : null, Opens: true);

    private string Title(SettingsSection s) => settings.SectionTitle(s);

    // The sections shown by screens of their own.
    private Action? Opens() => section switch
    {
        SettingsSection.Household => settings.OpenHousehold,
        SettingsSection.Credits => settings.OpenCredits,
        SettingsSection.Troubleshooting => settings.OpenTroubleshooting,
        SettingsSection.WhatsNew => settings.OpenWhatsNew,
        _ => null,
    };

    private Setting? Current() => Level == SettingsLevel.Sections ? null : Rows().Find(r => r.Key == row);

    private List<Setting> Rows()
    {
        var rows = new List<Setting>();
        switch (section)
        {
            case SettingsSection.Browsing:
                if (settings.IsAdult) rows.Add(Box("hide-kids", "Hide kids’ content", settings.HideKidsContent, () => settings.HideKidsContent = !settings.HideKidsContent));
                rows.AddRange(settings.HomeRows.Select((r, i) => new Setting(
                    new SettingsLine($"home-{r.Kind}", r.Label, r.Enabled ? "Shown" : "Hidden", Opens: true),
                    [
                        new Option(new SettingsLine("show", "Show on Home", Checked: r.Enabled, Box: true), () => settings.ToggleHomeRowCommand.Execute(r)),
                        new Option(new SettingsLine("up", "Move up", Enabled: i > 0), () => settings.MoveHomeRowUpCommand.Execute(r)),
                        new Option(new SettingsLine("down", "Move down", Enabled: i < settings.HomeRows.Count - 1), () => settings.MoveHomeRowDownCommand.Execute(r)),
                    ])));
                break;
            case SettingsSection.Playback:
                rows.Add(Box("autoplay", "Autoplay", settings.Autoplay, () => settings.Autoplay = !settings.Autoplay));
                rows.Add(List("skip-forward", "Skip forward", SettingsViewModel.SkipChoices, settings.SkipForwardSeconds, v => settings.SkipForwardSeconds = v));
                rows.Add(List("skip-back", "Skip back", SettingsViewModel.SkipChoices, settings.SkipBackSeconds, v => settings.SkipBackSeconds = v));
                if (settings.ShowsSegments)
                {
                    rows.Add(List("intros", "Intros", SettingsViewModel.IntroChoices, settings.IntroSkip, v => settings.IntroSkip = v));
                    rows.Add(List("credits", "Credits", SettingsViewModel.CreditsChoices, settings.CreditsSkip, v => settings.CreditsSkip = v));
                }
                rows.Add(List("audio-language", "Audio language", settings.AudioLanguages, settings.AudioLanguage, v => settings.AudioLanguage = v));
                rows.Add(List("subtitle-language", "Subtitle language", settings.SubtitleLanguages, settings.SubtitleLanguage, v => settings.SubtitleLanguage = v));
                if (settings.OffersSubtitleMode)
                    rows.Add(List("subtitle-mode", "Show subtitles", SettingsViewModel.SubtitleModes, settings.SubtitleMode, v => settings.SubtitleMode = v));
                break;
            case SettingsSection.Account:
                if (settings.OffersGravatar) rows.Add(Box("gravatar", "Use Gravatar", settings.UseGravatar, () => settings.UseGravatar = !settings.UseGravatar));
                if (settings.ShowsColors)
                {
                    rows.Add(new Setting(
                        new SettingsLine("color", "Monogram color", Opens: true, Swatch: settings.Color),
                        [.. SettingsViewModel.Colors.Select((c, i) => new Option(
                            new SettingsLine(c.Value, $"Color {i + 1}", Checked: string.Equals(c.Value, settings.Color, StringComparison.OrdinalIgnoreCase), Swatch: c.Value),
                            () => settings.Color = c.Value))]));
                }
                break;
            case SettingsSection.Device:
                rows.Add(Box("remember", "Remember profile", settings.RememberProfile, () => settings.RememberProfile = !settings.RememberProfile));
                if (settings.RememberProfile) rows.Add(Box("skip-pin", "Skip PIN", settings.SkipPin, () => settings.SkipPin = !settings.SkipPin));
                break;
        }
        return rows;
    }

    private static Setting Box(string key, string label, bool on, Action flip) => new(new SettingsLine(key, label, Checked: on, Box: true), null, flip);

    private static Setting List<T>(string key, string label, IEnumerable<Choice<T>> choices, T current, Action<T> pick)
    {
        var options = choices.Select(c => new Option(
            new SettingsLine(c.Value?.ToString() ?? "", c.Label, Checked: EqualityComparer<T>.Default.Equals(c.Value, current)),
            () => pick(c.Value))).ToList();
        return new Setting(new SettingsLine(key, label, options.Find(o => o.Line.Checked == true)?.Line.Label, Opens: true), options);
    }

    private sealed record Option(SettingsLine Line, Action Pick)
    {
        public bool Checked => Line.Checked == true;

        public bool Enabled => Line.Enabled;
    }

    // A row: a list it opens, or a box Select flips.
    private sealed record Setting(SettingsLine Line, List<Option>? Choices, Action? Flip = null)
    {
        public string Key => Line.Key;
    }
}
