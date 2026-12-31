using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Settings;

/// <summary>
/// Settings' Troubleshooting: this device's details and its last errors, as text to copy and as a
/// report to send to the server's Logs. Only the active profile, its household and this device are
/// named; no other person. Nothing here keeps a cache, a replica or a download, so Reset is the
/// only clear: everything this device keeps, then signed out.
/// </summary>
public sealed partial class TroubleshootingViewModel(AppSession session) : ScreenViewModel
{
    public const string Title = "Troubleshooting";
    public const string ErrorsCaption = "Recent errors";
    public const string CopyText = "Copy details";
    public const string SendText = "Send to server log";
    public const string Sent = "Sent to your server";
    public const string Copied = "Copied";
    public const string ResetTitle = "Reset";
    public const string ResetCallout = "Nuke everything; the factory reset button.";
    public const string ResetDetail = "Preferences";

    /// <summary>The desktop row's button; the Xbox's row is a button named <see cref="ResetTitle"/>.</summary>
    public const string ResetButton = "Reset…";

    public const string ConfirmReset = "Reset";
    public const string CancelReset = "Cancel";

    /// <summary>Reset, for an adult only: a kid clears nothing.</summary>
    [ObservableProperty]
    public partial bool OffersReset { get; private set; }

    public string ResetQuestion => $"Reset this {SessionText.Device(session.Client)}?";

    public string ResetMessage =>
        $"This removes everything Rabbit Ears keeps on this {SessionText.Device(session.Client)}, preferences included, and signs out.";

    [ObservableProperty]
    public partial IReadOnlyList<AboutRow> Rows { get; private set; } = [];

    /// <summary>The last errors this device reported this launch, newest first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrors))]
    [NotifyPropertyChangedFor(nameof(ErrorLines))]
    public partial IReadOnlyList<string> Errors { get; private set; } = [];

    public bool HasErrors => Errors.Count > 0;

    /// <summary><see cref="Errors"/> as one block, a line each.</summary>
    public string ErrorLines => string.Join("\n", Errors);

    /// <summary>What sending or copying came to, as a person reads it.</summary>
    [ObservableProperty]
    public partial string? Status { get; private set; }

    /// <summary>The page as plain text, as Copy details copies it and Send to server log sends it.</summary>
    public string Text
    {
        get
        {
            List<string> lines = ["Rabbit Ears troubleshooting", .. Rows.Select(r => $"{r.Label}: {r.Value}")];
            if (Errors.Count > 0) lines.AddRange(["", ErrorsCaption, .. Errors]);
            return string.Join("\n", lines);
        }
    }

    /// <summary>The page copied its <see cref="Text"/>.</summary>
    public void DidCopy() => Status = Copied;

    protected override Task LoadAsync(CancellationToken cancel)
    {
        var signedIn = session.SignedIn ?? throw new InvalidOperationException("No profile is browsing.");
        var endpoint = signedIn.Server.Endpoint;
        var me = signedIn.Me;
        List<AboutRow> rows = SettingsViewModel.AboutRows(session, endpoint);
        if (me.Device is { Id: { } id } device) rows.Add(new("Device", $"{device.Name} · {id}"));
        if (me.Household?.Name is { } household) rows.Add(new("Household", household));
        if (signedIn.Profile.Name is { } profile) rows.Add(new("Profile", profile));
        rows.Add(new("Network", endpoint.IsLocalNetwork ? "Home network" : "Away"));
        Rows = rows;
        OffersReset = signedIn.Profile.Kind == AccountKind.Adult;
        Errors = [.. session.Reporter.Recent().Select(e => $"{Local(e.At)} {e.Context}: {e.Message}")];
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task SendAsync()
    {
        Status = null;
        try
        {
            var signedIn = session.SignedIn ?? throw new InvalidOperationException("No profile is browsing.");
            await ErrorReporter.SendTroubleshootingAsync(signedIn.Api, session.Client.AppVersion, Text, session.Time);
            Status = Sent;
        }
        catch (Exception e)
        {
            Status = Describe(e);
        }
    }

    /// <summary>Resets once the page has asked <see cref="ResetQuestion"/>.</summary>
    [RelayCommand]
    private Task ResetAsync() => session.ResetAsync();

    private string Local(DateTimeOffset? at) => at is { } utc
        ? TimeZoneInfo.ConvertTime(utc, session.Time.LocalTimeZone).ToString("M/d/yyyy, h:mm:ss tt", CultureInfo.InvariantCulture)
        : "";
}
