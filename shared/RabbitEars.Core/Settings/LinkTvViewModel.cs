using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Settings;

public enum LinkTvStep
{
    /// <summary>No whole code yet, or one the server could not answer for.</summary>
    Entering,

    /// <summary>The device that asked, to link or turn away.</summary>
    Found,

    Done,

    /// <summary>The server takes a code only from the adult who signed in on this device, while their profile is active.</summary>
    NeedsAdult,
}

/// <summary>
/// Link a TV from the desktop, as the server's /link page does: the adult enters the code a TV
/// shows, sees which device asked, and links it or turns it away.
/// </summary>
public sealed partial class LinkTvViewModel(SignedIn signedIn) : ObservableObject
{
    public const string NeedsAdultText = "Only the adult who signed in on this device can link a TV. Switch to their profile first.";

    /// <summary>The code as typed: letters and digits, uppercased, a dash after the fourth. A changed code starts over.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LookUpCommand))]
    public partial string Code { get; set; } = "";

    [ObservableProperty]
    public partial LinkTvStep Step { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LinkCommand), nameof(DenyCommand), nameof(LookUpCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Found: the device's name.</summary>
    [ObservableProperty]
    public partial string? DeviceName { get; private set; }

    /// <summary>Found: `Roku · Asked to sign in 2 minutes ago`.</summary>
    [ObservableProperty]
    public partial string? Asked { get; private set; }

    /// <summary>Found: `The code expires in 9 minutes.`</summary>
    [ObservableProperty]
    public partial string? Expires { get; private set; }

    /// <summary>Found, for a device that asked from outside the server's network.</summary>
    [ObservableProperty]
    public partial string? Warning { get; private set; }

    /// <summary>`The TV will show the Smiths’ household. PINs still apply.`</summary>
    public string Shows => $"The TV will show {Household}. PINs still apply.";

    [ObservableProperty]
    public partial string? DoneTitle { get; private set; }

    [ObservableProperty]
    public partial string? DoneDetail { get; private set; }

    private string Household => Format.Words.HouseholdLabel(signedIn.Me.Household?.Name, signedIn.Profile.Name);

    private bool Complete => Code.Length == 9;

    private bool CanLookUp => !IsBusy && Complete && Step == LinkTvStep.Entering && Error is null;

    private bool CanDecide => !IsBusy && Step == LinkTvStep.Found;

    partial void OnCodeChanged(string value)
    {
        var dashed = Session.JoinCode.Dashed(value);
        if (dashed != value)
        {
            Code = dashed;
            return;
        }
        Step = LinkTvStep.Entering;
        Error = null;
        LookUpCommand.NotifyCanExecuteChanged();
        // A whole code is looked up at once, as the TV shows it.
        if (CanLookUp) _ = LookUpCommand.ExecuteAsync(null);
    }

    /// <summary>Which device a whole code belongs to; each ask the server cannot answer counts against the adult. An answer for a code edited since is dropped.</summary>
    [RelayCommand(CanExecute = nameof(CanLookUp))]
    public async Task LookUpAsync()
    {
        var asked = Code;
        IsBusy = true;
        try
        {
            var preview = await signedIn.Api.Link[asked].GetAsync();
            if (Code != asked || preview is null) return;
            var now = signedIn.Time.GetUtcNow();
            DeviceName = preview.DeviceName ?? "A device";
            Asked = $"{PlatformName(preview.Platform)} · Asked to sign in {Ago(now - (preview.CreatedAt ?? now))}";
            Expires = preview.ExpiresAt is { } at ? ExpiresText(at - now) : null;
            Warning = preview.FromHomeNetwork == false
                ? "This device asked from outside your home network. Link it only if it is a TV you are setting up yourself right now."
                : null;
            Step = LinkTvStep.Found;
        }
        catch (Exception e)
        {
            if (Code == asked) Fail(e);
        }
        finally
        {
            IsBusy = false;
            LinkCommand.NotifyCanExecuteChanged();
            DenyCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Link this TV.</summary>
    [RelayCommand(CanExecute = nameof(CanDecide))]
    public Task LinkAsync() => DecideAsync(link: true);

    /// <summary>Cancel, which turns the TV away.</summary>
    [RelayCommand(CanExecute = nameof(CanDecide))]
    public Task DenyAsync() => DecideAsync(link: false);

    private async Task DecideAsync(bool link)
    {
        IsBusy = true;
        try
        {
            if (link)
            {
                await signedIn.Api.Link[Code].Approve.PostAsync();
                (DoneTitle, DoneDetail) = ("TV linked", $"{DeviceName} will sign in to {Household}.");
            }
            else
            {
                await signedIn.Api.Link[Code].Deny.PostAsync();
                (DoneTitle, DoneDetail) = ("Not linked", $"{DeviceName} was not signed in.");
            }
            Error = null;
            Step = LinkTvStep.Done;
        }
        catch (Exception e)
        {
            Fail(e);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Fail(Exception e)
    {
        switch (e)
        {
            case ApiFailure { Status: 403 }:
                Step = LinkTvStep.NeedsAdult;
                break;
            case ApiFailure { Status: 404 }:
                Error = "That code is unknown, has expired or was already used. Check the code on the TV or ask it for a new one.";
                break;
            case ApiFailure { Status: 429 }:
                Error = "Too many tries. Wait a few minutes and try again.";
                break;
            default:
                Error = ScreenViewModel.Describe(e);
                break;
        }
    }

    /// <summary>The platform as the server's own pages name it.</summary>
    internal static string PlatformName(Platform? platform) => platform switch
    {
        Platform.Web => "Web",
        Platform.Ios => "iOS",
        Platform.Macos => "macOS",
        Platform.Tvos => "Apple TV",
        Platform.Android => "Android",
        Platform.Roku => "Roku",
        _ => "Device",
    };

    internal static string Ago(TimeSpan since)
    {
        var minutes = (int)since.TotalMinutes;
        return minutes < 1 ? "a moment ago"
            : minutes < 60 ? $"{Count(minutes, "minute")} ago"
            : $"{Count(minutes / 60, "hour")} ago";
    }

    internal static string ExpiresText(TimeSpan left)
    {
        var minutes = (int)Math.Ceiling(left.TotalMinutes);
        return minutes <= 0 ? "The code has expired." : $"The code expires in {Count(minutes, "minute")}.";
    }

    private static string Count(int n, string unit) => $"{n} {unit}{(n == 1 ? "" : "s")}";
}
