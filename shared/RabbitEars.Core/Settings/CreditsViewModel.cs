using System.Collections.ObjectModel;
using RabbitEars.Api.Models;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Settings;

/// <summary>A service the server uses: its notice verbatim, and where it lives, as a link on the desktop and its host on a TV.</summary>
public sealed record CreditRow(string Name, string Notice, Uri? Url, string Host);

/// <summary>
/// Settings' Credits: the services the server uses, under <see cref="SourcesCaption"/>. Apple lists
/// the open-source packages the app bundles too; this build bundles no such list.
/// </summary>
public sealed class CreditsViewModel(SignedIn signedIn) : ScreenViewModel
{
    public const string Title = "Credits";
    public const string SourcesCaption = "Data and services";

    public ObservableCollection<CreditRow> Sources { get; } = [];

    protected override async Task LoadAsync(CancellationToken cancel)
    {
        var credits = await signedIn.Api.Credits.GetAsync(cancellationToken: cancel);
        Sources.Patch([.. (credits?.Sources ?? []).Where(s => !string.IsNullOrEmpty(s.Name)).Select(Row)], s => s.Name);
    }

    private static CreditRow Row(CreditSource source)
    {
        var url = Uri.TryCreate(source.Url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) ? u : null;
        var host = url?.Host ?? source.Url ?? "";
        return new CreditRow(source.Name!, source.Notice ?? "", url, host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host);
    }
}
