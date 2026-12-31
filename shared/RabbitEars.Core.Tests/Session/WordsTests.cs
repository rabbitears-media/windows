using System.Text.Json;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Tests.Session;

public class WordsTests
{
    public static TheoryData<string, string> Possessives
    {
        get
        {
            using var cases = JsonDocument.Parse(Contract.Resource("possessive.json"));
            return [.. cases.RootElement.GetProperty("cases").EnumerateArray().Select(c => (c.GetProperty("name").GetString()!, c.GetProperty("possessive").GetString()!))];
        }
    }

    [Theory]
    [MemberData(nameof(Possessives))]
    public void APossessiveIsWrittenAsEveryClientWritesIt(string name, string possessive) => Assert.Equal(possessive, Words.Possessive(name));

    [Theory]
    [InlineData(600, "10:00")]
    [InlineData(65.2, "1:06")]
    [InlineData(0.4, "0:01")]
    public void ACountdownShowsMinutesAndSeconds(double seconds, string shown) => Assert.Equal(shown, Words.Clock(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData("0.59.9", "0.60.0", true)]
    [InlineData("0.60.0", "0.60.0", false)]
    [InlineData("0.60", "0.60.0", true)]
    [InlineData("1.0.0-beta", "0.60.0", false)]
    [InlineData("0.100.0", "0.60.0", false)]
    public void VersionsCompareByTheirNumbers(string version, string floor, bool precedes) => Assert.Equal(precedes, VersionMismatch.Precedes(version, floor));

    [Fact]
    public void AProfileWithoutAColorWearsThePalettesForItsId()
    {
        var id = Guid.Parse("01a2cbfa-6228-7688-92f6-52fc09e1040d");
        Assert.Equal(Words.Palette[0x0d % 8], Words.Color(new Api.Models.Account { Id = id }));
        Assert.Equal("Sam’s household", Words.Household(null, "Sam"));
        Assert.Equal("your household", Words.Household(null, null));
        Assert.Equal("👩‍👧", Words.Initial("👩‍👧 Family"));
    }
}

public class ErrorReporterTests
{
    [Fact]
    public async Task EachErrorGoesOnceInBatchesOfAtMostTwentyFiveAndFiftyAnHour()
    {
        var time = new ManualTime();
        var server = new FakeServer().On("POST", "/client-errors", _ => FakeServer.Answer(204));
        var reporter = new ErrorReporter("0.1.0", time);
        for (var i = 0; i < 30; i++) reporter.Report("home", $"Error {i}");
        reporter.Report("home", "Error 0");

        reporter.Connect(server.Connect().Api);
        await Kit.Until(() => server.Requests.Count == 1);
        var batch = server.Requests[0].Json;
        Assert.Equal(25, batch.GetProperty("entries").GetArrayLength());
        Assert.Equal("0.1.0", batch.GetProperty("appVersion").GetString());

        for (var i = 30; i < 60; i++) reporter.Report("home", $"Error {i}");
        await Kit.Until(() => server.Requests.Count == 26);
        await Task.Delay(50, Kit.Cancel);
        Assert.Equal(26, server.Requests.Count);

        time.Advance(TimeSpan.FromHours(1));
        reporter.Report("home", "Error 60");
        await Kit.Until(() => server.Requests.Count == 27);
    }

    [Fact]
    public async Task AnExceptionIsReportedWithItsStack()
    {
        var server = new FakeServer().On("POST", "/client-errors", _ => FakeServer.Answer(204));
        var reporter = new ErrorReporter();
        reporter.Connect(server.Connect().Api);
        reporter.Report("player", new InvalidOperationException("Bad state."));

        await Kit.Until(() => server.Requests.Count == 1);
        var entry = server.Requests[0].Json.GetProperty("entries")[0];
        Assert.Equal("Bad state.", entry.GetProperty("message").GetString());
        Assert.Contains("InvalidOperationException", entry.GetProperty("detail").GetString());
    }
}
