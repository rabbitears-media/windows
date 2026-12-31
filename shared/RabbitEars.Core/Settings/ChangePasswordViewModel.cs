using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Settings;

/// <summary>Change password: replaces the signed-in adult's password; the server signs out their other devices.</summary>
public sealed partial class ChangePasswordViewModel(SignedIn signedIn) : ObservableObject
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Current { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewError))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string New { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfirmationError))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Confirmation { get; set; } = "";

    public string? NewError => NewPassword.PasswordError(New);

    public string? ConfirmationError => NewPassword.ConfirmationError(New, Confirmation);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>Saved: the page closes the dialog.</summary>
    [ObservableProperty]
    public partial bool Done { get; private set; }

    private bool CanSave => !IsBusy && Current.Length > 0 && NewPassword.Valid(New, Confirmation);

    [RelayCommand(CanExecute = nameof(CanSave))]
    public async Task SaveAsync()
    {
        IsBusy = true;
        Error = null;
        try
        {
            await signedIn.Api.Me.Password.PutAsync(new PasswordChange { CurrentPassword = Current, NewPassword = New });
            Done = true;
        }
        catch (ApiFailure f) when (f.Code == "forbidden")
        {
            Error = "The current password is wrong.";
        }
        catch (ApiFailure f) when (f.Status == 429)
        {
            Error = SessionText.TooMany(f);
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
