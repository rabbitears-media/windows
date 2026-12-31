using RabbitEars.Core.Settings;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

/// <summary>
/// Keeps a ComboBox of choice labels and one view-model value in step. The labels are strings
/// because XAML cannot template the generic <see cref="Choice{T}"/>; the selection is by position.
/// </summary>
internal sealed class ChoicePicker<T>
{
    private readonly ComboBox box;
    private readonly Func<IReadOnlyList<Choice<T>>> choices;
    private readonly Func<T> get;
    private readonly Action<T> set;
    private bool refreshing;

    public ChoicePicker(ComboBox box, Func<IReadOnlyList<Choice<T>>> choices, Func<T> get, Action<T> set)
    {
        (this.box, this.choices, this.get, this.set) = (box, choices, get, set);
        box.SelectionChanged += OnSelected;
    }

    /// <summary>Shows the current choices and value; what already shows is left alone, so an open list stays open.</summary>
    public void Refresh()
    {
        var list = choices();
        refreshing = true;
        try
        {
            if (!box.Items.Select(i => (string)i).SequenceEqual(list.Select(c => c.Label)))
            {
                box.Items.Clear();
                foreach (var choice in list) box.Items.Add(choice.Label);
            }
            var current = get();
            var at = -1;
            for (var i = 0; i < list.Count && at < 0; i++)
                if (EqualityComparer<T>.Default.Equals(list[i].Value, current)) at = i;
            if (box.SelectedIndex != at) box.SelectedIndex = at;
        }
        finally
        {
            refreshing = false;
        }
    }

    private void OnSelected(object sender, SelectionChangedEventArgs e)
    {
        if (refreshing || box.SelectedIndex < 0) return;
        var list = choices();
        if (box.SelectedIndex < list.Count) set(list[box.SelectedIndex].Value);
    }
}
