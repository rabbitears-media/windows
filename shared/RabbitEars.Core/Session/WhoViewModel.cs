using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Session;

/// <summary>
/// A profile at Who's watching. AvatarUrl is server-relative, as the data gives it, for the page to
/// load through the session's connection; without one the page shows Initial on Color.
/// </summary>
public sealed record ProfileRow(Guid Id, string Name, string Initial, string Color, string? AvatarUrl, bool HasPin, string AccessibleName);

/// <summary>Who's watching: the household's profiles, and the PIN pad for one that has a PIN.</summary>
public sealed partial class WhoViewModel : ObservableObject
{
    public const string Title = "Who’s watching?";
    public const int PinLength = 4;
    public const string PinHelp = "Forgot it? An adult in your household can reset it.";
    private const string WrongPin = "Wrong PIN.";
    private const string PinLockedText = "Too many tries. Try again in 15 minutes.";

    private readonly AppSession session;
    private string digits = "";

    internal WhoViewModel(AppSession session, Account? prompt)
    {
        this.session = session;
        var me = session.Me!;
        HouseholdLine = $"This device is in {Format.Words.HouseholdLabel(me.Household?.Name, me.Account?.Name)}.";
        Profiles = [.. session.Profiles.Select(Row)];
        if (prompt?.Id is { } id && Profiles.FirstOrDefault(p => p.Id == id) is { } row) OpenPin(row);
    }

    /// <summary>`This device is in the Smiths’ household.`</summary>
    public string HouseholdLine { get; }

    public ObservableCollection<ProfileRow> Profiles { get; }

    /// <summary>The profile whose PIN the pad asks for; null while the pad is closed.</summary>
    [ObservableProperty]
    public partial ProfileRow? PinProfile { get; private set; }

    /// <summary>`Enter Sam’s PIN`.</summary>
    [ObservableProperty]
    public partial string? PinTitle { get; private set; }

    /// <summary>How many of the four dots are filled.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PinAccessibleName))]
    public partial int PinCount { get; private set; }

    public string PinAccessibleName => $"PIN, {PinCount} of {PinLength} digits entered";

    [ObservableProperty]
    public partial string? PinError { get; private set; }

    /// <summary>Too many wrong PINs: the digits are off until the server lets the profile try again.</summary>
    [ObservableProperty]
    public partial bool PinLocked { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChooseCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Why picking a profile without a PIN failed.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    public IAsyncRelayCommand SignOutCommand => session.SignOutCommand;

    private bool CanChoose => !IsBusy;

    /// <summary>Browses as the profile, or opens the PIN pad for one with a PIN.</summary>
    [RelayCommand(CanExecute = nameof(CanChoose))]
    public Task ChooseAsync(ProfileRow profile)
    {
        Error = null;
        if (!profile.HasPin) return SubmitAsync(profile, null);
        OpenPin(profile);
        return Task.CompletedTask;
    }

    /// <summary>A digit typed or pressed; the fourth submits.</summary>
    [RelayCommand]
    public async Task TypeDigitAsync(string digit)
    {
        if (PinProfile is not { } profile || PinLocked || IsBusy || digit is not [var d] || !char.IsAsciiDigit(d) || digits.Length >= PinLength) return;
        digits += d;
        PinCount = digits.Length;
        PinError = null;
        if (digits.Length == PinLength) await SubmitAsync(profile, digits);
    }

    [RelayCommand]
    public void DeleteDigit()
    {
        if (digits.Length == 0 || IsBusy) return;
        digits = digits[..^1];
        PinCount = digits.Length;
    }

    [RelayCommand]
    public void CancelPin()
    {
        PinProfile = null;
        PinTitle = null;
        PinError = null;
        PinLocked = false;
        ClearDigits();
    }

    private void OpenPin(ProfileRow profile)
    {
        PinProfile = profile;
        PinTitle = $"Enter {Format.Words.Possessive(profile.Name)} PIN";
        PinLocked = session.Profiles.FirstOrDefault(p => p.Id == profile.Id)?.PinLocked == true;
        PinError = PinLocked ? PinLockedText : null;
        ClearDigits();
    }

    private async Task SubmitAsync(ProfileRow row, string? pin)
    {
        if (session.Profiles.FirstOrDefault(p => p.Id == row.Id) is not { } profile) return;
        IsBusy = true;
        try
        {
            await session.ChooseAsync(profile, pin, default);
        }
        catch (ApiFailure f) when (f.Code == "pin_required")
        {
            OpenPin(row);
        }
        catch (ApiFailure f) when (f.Code == "pin_locked")
        {
            if (PinProfile is null) OpenPin(row);
            PinLocked = true;
            PinError = PinLockedText;
            ClearDigits();
        }
        catch (ApiFailure f) when (f.Code == "forbidden" && pin is not null)
        {
            PinError = WrongPin;
            ClearDigits();
        }
        catch (Exception e)
        {
            if (PinProfile is null) Error = ScreenViewModel.Describe(e);
            else
            {
                PinError = ScreenViewModel.Describe(e);
                ClearDigits();
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ClearDigits()
    {
        digits = "";
        PinCount = 0;
    }

    internal static ProfileRow Row(Account p)
    {
        var name = p.Name!;
        var hasPin = p.HasPin == true;
        return new ProfileRow(p.Id!.Value, name, SessionText.Initial(name), SessionText.Color(p), p.AvatarUrl, hasPin, hasPin ? $"{name}, has a PIN" : name);
    }
}
