using System.Text.RegularExpressions;
using static RabbitEars.Core.Tests.Stations.Fixtures;

namespace RabbitEars.Core.Tests.Playlists;

public static partial class PlaylistFixtures
{
    public static readonly string Base = $"/profiles/{Profile}/playlists";

    public static Guid P(int n) => Guid.Parse(Id(n));

    public static string Playlist(int n, string name, string kind = "movies", int count = 3, string access = "owner", bool smart = false, string extra = "") =>
        $$"""{"id":"{{Id(n)}}","name":"{{name}}","kind":"{{kind}}","itemCount":{{count}},"durationMs":22200000,"access":"{{access}}","smart":{{(smart ? "true" : "false")}},"shared":false,"profileId":"{{Id(1)}}"{{extra}}}""";

    /// <summary>A movie entry; its id is 1000 + n.</summary>
    public static string Entry(int n, string title, string kind = "movie", int itemCount = 1, string extra = "") =>
        $$"""{"id":"{{Id(1000 + n)}}","kind":"{{kind}}","itemId":"{{Id(n)}}","itemCount":{{itemCount}},"durationMs":6000000,"watchStep":0,"item":{{Item(n, title, kind)}}{{extra}}}""";

    /// <summary>A row of the play order standing for entry 1000 + entry.</summary>
    public static string Row(int entry, int item, string title) =>
        $$"""{"entryId":"{{Id(1000 + entry)}}","itemId":"{{Id(item)}}","editionId":"{{Id(900 + item)}}","kind":"movie","item":{{Item(item, title)}}}""";

    public static string Song(int n, string title) =>
        $$"""{"id":"{{Id(n)}}","title":"{{title}}","artistName":"Ann","albumTitle":"Hits","durationMs":180000}""";

    public static string MusicRow(int entry, int song, string title) =>
        $$"""{"entryId":"{{Id(1000 + entry)}}","itemId":"{{Id(song)}}","kind":"song","song":{{Song(song, title)}}}""";

    public static string Progress(int playlist, string status, int index, int count, int entry, int item) =>
        $$"""{"playlistId":"{{Id(playlist)}}","status":"{{status}}","index":{{index}},"count":{{count}},"entryId":"{{Id(1000 + entry)}}","itemId":"{{Id(item)}}"}""";

    /// <summary>Answers a paged listing from <paramref name="items"/>, honoring limit and offset.</summary>
    public static FakeServer Paged(this FakeServer server, string path, IReadOnlyList<string> items) =>
        server.On("GET", path, sent =>
        {
            var offset = Number(sent.Query, "offset");
            var limit = Number(sent.Query, "limit", 200);
            var slice = items.Skip(offset).Take(limit).ToArray();
            var next = offset + slice.Length < items.Count ? $",\"nextOffset\":{offset + slice.Length}" : "";
            return FakeServer.Answer(200, $$"""{"items":[{{string.Join(',', slice)}}],"total":{{items.Count}}{{next}}}""");
        });

    private static int Number(string query, string key, int fallback = 0) =>
        Regex.Match(query, $@"[?&]{key}=(\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value) : fallback;
}
