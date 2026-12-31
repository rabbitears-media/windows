using RabbitEars.Core.Session;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>The server's address, typed with the on-screen keyboard or picked from those found on the network.</summary>
public sealed partial class ServerPage : Page
{
    public ServerPage()
    {
        InitializeComponent();
    }

    public ServerViewModel ViewModel { get; private set; } = null!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ViewModel = (ServerViewModel)e.Parameter;
        base.OnNavigatedTo(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => TvFocus.Later(AddressBox);

    private void OnPick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is FoundServerRow server) ViewModel.PickCommand.Execute(server);
    }

    private void OnAddressKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && ViewModel.CheckCommand.CanExecute(null)) ViewModel.CheckCommand.Execute(null);
    }
}
