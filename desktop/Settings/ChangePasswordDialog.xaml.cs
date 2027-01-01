using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Settings;

namespace RabbitEars.Desktop;

/// <summary>Changes the adult's password, then the dialog closes.</summary>
public sealed partial class ChangePasswordDialog : ContentDialog
{
    public ChangePasswordDialog(ChangePasswordViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Opened += (_, _) => CurrentBox.Focus(FocusState.Programmatic);
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ChangePasswordViewModel.Done) && ViewModel.Done) Hide();
        };
    }

    public ChangePasswordViewModel ViewModel { get; }
}
