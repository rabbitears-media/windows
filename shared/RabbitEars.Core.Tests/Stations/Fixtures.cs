using RabbitEars.Api.Models;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Tests.Stations;

/// <summary>A clock that stands still, in UTC.</summary>
public sealed class StillClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

public static class Fixtures
{
    public static readonly Guid Profile = Guid.Parse("01a2c383-69be-79d3-b280-94f35c29f1c0");

    public static Me Adult() => new() { ActiveProfileId = Profile, Profiles = [new Account { Id = Profile, Kind = AccountKind.Adult }] };

    public static Me Kid() => new() { ActiveProfileId = Profile, Profiles = [new Account { Id = Profile, Kind = AccountKind.Kid }] };

    /// <summary>Records the routes a view model goes to and how often it goes back.</summary>
    public sealed class Trail
    {
        public List<Route> Routes { get; } = [];

        public int Backs { get; private set; }

        public Trail(SignedIn signedIn)
        {
            signedIn.Navigator.Requested += Routes.Add;
            signedIn.Navigator.BackRequested += () => Backs++;
        }
    }

    public static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }

    public static string Id(int n) => $"01a2c383-69c0-7334-b203-{n:D12}";

    public static string Item(int n, string title, string kind = "movie") =>
        $$"""{"id":"{{Id(n)}}","kind":"{{kind}}","parsedTitle":"{{title}}","metadata":{"title":"{{title}}","runtimeMinutes":100},"posterUrl":"/api/v2/artwork/poster/{{n}}","backdropUrl":"/api/v2/artwork/backdrop/{{n}}"}""";

    public static string Program(int n, string title, string startsAt, string endsAt, long durationMs = 3_600_000) =>
        $$"""{"itemId":"{{Id(n)}}","editionId":"{{Id(900 + n)}}","kind":"movie","startsAt":"{{startsAt}}","endsAt":"{{endsAt}}","durationMs":{{durationMs}},"item":{{Item(n, title)}}}""";

    public static string Station(int n, string name, string kind = "movies", string onAir = """{"status":"off_schedule","upNext":[]}""", string extra = "", bool mine = true) =>
        $$"""{"id":"{{Id(n)}}","name":"{{name}}","kind":"{{kind}}","smart":false,"mine":{{(mine ? "true" : "false")}},"ownerId":"{{Id(1)}}","householdId":"{{Id(2)}}","playlistId":"{{Id(500 + n)}}","order":"playlist","visibility":"private","timing":"hour","days":[],"times":[],"onAir":{{onAir}},"createdAt":"2026-01-01T00:00:00Z","modifiedAt":"2026-01-01T00:00:00Z"{{extra}}}""";

    public static string Page(params string[] items) => $$"""{"items":[{{string.Join(',', items)}}],"total":{{items.Length}}}""";
}
