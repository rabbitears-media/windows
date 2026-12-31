using System.Collections.Specialized;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Settings;

namespace RabbitEars.Desktop;

/// <summary>Keeps a ComboBox on one view-model value: the choices are its items, the value its selection.</summary>
internal sealed class Picker<T>
{
    private readonly ComboBox box;
    private readonly IReadOnlyList<Choice<T>> choices;
    private readonly Func<T> get;
    private bool filling;

    public Picker(ComboBox box, IReadOnlyList<Choice<T>> choices, Func<T> get, Action<T> set)
    {
        (this.box, this.choices, this.get) = (box, choices, get);
        box.SelectionChanged += (_, _) =>
        {
            if (!filling && box.SelectedIndex is >= 0 and var at && !EqualityComparer<T>.Default.Equals(choices[at].Value, get())) set(choices[at].Value);
        };
        if (choices is INotifyCollectionChanged changing) changing.CollectionChanged += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>Shows the choices and value as the view model holds them now.</summary>
    public void Refresh()
    {
        filling = true;
        try
        {
            if (!box.Items.Cast<string>().SequenceEqual(choices.Select(c => c.Label)))
            {
                box.Items.Clear();
                foreach (var choice in choices) box.Items.Add(choice.Label);
            }
            var value = get();
            box.SelectedIndex = choices.ToList().FindIndex(c => EqualityComparer<T>.Default.Equals(c.Value, value));
        }
        finally
        {
            filling = false;
        }
    }
}
