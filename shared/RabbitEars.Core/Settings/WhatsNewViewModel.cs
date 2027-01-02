using System.Globalization;
using System.Text.Json;

namespace RabbitEars.Core.Settings;

/// <summary>One day of the changelog: the day in long form, the same in every time zone, and what changed.</summary>
public sealed record ChangelogDay(string Date, IReadOnlyList<string> Changes, bool Newest)
{
    /// <summary>The changes as one bulleted block, for a page that shows them in one text.</summary>
    public string Lines => string.Join("\n", Changes.Select(c => $"\u2022 {c}"));

    // The container's screen-reader name comes from ToString.
    public override string ToString() => Date;
}

/// <summary>
/// Settings' What's new: the app's own changelog, which the build embeds from the repository's
/// root, newest first, the newest day shown in full color and older ones dimmer.
/// </summary>
public sealed class WhatsNewViewModel(ClientInfo client) : ScreenViewModel
{
    public const string Title = "What’s new";
    public const string Empty = "Nothing here yet.";

    public IReadOnlyList<ChangelogDay> Days { get; } = Bundled(client.Name);

    public bool IsEmpty => Days.Count == 0;

    protected override Task LoadAsync(CancellationToken cancel) => Task.CompletedTask;

    internal static IReadOnlyList<ChangelogDay> Bundled(ClientName name)
    {
        var resource = name == ClientName.Xbox ? "changelog-xbox.json" : "changelog-windows.json";
        using var stream = typeof(WhatsNewViewModel).Assembly.GetManifestResourceStream(resource);
        return stream is null ? new List<ChangelogDay>() : Read(stream);
    }

    /// <summary>A malformed changelog, one out of order included, reads as empty, which the tests catch before it ships.</summary>
    internal static IReadOnlyList<ChangelogDay> Read(Stream json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var days = new List<ChangelogDay>();
            DateOnly? previous = null;
            foreach (var entry in document.RootElement.EnumerateArray())
            {
                var date = DateOnly.ParseExact(entry.GetProperty("date").GetString() ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (date > previous) return new List<ChangelogDay>();
                List<string> changes = [.. entry.GetProperty("changes").EnumerateArray().Select(c => c.GetString() ?? "")];
                if (changes.Count == 0 || changes.Any(c => c.Length == 0)) return new List<ChangelogDay>();
                days.Add(new ChangelogDay(date.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture), changes, days.Count == 0));
                previous = date;
            }
            return days;
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or KeyNotFoundException)
        {
            return new List<ChangelogDay>();
        }
    }
}
