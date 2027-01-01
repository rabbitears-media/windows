using System.Text.Json;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Sync;

public class SyncSessionTests
{
    [Fact]
    public async Task AServerBehindTheReplayVersionIsToldOnlyOnceItHasRefusedTheQueueTwice()
    {
        var behind = """{"apiMax":"0.59.0","apiMin":"0.21.0","schemaMax":1,"schemaMin":1}""";
        var server = Recorded()
            .Json("GET", "/sync/changes", $$"""{"mode":"diff","ranges":{{behind}},"version":900,"tables":[],"tombstones":[]}""")
            .On("POST", "/sync/actions", sent => FakeServer.Answer(200, JsonSerializer.Serialize(new
            {
                results = sent.Json.GetProperty("actions").EnumerateArray()
                    .Select(a => new { id = a.GetProperty("id").GetGuid(), result = "rejected", code = "unsupported_version" }),
            })));
        var session = await SyncSession.OpenAsync(Seeded(), server.Connect(), new ErrorReporter(), () => Task.CompletedTask);
        List<string> said = [];
        session.Said += said.Add;
        await session.Started;
        await session.Queue.PutWatchStateAsync(true, Started, Admin);
        await session.Engine.CatchUpAsync();
        Assert.True(session.Engine.ServerBehind);
        Assert.Empty(said);

        await Assert.ThrowsAsync<HttpRequestException>(session.Engine.CatchUpAsync);

        Assert.Equal(["Update the Rabbit Ears server to keep this device in sync."], said);
        await session.EndAsync(wipe: true, flush: false);
    }
}
