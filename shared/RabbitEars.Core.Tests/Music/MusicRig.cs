using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Music;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Tests.Music;

/// <summary>
/// A signed-in profile over a fake server that starts every song it is asked to, its music player
/// on a fake output, and the routes its screens go to. The snapshot holds no music or YouTube rows,
/// so <see cref="SeedAsync"/> writes them.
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
        SignedIn = Server.SignIn(new Me { ActiveProfileId = Profile, Profiles = [new Account { Id = Profile, Kind = AccountKind.Adult }] }, features, time);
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

    public static Guid Id(int n) => Guid.Parse($"00000000-0000-7000-8000-{n:D12}");

    /// <summary>
    /// Writes to the replica as a sync would, naming the row of `table` it changes so the screens
    /// following that group hear it.
    /// </summary>
    public Task Write(Action<SqliteConnection> body, string table = "item", params object[] key) =>
        SignedIn.Sync.Replica.WriteAsync(db =>
        {
            body(db);
            var changes = new ReplicaChanges();
            changes.Add(table, new RowKey(key));
            return (0, changes);
        });

    /// <summary>The music and YouTube rows of <see cref="MusicKit"/>, in the replica.</summary>
    public Task SeedAsync() => Write(MusicKit.Seed, "library", Id(900));
}
