using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Settings;

namespace RabbitEars.Desktop;

/// <summary>Add Friend: a friend request sent by email; the answer never says whose the email is.</summary>
public sealed partial class AddFriendDialog : ContentDialog
{
    public AddFriendDialog(AddFriendViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Opened += (_, _) => EmailField.Focus(FocusState.Programmatic);
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AddFriendViewModel.Done) && ViewModel.Done) Hide();
        };
    }

    public AddFriendViewModel ViewModel { get; }

    public string DialogTitle => AddFriendViewModel.Title;

    public string HelpText => FriendsText.Help;

    public string EmailLabel => AddFriendViewModel.EmailLabel;

    public string SendText => AddFriendViewModel.SendText;
}
