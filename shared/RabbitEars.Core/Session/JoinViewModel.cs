using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Session;

/// <summary>What the join page shows: the code field, the account form for a code found, or that the invite is no longer valid.</summary>
public enum JoinStep
{
    Code,
    Account,
    Invalid,
}

/// <summary>
/// Joining a household with an invite code on the desktop: look the code up, then create the
/// account, which signs this device in as a password sign-in does.
/// </summary>
public sealed partial class JoinViewModel(AppSession session, ServerEndpoint endpoint, string? code) : ObservableObject
{
    public const string AccountDetail = "Create your account to join.";
    public const string InvalidTitle = "This invite is no longer valid.";
    public const string InvalidDetail = "Ask the person who invited you for a new one.";
    public const string HouseholdNote = "This device will show your household.";

    private string? found;

    public string ServerName => session.NameOf(endpoint);

    public string ServerAddress => endpoint.Display;

    public bool Encrypted => endpoint.Encrypted;

    /// <summary>The desktop's editable server field, which checks a changed address before a code is looked up.</summary>
    public ServerViewModel Server => session.Server;

    /// <summary>The code as typed, or an invite link pasted whole.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LookUpCommand))]
    public partial string Code { get; set; } = code ?? "";

    [ObservableProperty]
    public partial JoinStep Step { get; private set; }

    /// <summary>`Sam invited you to Media`, once the code is found.</summary>
    [ObservableProperty]
    public partial string? Invited { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PasswordError))]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string Password { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfirmationError))]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string Confirmation { get; set; } = "";

    public string? PasswordError => NewPassword.PasswordError(Password);

    public string? ConfirmationError => NewPassword.ConfirmationError(Password, Confirmation);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LookUpCommand), nameof(CreateCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    private bool CanLookUp => !IsBusy && Code.Trim().Length > 0;

    private bool CanCreate => !IsBusy && found is not null && Name.Trim().Length > 0 && NewPassword.Valid(Password, Confirmation);

    [RelayCommand(CanExecute = nameof(CanLookUp))]
    public async Task LookUpAsync()
    {
        Error = null;
        if (!string.Equals(session.Server.Address.Trim(), endpoint.Display, StringComparison.OrdinalIgnoreCase))
        {
            await session.Server.CheckAsync();
            return;
        }
        var link = JoinCode.ParseLink(Code);
        // An invite to another server is that server's to check, as the Server page checks a link pasted there.
        if (link is { } elsewhere && !string.Equals(elsewhere.Server.Display, endpoint.Display, StringComparison.OrdinalIgnoreCase))
        {
            session.ShowServer(Code.Trim());
            await session.Server.CheckAsync();
            return;
        }
        if ((link?.Code ?? JoinCode.Normalize(Code)) is not { } normal)
        {
            Error = "Enter all eight characters.";
            return;
        }
        IsBusy = true;
        try
        {
            using var anonymous = session.Anonymous(endpoint);
            var preview = await anonymous.Api.Join[normal].GetAsync();
            found = normal;
            Invited = $"{(string.IsNullOrWhiteSpace(preview?.InvitedBy) ? "Someone" : preview.InvitedBy)} invited you to {ServerName}";
            if (Name.Length == 0) Name = preview?.Name ?? "";
            Step = JoinStep.Account;
        }
        catch (ApiFailure f) when (f.NotFound)
        {
            Step = JoinStep.Invalid;
        }
        catch (Exception e)
        {
            Error = await session.ExplainAsync(e, endpoint, default);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Create account: the account joins the household and this device signs in as it.</summary>
    [RelayCommand(CanExecute = nameof(CanCreate))]
    public async Task CreateAsync()
    {
        IsBusy = true;
        Error = null;
        try
        {
            using var anonymous = session.Anonymous(endpoint);
            var result = await anonymous.Api.Join[found!].PostAsync(new AcceptRequest
            {
                Name = Name.Trim(),
                Password = Password,
                DeviceName = session.DeviceName,
                Platform = Platform.Web,
            });
            await session.AdoptAsync(endpoint, result, result?.Households, default);
        }
        catch (ApiFailure f) when (f.NotFound)
        {
            Step = JoinStep.Invalid;
        }
        catch (Exception e)
        {
            Error = await session.ExplainAsync(e, endpoint, default);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Another code: back to the code field.</summary>
    [RelayCommand]
    public void Restart()
    {
        found = null;
        Error = null;
        Step = JoinStep.Code;
    }

    /// <summary>Back to sign in with a password.</summary>
    [RelayCommand]
    public void Back() => session.ShowPassword(endpoint);
}

/// <summary>A password being chosen with its confirmation, as the join and change password forms check it before the server does.</summary>
internal static class NewPassword
{
    public const int MinimumLength = 12;

    /// <summary>Shown once something is typed.</summary>
    public static string? PasswordError(string password) =>
        password.Length > 0 && password.Length < MinimumLength ? "Use at least 12 characters." : null;

    public static string? ConfirmationError(string password, string confirmation) =>
        confirmation.Length > 0 && confirmation != password ? "Passwords don’t match." : null;

    public static bool Valid(string password, string confirmation) => password.Length >= MinimumLength && confirmation == password;
}
