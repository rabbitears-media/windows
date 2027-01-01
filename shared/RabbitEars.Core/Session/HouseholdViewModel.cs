using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;

namespace RabbitEars.Core.Session;

/// <summary>A household this device can be in; Detail is `Yours` for the adult's own, `Visiting` for the rest.</summary>
public sealed record HouseholdRow(Guid Id, string Name, string Detail)
{
    /// <summary>`The Riveras · Visiting`.</summary>
    public string Label => $"{Name} · {Detail}";

    // The container's screen-reader name comes from ToString.
    public override string ToString() => Label;
}

/// <summary>After an adult in several households signs in: which one this device is in, before Who's watching.</summary>
public sealed partial class HouseholdViewModel : ObservableObject
{
    private readonly AppSession session;

    internal HouseholdViewModel(AppSession session, IReadOnlyList<HouseholdChoice> choices)
    {
        this.session = session;
        var device = SessionText.Device(session.Client);
        Title = $"Which household is this {device} in?";
        Note = $"Your choice will be remembered on this {device}.";
        // The server lists the adult's own first.
        Households = [.. choices.Select((h, i) => new HouseholdRow(h.Id!.Value, string.IsNullOrWhiteSpace(h.Name) ? "Household" : h.Name, i == 0 ? "Yours" : "Visiting"))];
    }

    public string Title { get; }

    public string Note { get; }

    public ObservableCollection<HouseholdRow> Households { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChooseCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    private bool CanChoose => !IsBusy;

    /// <summary>Moves this device into the household, then shows its Who's watching; a failed move keeps the choice showing.</summary>
    [RelayCommand(CanExecute = nameof(CanChoose))]
    public async Task ChooseAsync(HouseholdRow household)
    {
        IsBusy = true;
        Error = null;
        try
        {
            await session.ChooseHouseholdAsync(household.Id, household == Households[0], default);
        }
        catch (Exception e)
        {
            Error = ScreenViewModel.Describe(e);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
