using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Settings;

/// <summary>A service the server uses: its notice verbatim, and where it lives, as a link on the desktop and its host on a TV.</summary>
public sealed record CreditRow(string Name, string Notice, Uri? Url, string Host)
{
    // The container's screen-reader name comes from ToString.
    public override string ToString() => Words.List([Name, Host]);
}

/// <summary>A NuGet package the app ships: its license by SPDX identifier (or name), the license text verbatim, and its project page.</summary>
public sealed record OpenSourcePackage(string Name, string Version, string License, Uri? Url, string Text)
{
    /// <summary>The line under the package's name on its license page.</summary>
    public string Detail => $"Version {Version} \u00B7 {License}";

    // What a list row's accessibility name reads, in place of the record's dump with the whole license.
    public override string ToString() => $"{Name}, {License}";
}

/// <summary>
/// Settings' Credits: the services the server uses, under <see cref="SourcesCaption"/>, and the
/// open-source packages this app ships, under <see cref="PackagesCaption"/>, one of which may be open
/// to its license. The packages are the app's own, so they stay readable when the server's sources fail.
/// </summary>
public sealed partial class CreditsViewModel(SignedIn signedIn, ClientInfo client) : ScreenViewModel
{
    public const string Title = "Credits";
    public const string SourcesCaption = "Data and services";
    public const string PackagesCaption = "Open-source software";

    public ObservableCollection<CreditRow> Sources { get; } = [];

    /// <summary>Alphabetical, from the list <c>make licenses</c> writes; the resource missing or malformed reads as empty.</summary>
    public IReadOnlyList<OpenSourcePackage> Packages { get; } = Bundled(client.WireName);

    /// <summary>The package whose license is shown in place of the list, if any.</summary>
    [ObservableProperty]
    public partial OpenSourcePackage? Opened { get; private set; }

    [RelayCommand]
    private void Open(OpenSourcePackage package) => Opened = package;

    [RelayCommand]
    private void Close() => Opened = null;

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var credits = await signedIn.Api.Credits.GetAsync(cancellationToken: cancel);
        Sources.Patch([.. (credits?.Sources ?? []).Where(s => !string.IsNullOrEmpty(s.Name)).Select(Row)], s => s.Name);
    }

    private static CreditRow Row(CreditSource source)
    {
        var url = Web(source.Url);
        var host = url?.Host ?? source.Url ?? "";
        return new CreditRow(source.Name!, source.Notice ?? "", url, host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host);
    }

    private static Uri? Web(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) ? u : null;

    private static string Text(JsonElement package, string property) =>
        package.GetProperty(property).GetString() ?? throw new FormatException($"{property} is null.");

    internal static IReadOnlyList<OpenSourcePackage> Bundled(string app)
    {
        using var stream = typeof(CreditsViewModel).Assembly.GetManifestResourceStream("open-source.json");
        return stream is null ? new List<OpenSourcePackage>() : Read(stream, app);
    }

    /// <summary>The packages the given app ships; a malformed list reads as empty, which the tests catch before it ships.</summary>
    internal static IReadOnlyList<OpenSourcePackage> Read(Stream json, string app)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.EnumerateArray()
                .Where(p => p.GetProperty("apps").EnumerateArray().Any(a => a.GetString() == app))
                .Select(p => new OpenSourcePackage(
                    Text(p, "name"), Text(p, "version"), Text(p, "license"), Web(Text(p, "url")), Text(p, "text")))
                .ToList();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return new List<OpenSourcePackage>();
        }
    }
}
