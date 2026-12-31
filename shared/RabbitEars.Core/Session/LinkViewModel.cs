using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Session;

public enum LinkState
{
    Starting,
    Waiting,
    Expired,
    Denied,
    Failed,
}

/// <summary>
/// Link this Xbox: asks the server for a code, shows it with its QR code, and polls until an adult
/// approves it on another device, which signs the Xbox in. The session runs it while the Link page
/// is the phase and the app is in the foreground.
/// </summary>
public sealed partial class LinkViewModel(AppSession session, ServerEndpoint endpoint) : ObservableObject
{
    public const string Title = "Link this Xbox";

    /// <summary>The server asks for a poll every 5 seconds.</summary>
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    /// <summary>The longest a failed poll multiplies the interval by.</summary>
    private const int LongestBackoff = 30;

    private DeviceLinkCreated? link;
    private CancellationTokenSource? running;

    /// <summary>`media.example.com/link`, to type where the QR code cannot be scanned.</summary>
    [ObservableProperty]
    public partial string Address { get; private set; } = LinkAddress(endpoint, null);

    /// <summary>The code as the server gives it, `XXXX-XXXX`.</summary>
    [ObservableProperty]
    public partial string? Code { get; private set; }

    /// <summary>The server's PNG of the link; null until it loads, or when it doesn't.</summary>
    [ObservableProperty]
    public partial byte[]? QrPng { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRenew))]
    public partial LinkState State { get; private set; }

    /// <summary>What is happening to the code, a countdown while it waits.</summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "Getting a code.";

    /// <summary>Get a new code shows once this one is done with.</summary>
    public bool CanRenew => State is LinkState.Expired or LinkState.Denied or LinkState.Failed;

    /// <summary>Get a new code.</summary>
    [RelayCommand]
    public void Renew()
    {
        Stop();
        link = null;
        Start();
    }

    /// <summary>Sign in with a password instead.</summary>
    [RelayCommand]
    public void UsePassword() => session.ShowPassword(endpoint);

    [RelayCommand]
    public void ChangeServer() => session.ShowServer(endpoint.Display);

    /// <summary>Gets a code, or goes on waiting on the one shown; a code done with stays until Renew.</summary>
    internal void Start()
    {
        if (running is not null || (link is not null && State != LinkState.Waiting)) return;
        running = new CancellationTokenSource();
        _ = RunAsync(running.Token);
    }

    internal void Stop()
    {
        running?.Cancel();
        running?.Dispose();
        running = null;
    }

    private async Task RunAsync(CancellationToken cancel)
    {
        using var anonymous = session.Anonymous(endpoint);
        try
        {
            if (link is null && !await CreateAsync(anonymous, cancel)) return;
            _ = CountdownAsync(cancel);
            await PollAsync(anonymous, link!, cancel);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
        }
    }

    private async Task<bool> CreateAsync(ServerConnection anonymous, CancellationToken cancel)
    {
        State = LinkState.Starting;
        Status = "Getting a code.";
        Code = null;
        QrPng = null;
        DeviceLinkCreated? created;
        try
        {
            created = await anonymous.Api.DeviceLinks.PostAsync(new DeviceLinkInput { DeviceName = session.DeviceName, Platform = Platform.Web }, cancellationToken: cancel);
            if (created is not { Id: not null, PollToken: not null, Code: not null, ExpiresAt: not null }) throw new InvalidDataException("The link answer could not be read.");
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            Fail(await session.ExplainAsync(e, endpoint, cancel));
            return false;
        }
        link = created;
        Code = created.Code;
        State = LinkState.Waiting;
        // The server answered, so it is the one to name; the code shows meanwhile.
        _ = LearnAddressAsync();
        try
        {
            using var png = new MemoryStream();
            if (await anonymous.Api.DeviceLinks[created.Id.Value].Qr.GetAsync(q => q.QueryParameters.Token = created.PollToken, cancel) is { } stream)
                await stream.CopyToAsync(png, cancel);
            QrPng = png.ToArray();
        }
        catch (Exception) when (!cancel.IsCancellationRequested)
        {
            // The code and address still show.
        }
        return true;
    }

    /// <summary>
    /// Polls until the link is decided. A server that does not answer, or answers with an error,
    /// is asked less often each time, until the code runs out, as it may still be approved
    /// meanwhile; a link it no longer knows has expired.
    /// </summary>
    private async Task PollAsync(ServerConnection anonymous, DeviceLinkCreated created, CancellationToken cancel)
    {
        var failures = 0;
        while (true)
        {
            await Task.Delay(Wait(failures), session.Time, cancel);
            DeviceLinkPoll? poll;
            try
            {
                poll = await anonymous.Api.DeviceLinks[created.Id!.Value].GetAsync(q => q.QueryParameters.Token = created.PollToken, cancel);
                failures = 0;
            }
            catch (ApiFailure f) when (f.NotFound)
            {
                Finish(LinkState.Expired, "This code expired.");
                return;
            }
            catch (Exception e) when (!cancel.IsCancellationRequested)
            {
                if ((e is not ApiFailure || e is ApiFailure { ClientTooOld: true }) && await session.MismatchAsync(e, endpoint, cancel) is { } mismatch)
                {
                    Fail(mismatch.ToString());
                    return;
                }
                if (session.Time.GetUtcNow() >= created.ExpiresAt)
                {
                    Finish(LinkState.Expired, "This code expired.");
                    return;
                }
                failures++;
                continue;
            }
            if (poll?.SignIn is { } result)
            {
                Stop();
                try
                {
                    // The approval that signs in moves the session on; it never asks which household.
                    await session.AdoptAsync(endpoint, result, null, default);
                }
                catch (Exception e)
                {
                    Fail(await session.ExplainAsync(e, endpoint, default));
                }
                return;
            }
            switch (poll?.Status)
            {
                case DeviceLinkStatus.Denied:
                    Finish(LinkState.Denied, "This code was turned down.");
                    return;
                case DeviceLinkStatus.Expired:
                    Finish(LinkState.Expired, "This code expired.");
                    return;
            }
        }
    }

    /// <summary>The wait before a poll: the interval, then after each failure in a row 1, 2, 4, 8, 16 and at most 30 times it.</summary>
    internal static TimeSpan Wait(int failures) => Interval * Math.Min(Math.Pow(2, Math.Max(failures - 1, 0)), LongestBackoff);

    private async Task CountdownAsync(CancellationToken cancel)
    {
        try
        {
            while (State == LinkState.Waiting && link?.ExpiresAt is { } expires)
            {
                var left = expires - session.Time.GetUtcNow();
                if (left <= TimeSpan.Zero)
                {
                    Finish(LinkState.Expired, "This code expired.");
                    return;
                }
                Status = $"Waiting for approval. This code expires in {SessionText.Clock(left)}.";
                await Task.Delay(TimeSpan.FromSeconds(1), session.Time, cancel);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Finish(LinkState state, string status)
    {
        Stop();
        State = state;
        Status = status;
    }

    private void Fail(string error) => Finish(LinkState.Failed, error);

    private async Task LearnAddressAsync() => Address = LinkAddress(endpoint, (session.Known(endpoint) ?? await session.LearnAsync(endpoint))?.PublicUrl);

    /// <summary>At the public address the server names when it has one, as the QR code is; a port shows unless it is the scheme's own.</summary>
    private static string LinkAddress(ServerEndpoint endpoint, string? publicUrl)
    {
        var url = Uri.TryCreate(publicUrl, UriKind.Absolute, out var named) && (named.Scheme == Uri.UriSchemeHttps || named.Scheme == Uri.UriSchemeHttp)
            ? named
            : endpoint.BaseUri;
        return (url.IsDefaultPort ? url.Host : $"{url.Host}:{url.Port}") + "/link";
    }
}
