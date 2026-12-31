using System.ComponentModel;
using RabbitEars.Core.Session;
using RabbitEars.Ui;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>Email and password, typed with the on-screen keyboard, with a forgotten password where the server offers one.</summary>
public sealed partial class SignInPage : Page
{
    public SignInPage()
    {
        InitializeComponent();
    }

    public SignInViewModel ViewModel { get; private set; } = null!;

    public string ResetTitle => SignInViewModel.ResetTitle;

    public string ResetDetail => SignInViewModel.ResetDetail;

    public string SentTitle => SignInViewModel.SentTitle;

    public string SentDetail => SignInViewModel.SentDetail;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ViewModel = (SignInViewModel)e.Parameter;
        base.OnNavigatedTo(e);
        ViewModel.PropertyChanged += OnViewModelChanged;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelChanged;
        base.OnNavigatedFrom(e);
    }

    public static Visibility PasswordStep(SignInStep step) => Show.If(step == SignInStep.Password);

    public static Visibility ForgotStep(SignInStep step) => Show.If(step == SignInStep.Forgot);

    public static Visibility SentStep(SignInStep step) => Show.If(step == SignInStep.Sent);

    private void OnLoaded(object sender, RoutedEventArgs e) => TvFocus.Later(EmailBox);

    // Each step puts the focus on its first control.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SignInViewModel.Step)) return;
        switch (ViewModel.Step)
        {
            case SignInStep.Password: TvFocus.Later(EmailBox); break;
            case SignInStep.Forgot: TvFocus.Later(ForgotEmailBox); break;
            case SignInStep.Sent: TvFocus.Later(SentBackButton); break;
        }
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e) => ViewModel.Password = PasswordInput.Password;

    private void OnEmailKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter) PasswordInput.Focus(FocusState.Programmatic);
    }

    private void OnPasswordKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && ViewModel.SignInCommand.CanExecute(null)) ViewModel.SignInCommand.Execute(null);
    }
}
