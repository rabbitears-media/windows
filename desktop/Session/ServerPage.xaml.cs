using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Session;

namespace RabbitEars.Desktop;

/// <summary>The server's address, the servers found on the network, and the warning for one that answers only over plain http.</summary>
public sealed partial class ServerPage : SessionPage
{
    public ServerPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ViewModel.PropertyChanged += OnChanged;
            FocusStep();
        };
        Unloaded += (_, _) => ViewModel.PropertyChanged -= OnChanged;
    }

    public ServerViewModel ViewModel => (ServerViewModel)Parameter!;

    public string WarningTitle => ServerViewModel.WarningTitle;

    private Visibility ShowForm(string? warning) => string.IsNullOrEmpty(warning) ? Visibility.Visible : Visibility.Collapsed;

    private void OnPick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is FoundServerRow row) Submit.Run(ViewModel.PickCommand, row);
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ServerViewModel.WarningDetail)) DispatcherQueue.TryEnqueue(FocusStep);
    }

    // Cancel is the default of the warning, as on macOS.
    private void FocusStep() =>
        (string.IsNullOrEmpty(ViewModel.WarningDetail) ? (Control)AddressBox : DeclineButton).Focus(FocusState.Programmatic);
}
