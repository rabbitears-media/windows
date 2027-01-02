using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Kiota.Serialization.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Settings;

/// <summary>
/// Settings' Troubleshooting: this device's details and its last errors, as text to copy and as a
/// report to send to the server's Logs. Only the active profile, its household and this device are
/// named; no other person. The clears, each confirmed first, drop unsent changes unsent: Clear cached
/// data, the replica and its artwork loaded again from the server, which needs it answering; Clear
/// all local data, that and every download, where the app downloads; and Reset, everything this
/// device keeps, then signed out.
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

    public const string ClearTitle = "Clear cached data";

    /// <summary>The desktop row's button; the Xbox's row is a button named <see cref="ClearTitle"/>.</summary>
    public const string ClearButton = "Clear…";

    public const string ClearQuestion = "Clear cached data?";
    public const string ConfirmClear = "Clear";
    public const string NeedsConnection = "Needs a connection to your server";
    public const string ClearAllTitle = "Clear all local data";

    /// <summary>The desktop row's button.</summary>
    public const string ClearAllButton = "Clear all…";

    public const string ClearAllQuestion = "Clear all local data?";
    public const string ConfirmClearAll = "Clear all";

    private DeviceFacts? facts;
    private Func<Task<DecoderSupport>>? decoders;

    /// <summary>Clear cached data and Reset, for an adult only: a kid clears nothing.</summary>
    [ObservableProperty]
    public partial bool OffersReset { get; private set; }

    /// <summary>Clear cached data loads everything again, so only while the server answers.</summary>
    [ObservableProperty]
    public partial bool CanClear { get; private set; }

    /// <summary>What Clear cached data removes, or why it can't now.</summary>
    [ObservableProperty]
    public partial string ClearDetail { get; private set; } = "";

    /// <summary>Clear all local data, for an adult where the app downloads.</summary>
    [ObservableProperty]
    public partial bool OffersClearAll { get; private set; }

    /// <summary>What Clear all local data removes, or why it can't now.</summary>
    [ObservableProperty]
    public partial string ClearAllDetail { get; private set; } = "";

    /// <summary>What Reset removes, as the desktop's row says it: the sizes kept here, offline too, then Preferences.</summary>
    [ObservableProperty]
    public partial string ResetRemoves { get; private set; } = "";

    /// <summary>Changes made here the server has yet to take, which either clear loses.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResetMessage), nameof(ClearMessage), nameof(ClearAllMessage))]
    public partial long Pending { get; private set; }

    public string ResetQuestion => $"Reset this {SessionText.Device(session.Client)}?";

    public string ResetMessage =>
        $"This removes everything Rabbit Ears keeps on this {SessionText.Device(session.Client)}, {Kept} included, and signs out." + Lost;

    public string ClearMessage =>
        $"This removes the library and artwork kept on this {SessionText.Device(session.Client)} and loads them again from your server, " +
        $"which can take a few minutes. You stay signed in, and your {Kept} stay." + Lost;

    public string ClearAllMessage =>
        $"This also removes every download on this {SessionText.Device(session.Client)}. You stay signed in, and your preferences stay." + Lost;

    private string Kept => session.Downloads is null ? "preferences" : "downloads and preferences";

    private string Lost => Pending switch
    {
        0 => "",
        1 => " 1 change made here hasn’t reached your server and will be lost.",
        var n => $" {n} changes made here haven’t reached your server and will be lost.",
    };

    [ObservableProperty]
    public partial IReadOnlyList<AboutRow> Rows { get; private set; } = new List<AboutRow>();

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

    /// <summary>The capability snapshot a play request would carry now, as JSON; empty until the page attaches the device.</summary>
    public string CapabilityJson { get; private set; } = "";

    /// <summary>What Send to server log sends: the rows, the capabilities whole, then the errors, cut to what the server keeps.</summary>
    public string Report
    {
        get
        {
            List<string> lines = ["Rabbit Ears troubleshooting", .. Rows.Select(r => $"{r.Label}: {r.Value}")];
            if (CapabilityJson.Length > 0) lines.AddRange(["", "Capabilities", CapabilityJson]);
            if (Errors.Count > 0) lines.AddRange(["", ErrorsCaption, .. Errors]);
            return string.Join("\n", lines);
        }
    }

    /// <summary>The screen and decoders the platform reports, read as the page loads; set before it shows, as the player's are.</summary>
    public void Attach(DeviceFacts facts, Func<Task<DecoderSupport>> decoders) => (this.facts, this.decoders) = (facts, decoders);

    /// <summary>The page copied its <see cref="Text"/>.</summary>
    public void DidCopy() => Status = Copied;

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var signedIn = session.SignedIn ?? throw new InvalidOperationException("No profile is browsing.");
        var endpoint = signedIn.Server.Endpoint;
        var me = signedIn.Me;
        List<AboutRow> rows = SettingsViewModel.AboutRows(session, endpoint);
        rows.Add(new("Sync schema", Schemas(signedIn.Sync.Engine.Ranges)));
        rows.Add(new("Last sync", await LastSyncAsync(signedIn)));
        if (me.Device is { Id: { } id } device) rows.Add(new("Device", $"{device.Name} · {id}"));
        if (me.Household?.Name is { } household) rows.Add(new("Household", household));
        if (signedIn.Profile.Name is { } profile) rows.Add(new("Profile", profile));
        Pending = await PendingAsync(signedIn.Sync.Replica);
        rows.Add(new("Offline changes", Pending.ToString(CultureInfo.InvariantCulture)));
        rows.Add(new("Network", endpoint.IsLocalNetwork ? "Home network" : "Away"));
        if (facts is { } screen && decoders is { } probe)
        {
            var snapshot = Capabilities.Snapshot(await probe(), screen, endpoint.IsLocalNetwork, QualityChoice.Auto);
            rows.AddRange(Summary(snapshot));
            CapabilityJson = Json(snapshot);
        }
        Rows = rows;
        OffersReset = signedIn.Profile.Kind == AccountKind.Adult;
        CanClear = signedIn.Server.Reached != false;
        OffersClearAll = OffersReset && session.Downloads is not null;
        var sizes = await Task.Run(Sizes);
        var downloads = session.Downloads is { } store ? $" · Downloads {MediaText.FileSize(store.UsedBytes)}" : "";
        ClearDetail = CanClear ? sizes : NeedsConnection;
        ClearAllDetail = CanClear ? sizes + downloads : NeedsConnection;
        ResetRemoves = $"{sizes}{downloads} · Preferences";
        Errors = [.. session.Reporter.Recent().Select(e => $"{Local(e.At)} {e.Context}: {e.Message}")];
    }

    /// <summary>
    /// When the replica last caught up, then how sync stands: Never without a replica, Unknown for
    /// one kept from before it recorded when.
    /// </summary>
    private async Task<string> LastSyncAsync(SignedIn signedIn)
    {
        var engine = signedIn.Sync.Engine;
        var state = engine.Unsupported || engine.ServerBehind ? "Needs update"
            : signedIn.Server.Reached == false ? "Offline"
            : engine.Syncing ? "Syncing"
            : "Synced";
        var at = await signedIn.Sync.Replica.LastSyncAsync() is { } held ? held.At is { } when ? Local(when) : "Unknown" : "Never";
        return $"{at} · {state}";
    }

    private static string Schemas(SyncRanges? ranges)
    {
        static string Span(long low, long high) => low == high ? $"{low}" : $"{low}–{high}";
        var mine = $"This app {Span(Replica.SchemaMin, Replica.SchemaMax)}";
        return ranges is { SchemaMin: { } low, SchemaMax: { } high } ? $"{mine} · server {Span(low, high)}" : mine;
    }

    private static async Task<long> PendingAsync(Replica replica)
    {
        try
        {
            return await replica.ReadAsync(db => db.Long(ActionQueue.ChangesQueued) ?? 0);
        }
        catch (ReplicaException)
        {
            return 0;
        }
    }

    /// <summary>The replica and the artwork kept with it, on disk.</summary>
    private string Sizes()
    {
        var artwork = Path.GetFullPath(session.Shelf.Folder);
        long library = 0, art = 0;
        if (Directory.Exists(session.ReplicaFolder))
            foreach (var file in new DirectoryInfo(session.ReplicaFolder).EnumerateFiles("*", SearchOption.AllDirectories))
                if (file.FullName.StartsWith(artwork + Path.DirectorySeparatorChar, StringComparison.Ordinal)) art += file.Length;
                else library += file.Length;
        return $"Library {MediaText.FileSize(library)} · Artwork {MediaText.FileSize(art)}";
    }

    /// <summary>The Apple clients' Video, HDR, Display and Audio rows.</summary>
    private static IEnumerable<AboutRow> Summary(CapabilitySnapshot snapshot)
    {
        var codecs = snapshot.Decoder?.VideoCodecs ?? [];
        var video = codecs.Select(c => $"{CodecName(c.Codec)} up to {c.MaxWidth}×{c.MaxHeight}").ToList();
        var hdr = codecs.SelectMany(c => c.HdrFormats ?? []).Distinct().Select(HdrName).ToList();
        var display = snapshot.Display;
        yield return new("Video", video.Count == 0 ? "None" : string.Join(", ", video));
        yield return new("HDR", hdr.Count == 0 ? "None" : string.Join(", ", hdr));
        yield return new("Display",
            $"{display?.Width}×{display?.Height}, {Math.Round(display?.RefreshRate ?? 0, MidpointRounding.AwayFromZero)} Hz{(display?.HdrFormats is { Count: > 0 } ? ", HDR" : "")}");
        yield return new("Audio", $"{snapshot.AudioRoute?.Channels} channels");
    }

    private static string? CodecName(string? codec) => codec switch
    {
        "h264" => "H.264",
        "hevc" => "HEVC",
        "av1" => "AV1",
        _ => codec,
    };

    // The spec's own words for each format, as the server reads them.
    private static string HdrName(HdrFormat? format) => format switch
    {
        HdrFormat.Hdr10 => "hdr10",
        HdrFormat.Hdr10plus => "hdr10plus",
        HdrFormat.Dolby_vision => "dolby_vision",
        HdrFormat.Hlg => "hlg",
        _ => "unknown",
    };

    private static string Json(CapabilitySnapshot snapshot)
    {
        using var writer = new JsonSerializationWriter();
        writer.WriteObjectValue(null, snapshot);
        using var content = new StreamReader(writer.GetSerializedContent());
        return content.ReadToEnd();
    }

    [RelayCommand]
    private async Task SendAsync()
    {
        Status = null;
        try
        {
            var signedIn = session.SignedIn ?? throw new InvalidOperationException("No profile is browsing.");
            await ErrorReporter.SendTroubleshootingAsync(signedIn.Api, session.Client.AppVersion, Report, session.Time);
            Status = Sent;
        }
        catch (Exception e)
        {
            Status = Describe(e);
        }
    }

    /// <summary>Clears once the page has asked <see cref="ClearQuestion"/>.</summary>
    [RelayCommand]
    private Task ClearAsync() => session.ClearCachedAsync();

    /// <summary>Clears, downloads too, once the page has asked <see cref="ClearAllQuestion"/>.</summary>
    [RelayCommand]
    private Task ClearAllAsync() => session.ClearCachedAsync(downloads: true);

    /// <summary>Resets once the page has asked <see cref="ResetQuestion"/>.</summary>
    [RelayCommand]
    private Task ResetAsync() => session.ResetAsync();

    private string Local(DateTimeOffset? at) => at is { } utc
        ? TimeZoneInfo.ConvertTime(utc, session.Time.LocalTimeZone).ToString("M/d/yyyy, h:mm:ss tt", CultureInfo.InvariantCulture)
        : "";
}
