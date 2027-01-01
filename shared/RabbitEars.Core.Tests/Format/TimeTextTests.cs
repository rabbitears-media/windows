using Microsoft.Kiota.Abstractions;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Tests.Format;

public class TimeTextTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData(0, "")]
    [InlineData(-5, "")]
    [InlineData(1, "1m")]
    [InlineData(45, "45m")]
    [InlineData(59, "59m")]
    [InlineData(60, "1h")]
    [InlineData(114, "1h 54m")]
    [InlineData(120, "2h")]
    [InlineData(605, "10h 5m")]
    public void FormatsARuntime(int? minutes, string text) => Assert.Equal(text, TimeText.Runtime(minutes));

    [Theory]
    [InlineData(null, "")]
    [InlineData(0L, "")]
    [InlineData(499L, "")]
    [InlineData(500L, "1s")]
    [InlineData(45_000L, "45s")]
    [InlineData(60_000L, "1m")]
    [InlineData(1_692_000L, "28m 12s")]
    [InlineData(3_600_000L, "1h")]
    [InlineData(3_723_000L, "1h 2m 3s")]
    [InlineData(7_200_999L, "2h 1s")]
    public void FormatsADuration(long? ms, string text) => Assert.Equal(text, TimeText.Duration(ms));

    [Theory]
    [InlineData(0.0, "0:00")]
    [InlineData(5.9, "0:05")]
    [InlineData(245.0, "4:05")]
    [InlineData(3599.99, "59:59")]
    [InlineData(3600.0, "1:00:00")]
    [InlineData(3723.0, "1:02:03")]
    [InlineData(36000.0, "10:00:00")]
    [InlineData(-3.0, "0:00")]
    [InlineData(double.NaN, "0:00")]
    [InlineData(double.PositiveInfinity, "0:00")]
    public void FormatsAPlayerClock(double seconds, string text) => Assert.Equal(text, TimeText.Clock(seconds));

    [Theory]
    [InlineData(-1000L, "1m left")]
    [InlineData(0L, "1m left")]
    [InlineData(29_999L, "1m left")]
    [InlineData(90_000L, "2m left")]
    [InlineData(29 * 60_000L, "29m left")]
    [InlineData(65 * 60_000L, "1h 5m left")]
    [InlineData(120 * 60_000L, "2h left")]
    public void SaysWhatIsLeft(long ms, string text) => Assert.Equal(text, TimeText.Left(ms));

    [Fact]
    public void FormatsAnAirDateWhateverTheZone()
    {
        Assert.Equal("Oct 1, 1999", TimeText.AirDate(new Date(1999, 10, 1)));
        Assert.Equal("Dec 31, 2026", TimeText.AirDate(new Date(2026, 12, 31)));
        Assert.Equal("Jan 9, 2000", TimeText.AirDate(new Date(2000, 1, 9)));
        Assert.Equal("", TimeText.AirDate(null));
    }

    private static readonly DateOnly Today = new(2026, 12, 31);

    [Theory]
    [InlineData("2027-01-05", "today")]
    [InlineData("2026-12-31", "today")]
    [InlineData("2026-12-30", "yesterday")]
    [InlineData("2026-12-29", "2 days ago")]
    [InlineData("2026-12-25", "6 days ago")]
    [InlineData("2026-12-24", "last week")]
    [InlineData("2026-12-18", "last week")]
    [InlineData("2026-12-17", "2 weeks ago")]
    [InlineData("2026-12-04", "3 weeks ago")]
    [InlineData("2026-12-02", "4 weeks ago")]
    [InlineData("2026-12-01", "last month")]
    [InlineData("2026-11-02", "last month")]
    [InlineData("2026-10-31", "2 months ago")]
    [InlineData("2026-02-01", "11 months ago")]
    [InlineData("2025-12-31", "last year")]
    [InlineData("2025-01-01", "last year")]
    [InlineData("2024-12-30", "2 years ago")]
    public void SaysHowLongSinceADay(string day, string text)
    {
        var d = DateOnly.Parse(day);
        Assert.Equal(text, TimeText.Since(new Date(d.Year, d.Month, d.Day), Today));
    }

    [Fact]
    public void SaysNothingForNoDay() => Assert.Equal("", TimeText.Since(null, Today));

    [Theory]
    [InlineData("2026-12-31T06:12:00", "Today, 6:12 AM")]
    [InlineData("2026-12-31T18:05:00", "Today, 6:05 PM")]
    [InlineData("2026-12-30T23:59:00", "Dec 30, 2026, 11:59 PM")]
    [InlineData("2025-01-05T00:07:00", "Jan 5, 2025, 12:07 AM")]
    public void SaysWhenSomethingWasAddedByTheViewersClock(string local, string text) =>
        Assert.Equal(text, TimeText.Added(new DateTimeOffset(DateTime.Parse(local, System.Globalization.CultureInfo.InvariantCulture), TimeSpan.FromHours(-5)), Today));
}
