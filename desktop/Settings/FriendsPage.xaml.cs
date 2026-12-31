using Microsoft.UI.Xaml;
using RabbitEars.Core.Settings;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

/// <summary>Settings' Friends: requests to answer, friends to remove, and requests sent to withdraw.</summary>
public sealed partial class FriendsPage : ScreenPage
{
    private bool dialogShown;

    public FriendsPage()
    {
        InitializeComponent();
    }

    public FriendsViewModel ViewModel => (FriendsViewModel)Screen!;

    public string PageTitle => FriendsViewModel.Title;

    public string AddText => FriendsViewModel.AddText;

    public string RequestsCaption => FriendsViewModel.RequestsCaption;

    public string FriendsCaption => FriendsViewModel.FriendsCaption;

    public string NoneText => FriendsText.None;

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is FriendRequestRow request) Submit.Run(ViewModel.AcceptCommand, request);
    }

    private void OnDecline(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is FriendRequestRow request) Submit.Run(ViewModel.DeclineCommand, request);
    }

    private void OnWithdraw(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is SentRequestRow request) Submit.Run(ViewModel.WithdrawCommand, request);
    }

    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is not FriendRow friend || dialogShown) return;
        dialogShown = true;
        try
        {
            if (await StationDialogs.AskAsync(XamlRoot, FriendsText.RemoveTitle(friend.Name), FriendsText.RemoveMessage, FriendsViewModel.RemoveButton, "Cancel", noIsDefault: true))
                Submit.Run(ViewModel.RemoveCommand, friend);
        }
        finally
        {
            dialogShown = false;
        }
    }

    // One dialog at a time: a second ShowAsync on the same window throws.
    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        if (dialogShown) return;
        dialogShown = true;
        try
        {
            await new AddFriendDialog(ViewModel.CreateAddFriend()) { XamlRoot = XamlRoot }.ShowAsync();
        }
        finally
        {
            dialogShown = false;
        }
    }
}
