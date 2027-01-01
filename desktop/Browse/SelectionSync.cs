using System.ComponentModel;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Music;

namespace RabbitEars.Desktop;

/// <summary>
/// Keeps a list's own multiple selection and a <see cref="LibrarySelection"/>'s picks the same: what
/// the list selects is picked, and picks made or cleared by Select all or Done show in the list,
/// while it is the one shown. Dispose when the page goes.
/// </summary>
internal sealed class SelectionSync : IDisposable
{
    private readonly ListViewBase list;
    private readonly LibrarySelection selection;
    private bool syncing;

    public SelectionSync(ListViewBase list, LibrarySelection selection)
    {
        (this.list, this.selection) = (list, selection);
        list.SelectionChanged += OnListChanged;
        selection.PropertyChanged += OnPicksChanged;
    }

    /// <summary>Whether Ctrl or Shift is down, as a click that starts selecting is.</summary>
    public static bool Held() => Down(global::Windows.System.VirtualKey.Control) || Down(global::Windows.System.VirtualKey.Shift);

    public void Dispose()
    {
        list.SelectionChanged -= OnListChanged;
        selection.PropertyChanged -= OnPicksChanged;
    }

    /// <summary>A click of <paramref name="row"/> while Ctrl or Shift is down starts selecting with it picked; false when it is not one.</summary>
    public static bool Begin(ListViewBase list, LibrarySelection selection, object row) =>
        Held() && Start(list, selection, row);

    /// <summary>Starts selecting with <paramref name="row"/> picked, as Select in its menu does; false when selecting is not offered.</summary>
    public static bool Start(ListViewBase list, LibrarySelection selection, object row)
    {
        if (!selection.Offers) return false;
        selection.Begin();
        list.SelectionMode = ListViewSelectionMode.Multiple;
        list.SelectedItems.Add(row);
        return true;
    }

    private static bool Down(global::Windows.System.VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);

    private static Guid IdOf(object row) => row switch
    {
        Card card => SelectionSource.Id(card),
        SongRow song => song.Id,
        _ => Guid.Empty,
    };

    private static IEnumerable<Guid> Ids(IEnumerable<object> rows) => rows.Select(IdOf).Where(id => id != Guid.Empty);

    private void OnListChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || !selection.Active) return;
        var shown = list.Items.ToHashSet();
        var ids = list.Items.Select(IdOf).ToHashSet();
        // A row the list replaced with a newer one of the same id, as a playing mark does, stays picked.
        var replaced = e.RemovedItems.Where(row => !shown.Contains(row) && ids.Contains(IdOf(row))).ToList();
        syncing = true;
        try
        {
            selection.Remove(Ids(e.RemovedItems.Except(replaced)));
            selection.Add(Ids(e.AddedItems));
        }
        finally
        {
            syncing = false;
        }
        if (replaced.Count > 0) list.DispatcherQueue.TryEnqueue(() => Reselect(Ids(replaced).ToHashSet()));
    }

    private void Reselect(HashSet<Guid> replaced)
    {
        syncing = true;
        try
        {
            foreach (var row in list.Items.Where(row => replaced.Contains(IdOf(row)) && !list.SelectedItems.Contains(row))) list.SelectedItems.Add(row);
        }
        finally
        {
            syncing = false;
        }
    }

    private void OnPicksChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (syncing || e.PropertyName != nameof(LibrarySelection.Picked) || !selection.Active || list.Visibility != Visibility.Visible) return;
        syncing = true;
        try
        {
            if (selection.Count == 0) list.SelectedItems.Clear();
            else if (selection.AllPicked && list.SelectedItems.Count < list.Items.Count) list.SelectAll();
        }
        finally
        {
            syncing = false;
        }
    }
}
