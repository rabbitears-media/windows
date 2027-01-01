using System.Globalization;
using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Requests;

/// <summary>What Requests says, as the web client says it: its labels, status words and colors, and the lines under a title.</summary>
public static class RequestsText
{
    public const string Title = "Requests";
    public const string BrowseTab = "Browse";
    public const string MineTab = "My requests";
    public const string SearchLabel = "Search Requests";
    public const string SearchPlaceholder = "Search movies and TV to request";
    public const string SearchUnavailable = "Search is unavailable right now. Try again in a moment.";
    public const string Movies = "Movies";
    public const string Tv = "TV";
    public const string NoneYet = "You have not requested anything yet.";
    public const string AlreadyAvailable = "This title is already in the library.";
    public const string Declined = "This title’s request was declined.";
    public const string RequestText = "Request";
    public const string WithdrawText = "Withdraw";
    public const string ReasonLabel = "Reason";
    public const string SeasonsTitle = "Seasons";
    public const string SelectLabel = "Select";
    public const string SelectAll = "All";
    public const string SelectNone = "None";
    public const string ThisMovie = "This movie";
    public const string NothingSelected = "Nothing selected";
    public const string NothingNew = "Nothing new to request";

    /// <summary>The five feeds, in the order the server lists them.</summary>
    private static readonly Dictionary<string, string> RowLabels = new()
    {
        ["trending"] = "Trending",
        ["popular_movies"] = "Popular movies",
        ["popular_shows"] = "Popular shows",
        ["upcoming_movies"] = "Upcoming movies",
        ["upcoming_shows"] = "Upcoming shows",
    };

    /// <summary>A feed's heading; a feed this build does not know goes by its id.</summary>
    public static string RowLabel(string id) => RowLabels.GetValueOrDefault(id, id);

    public static string NothingMatches(string query) => $"Nothing matches “{query}”.";

    /// <summary>A status's word; null for one this build does not know.</summary>
    public static string? StatusLabel(MediaRequestStatus? status) => status switch
    {
        MediaRequestStatus.Pending => "Requested",
        MediaRequestStatus.Approved => "Approved",
        MediaRequestStatus.Processing => "Processing",
        MediaRequestStatus.Failed => "Failed",
        MediaRequestStatus.Declined => "Declined",
        MediaRequestStatus.Available => "Available",
        _ => null,
    };

    /// <summary>A status's `#RRGGBB`, the web client's; a neutral grey for one this build does not know.</summary>
    public static string StatusColor(MediaRequestStatus? status) => status switch
    {
        MediaRequestStatus.Pending => "#F2B33D",
        MediaRequestStatus.Approved => "#F2F2F7",
        MediaRequestStatus.Processing => "#64A8FF",
        MediaRequestStatus.Failed => "#FF6B6B",
        MediaRequestStatus.Declined => "#98989D",
        MediaRequestStatus.Available => "#5BD47A",
        _ => "#98989D",
    };

    /// <summary>The status a page shows of a title: in the library, else its request's; null for neither.</summary>
    public static MediaRequestStatus? StateOf(Guid? itemId, MediaRequestStatus? requested) =>
        itemId is not null ? MediaRequestStatus.Available : requested;

    public static string KindLabel(TitleKind? kind) => kind == TitleKind.Movie ? "Movie" : "TV";

    /// <summary>"Movie · 2026", "TV".</summary>
    public static string Caption(TitleKind? kind, string? releaseDate) => Words.Join(KindLabel(kind), Year(releaseDate));

    /// <summary>The four digits a `YYYY-MM-DD` date starts with; "" for none.</summary>
    public static string Year(string? date) => date is { Length: >= 4 } && date[..4].All(char.IsAsciiDigit) ? date[..4] : "";

    /// <summary>"Nov 21, 2026" for a `YYYY-MM-DD` date, whatever the time zone; "" for none or a date that does not exist.</summary>
    public static string Day(string? date) =>
        date is { Length: >= 10 } && DateOnly.TryParseExact(date[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? TimeText.AirDate(new(day.Year, day.Month, day.Day))
            : "";

    /// <summary>"Title (2026)", or the title alone without a year.</summary>
    public static string Headline(string? title, string? releaseDate) =>
        Year(releaseDate) is { Length: > 0 } year ? $"{title} ({year})" : title ?? "";

    /// <summary>"1 of 3 seasons available".</summary>
    public static string SeasonsAvailable(int available, int total) => $"{available.ToString(CultureInfo.InvariantCulture)} of {Words.Count(total, "season")} available";

    public static string Selected(int count, string noun) => $"{Words.Count(count, noun)} selected";
}
