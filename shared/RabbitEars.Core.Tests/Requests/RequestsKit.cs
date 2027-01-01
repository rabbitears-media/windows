using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Requests;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Tests.Browse;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Requests;

/// <summary>A signed-in adult who may request, the server's JSON for Requests, and what the screens' tests wait on.</summary>
internal static class Q
{
    public static Guid Id(int n) => B.Id(7000 + n);

    public static SignedIn SignIn(FakeServer server, bool requests = true, bool withdraw = true, TimeProvider? time = null)
    {
        var signedIn = server.SignIn(new Me
        {
            ActiveProfileId = Admin,
            Profiles = [new Account { Id = Admin, Name = "Me", Kind = AccountKind.Adult }],
            Requests = requests,
        }, withdraw ? [ServerFeatures.RequestWithdraw] : [], time);
        return signedIn;
    }

    public static string Title(int tmdb, string kind = "movie", string extra = "") =>
        $$"""{"kind":"{{kind}}","tmdbId":{{tmdb}},"title":"Title {{tmdb}}","releaseDate":"2026-11-21"{{(extra.Length == 0 ? "" : "," + extra)}}}""";

    public static string Asked(string status, int n = 1) => $"\"request\":{{\"id\":\"{Id(n)}\",\"status\":\"{status}\",\"mine\":true}}";

    public static string Text(string name, string value) => $"\"{name}\":\"{value}\"";

    public static string Held(int item) => Text("itemId", B.Id(item).ToString());

    public static string Rows(params (string Id, string[] Titles)[] rows) =>
        $$"""{"rows":[{{string.Join(",", rows.Select(r => $$"""{"id":"{{r.Id}}","titles":[{{string.Join(",", r.Titles)}}]}"""))}}]}""";

    public static string Found(params string[] titles) => $$"""{"titles":[{{string.Join(",", titles)}}],"page":1,"pages":1}""";

    public static string Details(int tmdb, string kind = "movie", string extra = "", string seasons = "") =>
        $$"""
        {"kind":"{{kind}}","tmdbId":{{tmdb}},"title":"Title {{tmdb}}","releaseDate":"2026-11-21","overview":"A keeper returns.","runtimeMinutes":124,
        "genres":["Drama","Mystery"],"seasons":[{{seasons}}]{{(extra.Length == 0 ? "" : "," + extra)}}}
        """;

    public static string Season(int n, bool available = false, bool requested = false) =>
        $$"""{"number":{{n}},"name":"Season {{n}}","episodes":8,"airDate":"{{2020 + n}}-01-01","available":{{available.ToString().ToLowerInvariant()}},"requested":{{requested.ToString().ToLowerInvariant()}}}""";

    public static string Made(int n, string kind = "movie", string status = "pending", string seasons = "", string extra = "") =>
        $$"""
        {"id":"{{Id(n)}}","kind":"{{kind}}","tmdbId":{{n}},"title":"Title {{n}}","releaseDate":"2026-11-21","status":"{{status}}","seasons":[{{seasons}}],"mine":true,
        "createdAt":"2026-12-01T00:00:00Z","modifiedAt":"2026-12-01T00:00:00Z"{{(extra.Length == 0 ? "" : "," + extra)}}}
        """;

    public static string Page(params string[] requests) => $$"""{"items":[{{string.Join(",", requests)}}]}""";

    public static JsonElement Body(Sent sent) => sent.Json;

    /// <summary>Runs every time something reads the screen as a live request event would.</summary>
    public static void Heard(SignedIn signedIn, string change = "approved", Guid? request = null) =>
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Request, Change = change, RequestId = request ?? Id(1) });

    public static async Task<T> Shown<T>(T screen) where T : ScreenViewModel
    {
        await screen.AppearAsync();
        return screen;
    }
}
