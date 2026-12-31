using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Settings;

namespace RabbitEars.Desktop;

/// <summary>Says what deleting the adult's account takes with it, then deletes it with their password; the session then signs out.</summary>
public sealed partial class DeleteAccountDialog : ContentDialog
{
    public DeleteAccountDialog(DeleteAccountViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Opened += (_, _) => _ = ViewModel.LoadAsync();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DeleteAccountViewModel.Done) && ViewModel.Done) Hide();
        };
    }

    public DeleteAccountViewModel ViewModel { get; }

    public string DeleteTitle => DeleteAccountViewModel.Title;

    // Only OK once the server says the account can't go.
    private string CloseText(bool allowed, bool loading) => allowed || loading ? "Cancel" : "OK";
}
