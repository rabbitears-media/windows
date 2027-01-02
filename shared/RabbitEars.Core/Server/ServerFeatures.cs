namespace RabbitEars.Core.Server;

/// <summary>
/// What the server's Health.features lists. Something added to the API after the floor is sent
/// only to a server that lists its name; a new response field needs no name, its presence is the
/// signal. Each constant names the server release that introduced it.
/// </summary>
public sealed class ServerFeatures(IEnumerable<string>? names)
{
    /// <summary>0.63.0: GET /artwork/{store}/{name}?width=.</summary>
    public const string ArtworkWidth = "artwork-width";

    /// <summary>0.63.0: GET /events?exact=true.</summary>
    public const string EventsExactKinds = "events-exact-kinds";

    /// <summary>0.63.0: listWatchStates itemIds and kind, listShowProgress showIds.</summary>
    public const string WatchStateFilters = "watch-state-filters";

    /// <summary>0.64.0: DELETE /requests/{id}?withdraw=true takes back the active profile's own ask.</summary>
    public const string RequestWithdraw = "request-withdraw";

    /// <summary>0.65.0: runs of shows, playButton, showId on startPlayback, endRuns and clearPosition.</summary>
    public const string ShowRuns = "show-runs";

    /// <summary>0.65.0: Account.subtitleMode, and subtitleMode on preferences, startPlayback and selectPlaybackTracks.</summary>
    public const string SubtitleMode = "subtitle-mode";

    public static readonly ServerFeatures None = new(null);

    private readonly HashSet<string> names = names is null ? [] : [.. names];

    public bool Has(string name) => names.Contains(name);
}
