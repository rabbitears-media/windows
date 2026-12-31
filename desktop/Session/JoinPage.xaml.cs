using System.ComponentModel;
using Microsoft.UI.Xaml;
using RabbitEars.Core.Session;

namespace RabbitEars.Desktop;

/// <summary>Joining a household with an invite: its code, then the new account's name and password.</summary>
public sealed partial class JoinPage : SessionPage
{
    public JoinPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ViewModel.PropertyChanged += OnChanged;
            FocusStep();
        };
        Unloaded += (_, _) => ViewModel.PropertyChanged -= OnChanged;
    }

    public JoinViewModel ViewModel => (JoinViewModel)Parameter!;

    public string AccountDetail => JoinViewModel.AccountDetail;

    public string HouseholdNote => JoinViewModel.HouseholdNote;

    public string InvalidTitle => JoinViewModel.InvalidTitle;

    public string InvalidDetail => JoinViewModel.InvalidDetail;

    private Visibility OnCode(JoinStep step) => step == JoinStep.Code ? Visibility.Visible : Visibility.Collapsed;

    private Visibility OnAccount(JoinStep step) => step == JoinStep.Account ? Visibility.Visible : Visibility.Collapsed;

    private Visibility OnInvalid(JoinStep step) => step == JoinStep.Invalid ? Visibility.Visible : Visibility.Collapsed;

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(JoinViewModel.Step)) DispatcherQueue.TryEnqueue(FocusStep);
    }

    private void FocusStep()
    {
        if (ViewModel.Step == JoinStep.Code) CodeBox.Focus(FocusState.Programmatic);
        else if (ViewModel.Step == JoinStep.Account) NameBox.Focus(FocusState.Programmatic);
    }
}
