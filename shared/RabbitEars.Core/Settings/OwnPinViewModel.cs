using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Settings;

/// <summary>PIN…: the adult browsing sets, changes or removes their own PIN, asked for when anyone switches to them.</summary>
public sealed partial class OwnPinViewModel : ObservableObject
{
    public const int Length = 4;
    public const string RemoveText = "Remove PIN";

    private readonly AppSession session;
    private readonly SignedIn signedIn;

    internal OwnPinViewModel(AppSession session)
    {
        this.session = session;
        signedIn = session.SignedIn ?? throw new InvalidOperationException("No profile is browsing.");
        var profile = signedIn.Profile;
        var name = profile.Name ?? "";
        HasPin = profile.HasPin == true;
        Title = HasPin ? $"Change {Format.Words.Possessive(name)} PIN" : $"Set a PIN for {name}";
        Detail = $"Four digits, asked for when switching to {name} on any device.";
    }

    /// <summary>`Set a PIN for Sam`, or `Change Sam’s PIN` once there is one.</summary>
    public string Title { get; }

    public string Detail { get; }

    /// <summary>Remove PIN shows while the profile has one.</summary>
    public bool HasPin { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfirmationError))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Pin { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfirmationError))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Confirmation { get; set; } = "";

    /// <summary>Shown once a confirmation is typed.</summary>
    public string? ConfirmationError => Confirmation.Length > 0 && Confirmation != Pin ? "PINs don’t match." : null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(RemoveCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>Saved or removed: the page closes the dialog.</summary>
    [ObservableProperty]
    public partial bool Done { get; private set; }

    private bool CanSave => !IsBusy && Pin.Length == Length && Pin.All(char.IsAsciiDigit) && Confirmation == Pin;

    private bool CanRemove => !IsBusy && HasPin;

    [RelayCommand(CanExecute = nameof(CanSave))]
    public Task SaveAsync() => SetAsync(Pin);

    [RelayCommand(CanExecute = nameof(CanRemove))]
    public Task RemoveAsync() => SetAsync(null);

    private async Task SetAsync(string? pin)
    {
        IsBusy = true;
        Error = null;
        try
        {
            var profile = signedIn.Profile;
            var pins = signedIn.Api.Profiles[profile.Id!.Value].Pin;
            if (pin is null) await pins.DeleteAsync();
            else await pins.PutAsync(new PinRequest { Pin = pin });
            // Setting a PIN clears its failures and lock.
            profile.HasPin = pin is not null;
            profile.PinLocked = false;
            session.UpdateProfile(profile);
            Done = true;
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
