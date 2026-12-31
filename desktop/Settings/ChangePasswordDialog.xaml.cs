using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Settings;

namespace RabbitEars.Desktop;

/// <summary>Changes the adult's password; the dialog's own button only closes it.</summary>
public sealed partial class ChangePasswordDialog : ContentDialog
{
    public ChangePasswordDialog(ChangePasswordViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Opened += (_, _) => CurrentBox.Focus(FocusState.Programmatic);
    }

    public ChangePasswordViewModel ViewModel { get; }

    private string CloseText(bool done) => done ? "Close" : "Cancel";

    private Visibility ShowForm(bool done) => done ? Visibility.Collapsed : Visibility.Visible;
}
