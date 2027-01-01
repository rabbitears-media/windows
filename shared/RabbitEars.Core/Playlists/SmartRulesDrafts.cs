using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Api.Models;

namespace RabbitEars.Core.Playlists;

/// <summary>One row of the editor: [field] [operator] [value].</summary>
public sealed class SmartConditionDraft(PlaylistKind kind, SmartField first) : ObservableObject
{
    private SmartField chosen = first;
    private SmartOperator op = SmartFields.Operators(first)[0].Value;
    private string value = "";
    private string? error;

    public Guid Id { get; } = Guid.NewGuid();

    public PlaylistKind Kind { get; } = kind;

    /// <summary>Setting it puts the operator back to its type's first and clears a value of another type.</summary>
    public SmartField Field
    {
        get => chosen;
        set
        {
            var old = chosen;
            if (!SetProperty(ref chosen, value)) return;
            Operator = SmartFields.Operators(value)[0].Value;
            if (SmartFields.TypeOf(value) != SmartFields.TypeOf(old)) Value = "";
            OnPropertyChanged(nameof(Type));
            OnPropertyChanged(nameof(Operators));
            OnPropertyChanged(nameof(Unit));
            OnPropertyChanged(nameof(Suggestions));
        }
    }

    public SmartOperator Operator
    {
        get => op;
        set => SetProperty(ref op, value);
    }

    /// <summary>The text, or a number's digits; a boolean has none.</summary>
    public string Value
    {
        get => value;
        set => SetProperty(ref this.value, value);
    }

    /// <summary>Why this row would be, or was, refused; null when nothing is wrong with it.</summary>
    public string? Error
    {
        get => error;
        set => SetProperty(ref error, value);
    }

    public SmartValueType Type => SmartFields.TypeOf(chosen);

    public IReadOnlyList<Choice<SmartOperator>> Operators => SmartFields.Operators(chosen);

    public string? Unit => SmartFields.Unit(chosen);

    public IReadOnlyList<string> Suggestions => SmartFields.Suggestions(chosen, Kind);

    public string FieldLabel => SmartFields.Label(chosen);

    private bool canRemove = true;

    /// <summary>The editor keeps at least one row; set by it.</summary>
    public bool CanRemove
    {
        get => canRemove;
        set => SetProperty(ref canRemove, value);
    }
}

public sealed class SmartGroupDraft(SmartMatch match, IEnumerable<SmartConditionDraft> conditions) : ObservableObject
{
    private SmartMatch match = match;

    public Guid Id { get; } = Guid.NewGuid();

    public SmartMatch Match
    {
        get => match;
        set => SetProperty(ref match, value);
    }

    private bool showsMatch;
    private bool canAdd = true;

    /// <summary>With several groups each card leads with its own "[all] of:"; set by the editor.</summary>
    public bool ShowsMatch
    {
        get => showsMatch;
        set => SetProperty(ref showsMatch, value);
    }

    /// <summary>Whether another condition may be added; set by the editor.</summary>
    public bool CanAdd
    {
        get => canAdd;
        set => SetProperty(ref canAdd, value);
    }

    public ObservableCollection<SmartConditionDraft> Conditions { get; } = [.. conditions];
}
