using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Session;

namespace RabbitEars.Desktop;

/// <summary>The sign-in card before a server is found, and the alert for one that answers only over plain http.</summary>
public sealed partial class ServerPage : SessionPage
{
    private bool asking;

    public ServerPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ViewModel.PropertyChanged += OnChanged;
            Step();
        };
        Unloaded += (_, _) => ViewModel.PropertyChanged -= OnChanged;
    }

    public ServerViewModel ViewModel => (ServerViewModel)Parameter!;

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ServerViewModel.WarningDetail)) DispatcherQueue.TryEnqueue(Step);
    }

    private void Step()
    {
        if (string.IsNullOrEmpty(ViewModel.WarningDetail)) AddressField.FocusAddress();
        else _ = AskAsync();
    }

    // Only its buttons close it, each by changing what the check holds; Cancel is the default, as on macOS.
    private async Task AskAsync()
    {
        if (asking) return;
        asking = true;
        var result = await new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = ServerViewModel.WarningTitle,
            Content = new TextBlock { Text = ViewModel.WarningDetail, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "Connect without encryption",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        }.ShowAsync();
        asking = false;
        if (result == ContentDialogResult.Primary) ViewModel.ConnectCommand.Execute(null);
        else ViewModel.DeclineCommand.Execute(null);
    }
}
