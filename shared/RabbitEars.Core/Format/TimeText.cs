using System.Globalization;
using Microsoft.Kiota.Abstractions;

namespace RabbitEars.Core.Format;

public static class TimeText
{
    private static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    private static string Number(long n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>A runtime in minutes: "45m", "2h", "1h 54m"; "" for none (null or not above zero).</summary>
    public static string Runtime(int? minutes)
    {
        if (minutes is not > 0) return "";
        var (hours, rest) = (minutes.Value / 60, minutes.Value % 60);
        return hours == 0 ? $"{rest}m" : rest == 0 ? $"{hours}h" : $"{hours}h {rest}m";
    }

    /// <summary>A length in milliseconds to the nearest second, each unit of zero left out: "1h 2m 3s", "28m 12s", "45s"; "" for none (null or under half a second).</summary>
    public static string Duration(long? ms)
    {
        var total = ((ms ?? 0) + 500) / 1000;
        if (total <= 0) return "";
        return string.Join(" ", new[] { (total / 3600, "h"), (total / 60 % 60, "m"), (total % 60, "s") }
            .Where(u => u.Item1 > 0).Select(u => $"{Number(u.Item1)}{u.Item2}"));
    }

    /// <summary>A player's position: "4:05", "1:02:03", whole seconds down; "0:00" for a negative or unreadable one.</summary>
    public static string Clock(double seconds)
    {
        var total = double.IsFinite(seconds) ? (long)Math.Max(0, Math.Floor(seconds)) : 0;
        var (hours, minutes, secs) = (total / 3600, total / 60 % 60, total % 60);
        return hours > 0 ? $"{Number(hours)}:{minutes:00}:{secs:00}" : $"{Number(minutes)}:{secs:00}";
    }

    /// <summary>What is left to watch: "12m left", "1h 5m left", at least "1m left".</summary>
    public static string Left(long remainingMs) => Runtime((int)Math.Clamp((remainingMs + 30_000) / 60_000, 1, int.MaxValue)) + " left";

    /// <summary>"Oct 1, 1999" for a calendar day; "" when missing.</summary>
    public static string AirDate(Date? day) =>
        day is { } d ? $"{Months[d.Month - 1]} {d.Day}, {Number(d.Year)}" : "";

    /// <summary>
    /// "today", "yesterday", "5 days ago", "last week", "3 weeks ago", "last month", "4 months ago",
    /// "last year", "2 years ago" for a publish day by the viewer's calendar day <paramref name="today"/>;
    /// a future day reads today, and "" for none.
    /// </summary>
    public static string Since(Date? day, DateOnly today)
    {
        if (day is not { } d) return "";
        var days = today.DayNumber - DateOnly.FromDateTime(d.DateTime).DayNumber;
        return days switch
        {
            <= 0 => "today",
            1 => "yesterday",
            < 7 => $"{days} days ago",
            < 30 => Ago(days / 7, "week"),
            < 365 => Ago(days / 30, "month"),
            _ => Ago(days / 365, "year"),
        };
    }

    /// <summary>"Today, 6:12 AM" or "Jan 5, 2026, 6:12 AM" for an instant in the viewer's zone, by their calendar day <paramref name="today"/>.</summary>
    public static string Added(DateTimeOffset local, DateOnly today)
    {
        var time = local.ToString("h:mm tt", CultureInfo.InvariantCulture);
        var day = DateOnly.FromDateTime(local.DateTime);
        return day == today ? $"Today, {time}" : $"{Months[day.Month - 1]} {day.Day}, {Number(day.Year)}, {time}";
    }

    private static string Ago(int count, string unit) => count == 1 ? $"last {unit}" : $"{count} {unit}s ago";
}
