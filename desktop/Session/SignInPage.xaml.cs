using System.ComponentModel;
using Microsoft.UI.Xaml;
using RabbitEars.Core.Session;

namespace RabbitEars.Desktop;

/// <summary>The sign-in card: the server, then email and password, with the invite code.</summary>
public sealed partial class SignInPage : SessionPage
{
    public SignInPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ViewModel.Server.PropertyChanged += OnAddress;
            EmailBox.Focus(FocusState.Programmatic);
        };
        Unloaded += (_, _) => ViewModel.Server.PropertyChanged -= OnAddress;
    }

    public SignInViewModel ViewModel => (SignInViewModel)Parameter!;

    // A server typed and not yet checked is not the one a sign-in goes to.
    private void OnAddress(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ServerViewModel.Address)) ViewModel.SignInCommand.NotifyCanExecuteChanged();
    }
}
