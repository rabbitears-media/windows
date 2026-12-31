using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Settings;

namespace RabbitEars.Desktop;

/// <summary>The adult's own PIN: set, changed or removed, then the dialog closes.</summary>
public sealed partial class OwnPinDialog : ContentDialog
{
    public OwnPinDialog(OwnPinViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Opened += (_, _) => PinField.Focus(FocusState.Programmatic);
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OwnPinViewModel.Done) && ViewModel.Done) Hide();
        };
    }

    public OwnPinViewModel ViewModel { get; }

    public string RemoveText => OwnPinViewModel.RemoveText;
}
