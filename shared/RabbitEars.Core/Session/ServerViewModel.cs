using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Core.Format;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Session;

/// <summary>A server found on the local network, as the Server page lists it under the field.</summary>
public sealed record FoundServerRow(string Id, string Name, string Address)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Words.List([Name, Address]);
}

/// <summary>
/// The Server page: the address typed, pasted or picked from those found on this network, checked
/// before anything but a request for its Health is sent; and, in the Unencrypted phase, the
/// warning before a local server is used over plain http.
/// </summary>
public sealed partial class ServerViewModel(AppSession session) : ObservableObject
{
    public const string WarningTitle = "This connection isn’t encrypted";

    private CancellationTokenSource? browsing;
    private (ServerEndpoint Endpoint, string? JoinCode)? asking;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    public partial string Address { get; set; } = "";

    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>The error is a server that did not answer, which Check again may find.</summary>
    [ObservableProperty]
    public partial bool CanRetry { get; private set; }

    /// <summary>`Connecting to media.example.com…` while a check runs.</summary>
    [ObservableProperty]
    public partial string? Checking { get; private set; }

    /// <summary>In the Unencrypted phase: whose plain http answer this is and what it exposes.</summary>
    [ObservableProperty]
    public partial string? WarningDetail { get; private set; }

    /// <summary>Servers on this network that answered discovery; empty where it finds none.</summary>
    public ObservableCollection<FoundServerRow> Found { get; } = [];

    private bool CanCheck => Checking is null && Address.Trim().Length > 0;

    /// <summary>Checks the address, then moves on to sign in, to join when it is an invite link, or to the warning.</summary>
    [RelayCommand(CanExecute = nameof(CanCheck))]
    public async Task CheckAsync()
    {
        Error = null;
        CanRetry = false;
        var cancel = browsing?.Token ?? default;
        try
        {
            var join = session.Client.Name == ClientName.Windows ? JoinCode.ParseLink(Address) : null;
            var typed = join?.Server ?? ServerEndpoint.FromInput(Address) ?? throw new Shown("Enter a server address, such as media.example.com.");
            Checking = $"Connecting to {typed.Display}…";
            CheckCommand.NotifyCanExecuteChanged();
            var answered = await session.CheckAsync(typed, cancel);
            if (session.Phase != Phase.Server) return;
            asking = (answered, join?.Code);
            if (session.Secure(answered)) Go();
            else
            {
                WarningDetail = $"{session.NameOf(answered)} at {answered.Display} couldn’t be reached securely. Anyone on this network could read your password and see what you watch.";
                session.ShowUnencrypted();
            }
        }
        catch (Shown e)
        {
            Error = e.Message;
            CanRetry = e.Retryable;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Error = ScreenViewModel.Describe(e);
        }
        finally
        {
            Checking = null;
            CheckCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Fills the field with a server found on this network and checks it.</summary>
    [RelayCommand]
    public Task PickAsync(FoundServerRow server)
    {
        Address = server.Address;
        return CheckAsync();
    }

    /// <summary>Connect without encryption: the person's yes, kept for this server.</summary>
    [RelayCommand]
    public void Connect()
    {
        if (asking is not { } chosen) return;
        session.AgreePlain(chosen.Endpoint);
        Go();
    }

    /// <summary>Go back: to the Server page, with nothing sent.</summary>
    [RelayCommand]
    public void Decline()
    {
        asking = null;
        WarningDetail = null;
        session.ShowServer(Address);
    }

    internal void StartBrowsing()
    {
        if (browsing is not null) return;
        browsing = new CancellationTokenSource();
        if (session.Discovery is { } discovery) _ = BrowseAsync(discovery, browsing.Token);
    }

    internal void StopBrowsing()
    {
        browsing?.Cancel();
        browsing?.Dispose();
        browsing = null;
    }

    private void Go()
    {
        var (endpoint, code) = asking!.Value;
        asking = null;
        WarningDetail = null;
        if (code is not null) session.ShowJoin(endpoint, code);
        else session.ShowSignIn(endpoint);
    }

    private async Task BrowseAsync(IServerDiscovery discovery, CancellationToken cancel)
    {
        try
        {
            await foreach (var found in discovery.BrowseAsync(cancel))
                if (Found.All(f => f.Id != found.Address)) Found.Add(new FoundServerRow(found.Address, found.Name, found.Address));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
        }
    }
}
