using RabbitEars.Api.Models;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Tests.Browse;

/// <summary>Ids, JSON for the things the browsing screens read, and the waits and hooks every test of them needs.</summary>
internal static class B
{
    public static readonly Guid Profile = Id(9000);

    public static Guid Id(int n) => Guid.Parse($"01a2c383-0000-7000-8000-{n:D12}");

    public static Me Me(AccountKind kind = AccountKind.Adult, bool hideKids = false) => new()
    {
        ActiveProfileId = Profile,
        Profiles = [new Account { Id = Profile, Name = "Me", Kind = kind, HideKidsContent = hideKids }],
    };

    public static SignedIn SignIn(FakeServer server, IEnumerable<string>? features = null, AccountKind kind = AccountKind.Adult) =>
        server.SignIn(Me(kind), features);

    public static string P(string path) => path.Replace("{p}", Profile.ToString());

    public static string Movie(int n, string title, int? year = null, int minutes = 100, string extra = "", string audience = "adults") =>
        Item(n, "movie", title, $$"""{"title":"{{title}}","runtimeMinutes":{{minutes}}{{(year is null ? "" : $$""","releaseDate":"{{year}}-01-01" """)}}}""", extra, audience);

    public static string Show(int n, string title, string extra = "", string audience = "adults") =>
        Item(n, "show", title, $$"""{"title":"{{title}}","runtimeMinutes":45}""", extra, audience);

    public static string Season(int n, int show, int number, string extra = "") =>
        Item(n, "season", $"Season {number}", """{}""", $$"""{{Comma(extra)}}"seasonNumber":{{number}},"parentId":"{{Id(show)}}","showId":"{{Id(show)}}","showTitle":"Show" """);

    public static string Episode(int n, int season, int show, int number, string title, string extra = "") =>
        Item(n, "episode", title, $$"""{"title":"{{title}}","runtimeMinutes":30}""",
            $$"""{{Comma(extra)}}"seasonNumber":1,"episodeNumber":{{number}},"parentId":"{{Id(season)}}","showId":"{{Id(show)}}","showTitle":"Show" """);

    private static string Comma(string extra) => extra.Length == 0 ? "" : extra + ",";

    private static string Item(int n, string kind, string title, string metadata, string extra, string audience = "adults") =>
        $$"""
        {"id":"{{Id(n)}}","libraryId":"{{Id(1)}}","kind":"{{kind}}","parsedTitle":"{{title}}","metadata":{{metadata}},"shownAudience":"{{audience}}",
        "addedAt":"2026-01-01T00:00:00Z","modifiedAt":"2026-01-01T00:00:00Z","createdAt":"2026-01-01T00:00:00Z"{{(extra.Length == 0 ? "" : "," + extra)}}}
        """;

    public static string Page(IEnumerable<string> items, int? next = null) =>
        $$"""{"items":[{{string.Join(",", items)}}]{{(next is null ? "" : $$""","nextOffset":{{next}}""")}}}""";

    public static string State(int item, bool watched = false, long positionMs = 0, int? edition = null, string? lastPlayed = null) =>
        $$"""{"itemId":"{{Id(item)}}","watched":{{watched.ToString().ToLowerInvariant()}},"positionMs":{{positionMs}}{{(edition is null ? "" : $$""","editionId":"{{Id(edition.Value)}}" """)}}{{(lastPlayed is null ? "" : $$""","lastPlayedAt":"{{lastPlayed}}" """)}}}""";

    public static string Query(Sent sent, string name) => System.Web.HttpUtility.ParseQueryString(sent.Query)[name] ?? "";

    public static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 300 && !condition(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(condition(), "The wait ended before the condition held.");
    }

    /// <summary>The routes every test of a screen's own reads leave to the default: nothing known.</summary>
    public static List<Route> Navigated(SignedIn signedIn)
    {
        var routes = new List<Route>();
        signedIn.Navigator.Requested += routes.Add;
        return routes;
    }
}
