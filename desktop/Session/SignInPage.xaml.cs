using System.ComponentModel;
using Microsoft.UI.Xaml;
using RabbitEars.Core.Session;

namespace RabbitEars.Desktop;

/// <summary>Email and password, with the password reset and the invite code, for the server just chosen.</summary>
public sealed partial class SignInPage : SessionPage
{
    public SignInPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ViewModel.PropertyChanged += OnChanged;
            FocusStep();
        };
        Unloaded += (_, _) => ViewModel.PropertyChanged -= OnChanged;
    }

    public SignInViewModel ViewModel => (SignInViewModel)Parameter!;

    public string ResetTitle => SignInViewModel.ResetTitle;

    public string ResetDetail => SignInViewModel.ResetDetail;

    public string SentTitle => SignInViewModel.SentTitle;

    public string SentDetail => SignInViewModel.SentDetail;

    private Visibility OnPassword(SignInStep step) => step == SignInStep.Password ? Visibility.Visible : Visibility.Collapsed;

    private Visibility OnForgot(SignInStep step) => step == SignInStep.Forgot ? Visibility.Visible : Visibility.Collapsed;

    private Visibility OnSent(SignInStep step) => step == SignInStep.Sent ? Visibility.Visible : Visibility.Collapsed;

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SignInViewModel.Step)) DispatcherQueue.TryEnqueue(FocusStep);
    }

    private void FocusStep()
    {
        if (ViewModel.Step == SignInStep.Password) EmailBox.Focus(FocusState.Programmatic);
        else if (ViewModel.Step == SignInStep.Forgot) ResetEmailBox.Focus(FocusState.Programmatic);
    }
}
