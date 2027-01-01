using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Session;

/// <summary>What the sign-in page shows: the password form, the forgotten-password form, or that the email is on its way.</summary>
public enum SignInStep
{
    Password,
    Forgot,
    Sent,
}

/// <summary>Email and password at a checked server, with a forgotten password where the server can email a reset link.</summary>
public sealed partial class SignInViewModel(AppSession session, ServerEndpoint endpoint) : ObservableObject
{
    public const string ResetTitle = "Reset your password";
    public const string ResetDetail = "We’ll email you a link to choose a new one.";
    public const string SentTitle = "Check your email";
    public const string SentDetail = "If that address has an account, a reset link is on its way.";

    [ObservableProperty]
    public partial string ServerName { get; private set; } = session.NameOf(endpoint);

    public string ServerAddress => endpoint.Display;

    /// <summary>The desktop's editable server field, which checks a changed address before anything is sent to it.</summary>
    public ServerViewModel Server => session.Server;

    /// <summary>False for a plain http server the person agreed to, which the page marks Not encrypted.</summary>
    public bool Encrypted => endpoint.Encrypted;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand), nameof(SendResetCommand))]
    public partial string Email { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    public partial string Password { get; set; } = "";

    [ObservableProperty]
    public partial SignInStep Step { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand), nameof(SendResetCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>Forgot password? shows only where the server says it can email a reset link.</summary>
    [ObservableProperty]
    public partial bool OffersPasswordReset { get; private set; }

    /// <summary>Have an invite code? shows on the desktop.</summary>
    public bool OffersJoin => session.Client.Name == ClientName.Windows;

    /// <summary>Use a code instead shows on the Xbox, which signs in with the TV link code first.</summary>
    public bool OffersLink => session.Client.Name == ClientName.Xbox;

    /// <summary>False while the server field holds an address not yet checked, which the form would not be signing in at.</summary>
    private bool AtServer => string.Equals(session.Server.Address.Trim(), endpoint.Display, StringComparison.OrdinalIgnoreCase);

    private bool CanSignIn => !IsBusy && AtServer && Email.Trim().Length > 0 && Password.Length > 0;

    private bool CanSendReset => !IsBusy && Email.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanSignIn))]
    public async Task SignInAsync()
    {
        IsBusy = true;
        Error = null;
        try
        {
            using var anonymous = session.Anonymous(endpoint);
            var result = await anonymous.Api.Auth.SignIn.PostAsync(new SignInRequest
            {
                Email = Email.Trim(),
                Password = Password,
                DeviceName = session.DeviceName,
                // The spec names no Windows platform; the server's own web pages are the nearest.
                Platform = Platform.Web,
            });
            await session.AdoptAsync(endpoint, result, result?.Households, default);
        }
        catch (ApiFailure f) when (f.SignedOut)
        {
            Error = "Email or password is wrong.";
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

    [RelayCommand]
    public void ForgotPassword()
    {
        Error = null;
        Step = SignInStep.Forgot;
    }

    /// <summary>Send Reset Link: the same answer whether or not the address has an account.</summary>
    [RelayCommand(CanExecute = nameof(CanSendReset))]
    public async Task SendResetAsync()
    {
        IsBusy = true;
        Error = null;
        try
        {
            using var anonymous = session.Anonymous(endpoint);
            await anonymous.Api.Auth.PasswordResets.PostAsync(new PasswordResetRequest { Email = Email.Trim() });
            Step = SignInStep.Sent;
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

    /// <summary>Back to sign in.</summary>
    [RelayCommand]
    public void BackToSignIn()
    {
        Error = null;
        Step = SignInStep.Password;
    }

    [RelayCommand]
    public void ChangeServer() => session.ShowServer(endpoint.Display);

    [RelayCommand]
    public void Join() => session.ShowJoin(endpoint, null);

    [RelayCommand]
    public void UseCode() => session.ShowLink(endpoint);

    /// <summary>The server's name and whether it emails reset links, from its Health.</summary>
    internal async Task LearnAsync()
    {
        if ((session.Known(endpoint) ?? await session.LearnAsync(endpoint)) is not { } health) return;
        ServerName = session.NameOf(endpoint);
        OffersPasswordReset = health.PasswordReset == true;
    }
}
