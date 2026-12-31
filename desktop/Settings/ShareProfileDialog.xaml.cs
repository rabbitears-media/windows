using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Settings;

namespace RabbitEars.Desktop;

/// <summary>Share a Profile: one of the household's profiles offered by email to an adult of another household.</summary>
public sealed partial class ShareProfileDialog : ContentDialog
{
    public ShareProfileDialog(ShareProfileViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        _ = new Picker<Guid>(ProfileBox, viewModel.Profiles, () => ViewModel.ProfileId, v => ViewModel.ProfileId = v);
        Opened += (_, _) => EmailField.Focus(FocusState.Programmatic);
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShareProfileViewModel.Done) && ViewModel.Done) Hide();
        };
    }

    public ShareProfileViewModel ViewModel { get; }

    public string DialogTitle => ShareProfileViewModel.Title;

    public string EmailLabel => ShareProfileViewModel.EmailLabel;

    public string SendText => ShareProfileViewModel.SendText;
}
