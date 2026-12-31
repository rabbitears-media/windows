using System.Globalization;
using RabbitEars.Api.Models;
using RabbitEars.Core.Music;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Tests.Music;

/// <summary>
/// A signed-in profile over a fake server that starts every song it is asked to, its music player
/// on a fake output, and the routes its screens go to. Models are hand-written to the spec, as no
/// recorded music fixtures exist.
/// </summary>
internal sealed class MusicRig
{
    public static readonly Guid Profile = Guid.Parse("01a2cbfa-61b6-774f-9e0a-6dc75db45d6d");

    public MusicRig(params string[] features)
        : this(TimeProvider.System, features)
    {
    }

    public MusicRig(TimeProvider time, params string[] features)
    {
        Server.On("POST", "/playback/sessions", s =>
            FakeServer.Answer(201, MusicPlayerTests.Stream(MusicPlayerTests.Session(s.Json.GetProperty("itemId").GetGuid()), s.Json.GetProperty("positionMs").GetInt64())));
        Server.On("DELETE", "/playback/sessions/{id}", _ => FakeServer.Answer(204));
        Server.On("PUT", "/playback/sessions/{id}/position", _ => FakeServer.Answer(204));
        Server.Json("GET", "/genres", Page());
        Server.Json("GET", $"/profiles/{Profile}/music/recently-played", Page());
        SignedIn = Server.SignIn(new Me { ActiveProfileId = Profile }, features, time);
        Player = new MusicPlayer(SignedIn, Audio, _ => Task.FromResult(new CapabilitySnapshot()));
        SignedIn.Navigator.Requested += Routes.Add;
    }

    public FakeServer Server { get; } = new();

    public FakeAudio Audio { get; } = new();

    public SignedIn SignedIn { get; }

    public MusicPlayer Player { get; }

    public List<Route> Routes { get; } = [];

    /// <summary>The item ids of the songs started, in order.</summary>
    public IEnumerable<Guid> Started => Server.Sent("POST", "/playback/sessions").Select(s => s.Json.GetProperty("itemId").GetGuid());

    public static Guid Id(int n) => Guid.Parse($"00000000-0000-0000-0000-{n:D12}");

    public static string Page(params string[] items) => Page(items, null, items.Length);

    public static string Page(string[] items, int? next, int? total) =>
        $$"""{"items":[{{string.Join(",", items)}}],"nextOffset":{{Json(next)}},"total":{{Json(total)}},"newField":true}""";

    public static string Album(int n, string title, int? year = 2007, int artist = 500, string artistName = "Radiohead") =>
        $$"""{"id":"{{Id(n)}}","libraryId":"{{Id(900)}}","artistId":"{{Id(artist)}}","artistName":"{{artistName}}","title":"{{title}}","year":{{Json(year)}},"songCount":10,"durationMs":2537000,"lossless":true,"genres":[],"posterUrl":"/api/v2/artwork/poster/{{n}}","addedAt":"2026-01-01T00:00:00Z"}""";

    public static string Artist(int n, string name, int albums = 2, int songs = 21) =>
        $$"""{"id":"{{Id(n)}}","libraryId":"{{Id(900)}}","name":"{{name}}","sortName":"{{name}}","albumCount":{{albums}},"songCount":{{songs}},"genres":[{"id":"{{Id(800)}}","name":"Rock"},{"id":"{{Id(801)}}","name":"Electronic"}],"posterUrl":"/api/v2/artwork/poster/{{n}}"}""";

    public static string Song(int n, string title, int album = 1, int? disc = null, int? track = null, long durationMs = 245_000) =>
        $$"""{"id":"{{Id(n)}}","libraryId":"{{Id(900)}}","albumId":"{{Id(album)}}","albumTitle":"In Rainbows","albumArtistId":"{{Id(500)}}","artistId":"{{Id(500)}}","artistName":"Radiohead","title":"{{title}}","discNumber":{{Json(disc)}},"trackNumber":{{Json(track)}},"durationMs":{{durationMs}},"lossless":true,"posterUrl":"/api/v2/artwork/poster/{{album}}"}""";

    public static string Genre(int n, string name) => $$"""{"id":"{{Id(n)}}","name":"{{name}}"}""";

    public static string Query(Sent sent) => Uri.UnescapeDataString(sent.Query);

    private static string Json(int? n) => n?.ToString(CultureInfo.InvariantCulture) ?? "null";
}
