using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Settings;

/// <summary>
/// Delete account…: says what deleting the adult's own account takes with it, then deletes it with
/// their password and signs this device out. The page calls <see cref="LoadAsync"/> as it opens.
/// </summary>
public sealed partial class DeleteAccountViewModel : ObservableObject
{
    public const string Title = "Delete your account?";

    private readonly AppSession session;
    private readonly SignedIn signedIn;

    internal DeleteAccountViewModel(AppSession session)
    {
        this.session = session;
        signedIn = session.SignedIn ?? throw new InvalidOperationException("No profile is browsing.");
    }

    /// <summary>What goes with the account; null until the server says.</summary>
    [ObservableProperty]
    public partial string? Summary { get; private set; }

    /// <summary>The password and Delete account show; otherwise only OK, which closes.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    public partial bool Allowed { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; } = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    public partial string Password { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>Deleted: this device is signing out; the page closes the dialog.</summary>
    [ObservableProperty]
    public partial bool Done { get; private set; }

    private bool CanDelete => !IsBusy && Allowed && Password.Length > 0;

    public async Task LoadAsync()
    {
        try
        {
            var deletion = await signedIn.Api.Me.Deletion.GetAsync();
            (Summary, Allowed) = Describe(deletion);
        }
        catch (Exception e)
        {
            Error = ScreenViewModel.Describe(e);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    public async Task DeleteAsync()
    {
        IsBusy = true;
        Error = null;
        try
        {
            await signedIn.Api.Me.Deletion.PostAsync(new PasswordConfirmation { Password = Password });
        }
        catch (ApiFailure f) when (f.Code == "forbidden")
        {
            Error = "The current password is wrong.";
            return;
        }
        catch (ApiFailure f) when (f.Status == 429)
        {
            Error = SessionText.TooMany(f);
            return;
        }
        catch (Exception e)
        {
            Error = ScreenViewModel.Describe(e);
            return;
        }
        finally
        {
            IsBusy = false;
        }
        Done = true;
        await session.SignOutAsync();
    }

    /// <summary>
    /// What the confirmation says, and whether it offers the deletion: never for the server's only
    /// admin, nor for an outcome this build does not know and so cannot tell.
    /// </summary>
    internal static (string Summary, bool Allowed) Describe(AccountDeletion? deletion)
    {
        const string What = "This deletes your account for good, with your watch history, your playlists and the stations that play them, "
            + "and your stations, and signs out every device signed in as you. It cannot be undone.";
        return deletion?.Outcome switch
        {
            null => ("This version of the app can’t delete your account. Update the app to delete it.", false),
            AccountDeletion_outcome.Refused =>
                ("You are the server’s only admin, so your account stays until you make another account an admin in the admin console.", false),
            AccountDeletion_outcome.Transfer =>
                ($"{What} The household stays, with its kids, and {deletion.NewOwnerName ?? "another adult"} becomes its owner.", true),
            AccountDeletion_outcome.Household =>
                ($"{What} You are the household’s only adult, so the household goes too{Kids(deletion.KidNames ?? [])}.", true),
            _ => ($"{What} The household stays as it is.", true),
        };
    }

    private static string Kids(List<string> names) => names.Count == 0 ? "" : $", with {Joined(names)} and everything of theirs";

    /// <summary>"Mia", "Mia and Leo", "Mia, Leo and Ada".</summary>
    private static string Joined(List<string> names) =>
        names.Count == 1 ? names[0] : $"{string.Join(", ", names[..^1])} and {names[^1]}";
}
