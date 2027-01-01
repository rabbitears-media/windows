using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Playlists;

/// <summary>
/// The rule editor of a smart playlist or station, a dialog over the screen that opens it. Open it
/// with <see cref="LoadAsync"/>; it is done when <see cref="IsDone"/> is true. Rules are online only.
/// </summary>
public sealed partial class SmartRulesViewModel : ObservableObject
{
    public const int GroupLimit = 20;
    public const int ConditionLimit = 50;
    public const int LimitMax = 1000;
    public const string PersonalNote = "Watched, plays and favorites are yours, the owner’s.";

    /// <summary>Under a new list's Smart toggle.</summary>
    public const string SmartNote = "Fills itself from rules you set.";

    public const string UnknownRules = "These rules use something this version of the app doesn’t know. Update the app to change them.";

    private readonly SignedIn signedIn;
    private SmartMatch match = SmartMatch.All;
    private int? playDays;

    public SmartRulesViewModel(SignedIn signedIn, SmartRulesTarget target)
    {
        this.signedIn = signedIn;
        Target = target;
        Name = target.Name;
        Fields = [.. SmartFields.Of(target.Kind).Select(f => new Choice<SmartField>(f, SmartFields.Label(f)))];
        OrderFields =
        [
            new Choice<SmartField?>(null, "the usual order"),
            .. SmartFields.Of(target.Kind).Where(f => SmartFields.TypeOf(f) == SmartValueType.Number).Select(f => new Choice<SmartField?>(f, SmartFields.Label(f))),
        ];
        Groups.Add(NewGroup());
        Groups.CollectionChanged += (_, _) => Counts();
        Counts();
        // Reading rules that exist comes first: nothing is edited until they are read.
        Ready = !target.IsSmart;
    }

    public SmartRulesTarget Target { get; }

    /// <summary>"New smart playlist", "Station rules" or "Edit rules".</summary>
    public string Title => Target.IsNew ? "New smart playlist" : Target.IsStation ? "Station rules" : "Edit rules";

    /// <summary>An existing playlist's name is edited here; a new one's was asked before, and a station has none.</summary>
    public bool NamesList => !Target.IsNew && !Target.IsStation;

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial string? NameError { get; private set; }

    public IReadOnlyList<Choice<SmartMatch>> Matches { get; } = [new(SmartMatch.All, "all"), new(SmartMatch.Any, "any")];

    /// <summary>The fields a condition may name.</summary>
    public IReadOnlyList<Choice<SmartField>> Fields { get; }

    /// <summary>The number fields the matches can be sorted by, behind "the usual order" (a null value).</summary>
    public IReadOnlyList<Choice<SmartField?>> OrderFields { get; }

    public ObservableCollection<SmartGroupDraft> Groups { get; } = [];

    /// <summary>With one group, "Match [all] of these conditions" is that group's match; with several, "of these groups" is the top one.</summary>
    public SmartMatch TopMatch
    {
        get => Groups.Count == 1 ? Groups[0].Match : match;
        set
        {
            if (Groups.Count == 1) Groups[0].Match = value;
            else match = value;
            OnPropertyChanged();
        }
    }

    /// <summary>"of these conditions" for one group, else "of these groups".</summary>
    public string MatchNoun => Groups.Count == 1 ? "of these conditions" : "of these groups";

    [ObservableProperty]
    public partial SmartField? OrderField { get; set; }

    /// <summary>Applies only with <see cref="OrderField"/>.</summary>
    [ObservableProperty]
    public partial bool Descending { get; set; }

    /// <summary>"lowest first" and "highest first", or "most recent first" and "least recent first", for the order field.</summary>
    public IReadOnlyList<string> Directions => OrderField is { } f ? SmartFields.Directions(f) : [];

    /// <summary>Digits of how many titles to keep; blank keeps all.</summary>
    [ObservableProperty]
    public partial string Limit { get; set; } = "";

    [ObservableProperty]
    public partial string? OrderError { get; private set; }

    /// <summary>A refusal no row is named in, or why the rules could not be read.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>False until an existing list's rules are read.</summary>
    [ObservableProperty]
    public partial bool Ready { get; private set; }

    [ObservableProperty]
    public partial bool Busy { get; private set; }

    /// <summary>True once the server holds the rules: the page closes the dialog.</summary>
    [ObservableProperty]
    public partial bool IsDone { get; private set; }

    /// <summary>The new playlist's id once saved.</summary>
    public Guid? CreatedPlaylistId { get; private set; }

    /// <summary>A station's owner is asked <see cref="StationText.RescheduleQuestion"/> once its rules are saved.</summary>
    public bool AsksReschedule => Target.IsStation;

    public bool UsesPersonal => Groups.Any(g => g.Conditions.Any(c => SmartFields.IsPersonal(c.Field)));

    public bool CanAddCondition => ConditionCount < ConditionLimit;

    public bool CanAddGroup => Groups.Count < GroupLimit && CanAddCondition;

    /// <summary>The last row stays, as rules hold at least one.</summary>
    public bool CanRemove => ConditionCount > 1;

    public bool CanSave => Ready && !Busy;

    private int ConditionCount => Groups.Sum(g => g.Conditions.Count);

    partial void OnOrderFieldChanged(SmartField? value) => OnPropertyChanged(nameof(Directions));

    partial void OnReadyChanged(bool value) => OnPropertyChanged(nameof(CanSave));

    partial void OnBusyChanged(bool value) => OnPropertyChanged(nameof(CanSave));

    [RelayCommand(CanExecute = nameof(CanAddGroup))]
    private void AddGroup()
    {
        Groups.Add(NewGroup());
        Counts();
    }

    [RelayCommand(CanExecute = nameof(CanAddCondition))]
    private void AddCondition(SmartGroupDraft group)
    {
        group.Conditions.Add(new SmartConditionDraft(Target.Kind, Fields[0].Value));
        Counts();
    }

    /// <summary>A group's last row takes the group with it.</summary>
    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void RemoveCondition(SmartConditionDraft row)
    {
        var group = Groups.FirstOrDefault(g => g.Conditions.Contains(row));
        if (group is null) return;
        group.Conditions.Remove(row);
        if (group.Conditions.Count == 0) Groups.Remove(group);
        Counts();
    }

    private SmartGroupDraft NewGroup() => new(SmartMatch.All, [new SmartConditionDraft(Target.Kind, Fields[0].Value)]);

    private void Counts()
    {
        OnPropertyChanged(nameof(TopMatch));
        OnPropertyChanged(nameof(MatchNoun));
        OnPropertyChanged(nameof(CanAddCondition));
        OnPropertyChanged(nameof(CanAddGroup));
        OnPropertyChanged(nameof(CanRemove));
        OnPropertyChanged(nameof(UsesPersonal));
        foreach (var g in Groups)
        {
            g.ShowsMatch = Groups.Count > 1;
            g.CanAdd = CanAddCondition;
            foreach (var c in g.Conditions) c.CanRemove = CanRemove;
        }
        AddGroupCommand.NotifyCanExecuteChanged();
        AddConditionCommand.NotifyCanExecuteChanged();
        RemoveConditionCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Reads the rules a smart list has; one that is not smart yet starts from one blank row.</summary>
    public async Task LoadAsync(CancellationToken cancel = default)
    {
        if (!Target.IsSmart) return;
        try
        {
            var rules = await signedIn.Api.Profiles[signedIn.ProfileId].Playlists[Target.PlaylistId!.Value].Rules.GetAsync(cancellationToken: cancel)
                ?? throw new InvalidOperationException("The server sent no rules.");
            if (!Read(rules)) return;
            Error = null;
            Ready = true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Error = ScreenViewModel.Describe(e);
        }
    }

    private bool Read(SmartRules rules)
    {
        // A match, field or operator this client does not know reads as null: it must not be saved over.
        var known = rules.Match is not null && rules.Groups is not null
            && rules.Groups.All(g => g.Match is not null && g.Conditions is not null && g.Conditions.All(c => c.Field is not null && c.Operator is not null));
        if (!known)
        {
            Error = UnknownRules;
            Ready = false;
            return false;
        }
        match = rules.Match!.Value;
        var groups = rules.Groups!.Select(g => new SmartGroupDraft(g.Match!.Value, g.Conditions!.Select(c => new SmartConditionDraft(Target.Kind, c.Field!.Value)
        {
            Operator = c.Operator!.Value,
            Value = c.Text ?? c.Number?.ToString(CultureInfo.InvariantCulture) ?? "",
        }))).ToList();
        Groups.Clear();
        foreach (var g in groups.Count == 0 ? [NewGroup()] : groups) Groups.Add(g);
        OrderField = rules.Order?.Field;
        Descending = rules.Order?.Descending ?? false;
        Limit = rules.Order?.Limit?.ToString(CultureInfo.InvariantCulture) ?? "";
        playDays = rules.Order?.PlayDays;
        Counts();
        return true;
    }

    /// <summary>The rules as the server takes them, values trimmed.</summary>
    public SmartRules Body() => new()
    {
        Match = Groups.Count == 1 ? SmartMatch.All : match,
        Groups =
        [
            .. Groups.Select(g => new SmartGroup
            {
                Match = g.Match,
                Conditions = [.. g.Conditions.Select(Condition)],
            }),
        ],
        Order = new SmartOrder
        {
            Field = OrderField,
            Descending = OrderField is not null && Descending,
            Limit = int.TryParse(Limit.Trim(), CultureInfo.InvariantCulture, out var limit) ? limit : null,
            PlayDays = playDays,
        },
    };

    private static SmartCondition Condition(SmartConditionDraft row)
    {
        var value = row.Value.Trim();
        var condition = new SmartCondition { Field = row.Field, Operator = row.Operator };
        switch (row.Type)
        {
            case SmartValueType.Text: condition.Text = value; break;
            case SmartValueType.Number: condition.Number = long.Parse(value, CultureInfo.InvariantCulture); break;
        }
        return condition;
    }

    private bool Validate()
    {
        NameError = NamesList && string.IsNullOrWhiteSpace(Name) ? "Enter a name." : null;
        var limit = Limit.Trim();
        OrderError = limit.Length == 0 || (limit.All(char.IsAsciiDigit) && int.TryParse(limit, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= LimitMax)
            ? null : $"Enter a whole number from 1 to {LimitMax}, or leave it blank.";
        var rows = Groups.SelectMany(g => g.Conditions).ToList();
        foreach (var row in rows)
        {
            var value = row.Value.Trim();
            row.Error = row.Type switch
            {
                SmartValueType.Text when value.Length == 0 => "Enter a value.",
                SmartValueType.Number when !IsWholeNumber(value) => "Enter a whole number.",
                _ => null,
            };
        }
        Error = null;
        return NameError is null && OrderError is null && rows.All(r => r.Error is null);
    }

    private static bool IsWholeNumber(string text) =>
        long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _) && !text.StartsWith('+');

    /// <summary>Saves the rules; for a new list, makes it first and deletes it again when its rules are refused. A refusal stays in the dialog.</summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync(CancellationToken cancel)
    {
        if (!Validate()) return;
        Busy = true;
        var name = Access.Truncate(Name.Trim(), 100);
        try
        {
            var playlists = signedIn.Api.Profiles[signedIn.ProfileId].Playlists;
            var queue = signedIn.Sync.Queue;
            if (Target.IsNew)
            {
                var id = Guid.CreateVersion7();
                await queue.CreatePlaylistAsync(signedIn.ProfileId, id, Access.Truncate(Target.Name.Trim(), 100), Target.Kind);
                try
                {
                    // The rules need the playlist on the server first.
                    if (await queue.FlushAsync() != FlushResult.Done)
                        throw new HttpRequestException(HttpRequestError.ConnectionError, "The server can't be reached to make the playlist.");
                    await playlists[id].Rules.PutAsync(Body(), cancellationToken: cancel);
                }
                catch
                {
                    try
                    {
                        await queue.DeletePlaylistAsync(signedIn.ProfileId, id);
                        await queue.FlushAsync();
                    }
                    catch (Exception)
                    {
                        // The rules' refusal is what the person needs to read.
                    }
                    throw;
                }
                CreatedPlaylistId = id;
                signedIn.Navigator.Go(new PlaylistRoute(id));
            }
            else
            {
                await playlists[Target.PlaylistId!.Value].Rules.PutAsync(Body(), cancellationToken: cancel);
                if (NamesList && name != Target.Name)
                    await queue.RenamePlaylistAsync(signedIn.ProfileId, Target.PlaylistId.Value, name, Target.Kind);
            }
            signedIn.Sync.Engine.Wake();
            Error = null;
            IsDone = true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Refused(e);
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Reschedule now, for a station's owner who answered the question with Now.</summary>
    public async Task RescheduleAsync(CancellationToken cancel = default)
    {
        if (Target.StationId is { } id) await signedIn.Sync.Queue.RescheduleStationAsync(id, signedIn.ProfileId);
    }

    /// <summary>A 400's fields name rows as groups.i.conditions.j.text, .number, .field or .operator.</summary>
    private void Refused(Exception failure)
    {
        var fields = Access.FieldsOf(failure);
        if (fields.Count == 0)
        {
            Error = ScreenViewModel.Describe(failure);
            return;
        }
        var unplaced = new List<string>();
        OrderError = null;
        foreach (var f in fields)
        {
            var parts = f.Field.Split('.');
            if (f.Field.StartsWith("order.", StringComparison.Ordinal)) OrderError = f.Message;
            else if (parts is ["groups", var g, "conditions", var c, _] && int.TryParse(g, out var gi) && int.TryParse(c, out var ci)
                && gi < Groups.Count && ci < Groups[gi].Conditions.Count)
                Groups[gi].Conditions[ci].Error = f.Message;
            else unplaced.Add(f.Message);
        }
        Error = unplaced.Count == 0 ? null : string.Join(' ', unplaced);
    }
}
