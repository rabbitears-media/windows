using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RabbitEars.Core.Requests;

/// <summary>What one row of a <see cref="PickList"/> shows: Held rows (in the library or already asked for) stay ticked and are not counted; Locked rows cannot be changed.</summary>
public sealed record PickData(long Key, string Name, string? Detail, string? Tag, string? StateLabel, string StateColor, bool Held, bool Locked);

/// <summary>A row with a box: a movie of a collection, or a season. Rows are updated in place, so a list on screen keeps focus and scroll through a reload.</summary>
public sealed partial class PickRow : ObservableObject
{
    private readonly Action<PickRow> toggled;
    private bool syncing;

    internal PickRow(long key, Action<PickRow> toggled)
    {
        Key = key;
        this.toggled = toggled;
    }

    public long Key { get; }

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    /// <summary>The line under the name: a season's episodes and year, a movie's year.</summary>
    [ObservableProperty]
    public partial string? Detail { get; private set; }

    /// <summary>"This movie" on the page's own movie.</summary>
    [ObservableProperty]
    public partial string? Tag { get; private set; }

    /// <summary>"Available", "Requested" or another status word beside a held row; null for none.</summary>
    [ObservableProperty]
    public partial string? StateLabel { get; private set; }

    [ObservableProperty]
    public partial string StateColor { get; private set; } = "";

    /// <summary>The box cannot be changed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Enabled))]
    public partial bool Locked { get; private set; }

    public bool Enabled => !Locked;

    /// <summary>Ticked: picked, or held. The page sets it as the person ticks the box.</summary>
    [ObservableProperty]
    public partial bool Checked { get; set; }

    /// <summary>The row as a screen reader names it: `Season 2, Requested`.</summary>
    public string Label => StateLabel is { } state ? $"{Name}, {state}" : Name;

    partial void OnCheckedChanged(bool value)
    {
        if (!syncing) toggled(this);
    }

    partial void OnNameChanged(string value) => OnPropertyChanged(nameof(Label));

    partial void OnStateLabelChanged(string? value) => OnPropertyChanged(nameof(Label));

    internal void Apply(PickData data, bool ticked)
    {
        Name = data.Name;
        Detail = data.Detail;
        Tag = data.Tag;
        StateLabel = data.StateLabel;
        StateColor = data.StateColor;
        Locked = data.Locked;
        Tick(ticked);
    }

    internal void Tick(bool ticked)
    {
        syncing = true;
        Checked = ticked;
        syncing = false;
    }
}

/// <summary>
/// A list of boxes with Select All and None and a line saying how many are picked, as a
/// collection's movies and a show's seasons are: only rows not held count, and Select All and None
/// turn off where they would change nothing.
/// </summary>
public sealed partial class PickList : ObservableObject
{
    private readonly HashSet<long> picks = [];
    private readonly Dictionary<long, PickRow> rows = [];
    private List<PickData> shown = [];
    private readonly string noun;
    private readonly string nothing;

    internal PickList(string noun, string nothing)
    {
        this.noun = noun;
        this.nothing = nothing;
    }

    public ObservableCollection<PickRow> Rows { get; } = [];

    /// <summary>The count picked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectAll), nameof(CanSelectNone), nameof(Summary))]
    public partial int Picked { get; private set; }

    /// <summary>The count that could be picked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectAll))]
    public partial int Open { get; private set; }

    public bool CanSelectAll => Picked != Open;

    public bool CanSelectNone => Picked > 0;

    /// <summary>"3 movies selected", or the line for none.</summary>
    public string Summary => Picked > 0 ? RequestsText.Selected(Picked, noun) : nothing;

    /// <summary>Raised when the picks change, for the command that sends them.</summary>
    internal event Action? Changed;

    /// <summary>The keys picked among the rows that are open, in the order shown.</summary>
    internal List<long> PickedKeys => [.. shown.Where(d => !d.Held && picks.Contains(d.Key)).Select(d => d.Key)];

    [RelayCommand]
    public void SelectAll()
    {
        picks.UnionWith(shown.Where(d => !d.Held && !d.Locked).Select(d => d.Key));
        Refresh();
    }

    [RelayCommand]
    public void SelectNone()
    {
        picks.Clear();
        Refresh();
    }

    internal void Show(IReadOnlyList<PickData> data)
    {
        shown = [.. data];
        var keep = new List<PickRow>();
        foreach (var d in shown)
        {
            if (!rows.TryGetValue(d.Key, out var row)) rows[d.Key] = row = new PickRow(d.Key, Toggled);
            row.Apply(d, d.Held || picks.Contains(d.Key));
            keep.Add(row);
        }
        foreach (var gone in rows.Keys.Except(shown.Select(d => d.Key)).ToList()) rows.Remove(gone);
        Rows.Patch(keep, r => r.Key);
        Count();
    }

    internal void Clear()
    {
        picks.Clear();
        Refresh();
    }

    private void Toggled(PickRow row)
    {
        if (row.Locked) return;
        if (row.Checked) picks.Add(row.Key);
        else picks.Remove(row.Key);
        Count();
    }

    private void Refresh()
    {
        foreach (var d in shown)
            if (rows.TryGetValue(d.Key, out var row)) row.Tick(d.Held || picks.Contains(d.Key));
        Count();
    }

    private void Count()
    {
        var open = shown.Where(d => !d.Held).ToList();
        Open = open.Count;
        Picked = open.Count(d => picks.Contains(d.Key));
        Changed?.Invoke();
    }
}
