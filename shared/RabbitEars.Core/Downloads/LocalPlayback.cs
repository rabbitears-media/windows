using System.Net;
using System.Text;
using System.Web;
using Microsoft.Kiota.Abstractions.Serialization;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Downloads;

public sealed partial class DownloadStore
{
    /// <summary>A title playing from its file on the device, which the server never hears of.</summary>
    private sealed class LocalSession(Guid item, Guid profile, Guid? edition, PlaybackStream stream)
    {
        public Guid Item { get; } = item;
        public Guid Profile { get; } = profile;
        public Guid? Edition { get; } = edition;
        public PlaybackStream Stream { get; } = stream;
        public long? SavedMs { get; set; }
        public bool Finished { get; set; }
    }

    private readonly Dictionary<Guid, LocalSession> sessions = [];
    private bool filterOn;
    private bool filterAutomatic;

    private bool Offline => link?.Offline == true;

    /// <summary>
    /// The library grids' Downloaded filter, one for every grid. Going offline switches it on and
    /// the server's return off again, unless it was switched by hand in between.
    /// </summary>
    public bool DownloadedOnly
    {
        get
        {
            lock (gate) return filterOn;
        }
        set
        {
            lock (gate) (filterOn, filterAutomatic) = (value, false);
            Tell();
        }
    }

    /// <summary>What the Downloaded filter keeps while it is on for the active profile; null while it is off.</summary>
    public IReadOnlySet<Guid>? Kept() => DownloadedOnly && link?.Me.ActiveProfileId is { } profile ? Playable(profile) : null;

    /// <summary>
    /// Calls handle, on the store's context, each time what the Downloaded filter keeps moves: it is
    /// switched, or kept titles arrive or go while it is on. Until disposed.
    /// </summary>
    public IDisposable OnFilterChanged(Action handle)
    {
        var last = Kept();
        void Check()
        {
            var now = Kept();
            if (now is null ? last is null : last is not null && now.SetEquals(last)) return;
            last = now;
            handle();
        }
        Changed += Check;
        return new Unfollow(() => Changed -= Check);
    }

    private sealed class Unfollow(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    /// <summary>
    /// Whether a title's tile fades: nothing of it plays from this device, and the server has yet to
    /// answer this launch or no longer does.
    /// </summary>
    public bool Dims(Guid id) => link is { Answered: false } && !Holds(id);

    /// <summary>Whether something of the title plays from this device for the active profile.</summary>
    public bool Holds(Guid id) => link?.Me.ActiveProfileId is { } profile && Playable(profile).Contains(id);

    /// <summary>
    /// The downloaded mark of a tile or row for the active profile, as its label: "Downloaded (720p)"
    /// for a title on the device, "Downloaded" for a container or list the profile asked for itself
    /// once every title of it is; null for no mark.
    /// </summary>
    public string? Mark(Guid id)
    {
        if (link?.Me.ActiveProfileId is not { } profile) return null;
        if (OnDevice(id, profile) is { } title) return DownloadText.Downloaded(title.Quality);
        lock (gate)
            return ledger.Requests.FirstOrDefault(r => r.ProfileId == profile && r.Target.Id == id) is { Titles.Count: > 0 } request
                && request.Titles.All(t => ledger.Titles.GetValueOrDefault(t)?.State == TitleState.OnDevice)
                ? DownloadText.Downloaded(null) : null;
    }

    /// <summary>
    /// Plays a title kept on the device from its file when the profile prefers local copies or the
    /// server is not reached, and answers that play's session calls; a play the server does not
    /// answer falls back to a kept copy of any edition. Everything else goes to the server.
    /// </summary>
    internal async Task<HttpResponseMessage> AnswerAsync(HttpRequestMessage request, Func<Task<HttpResponseMessage>> send, CancellationToken cancel)
    {
        var segments = request.RequestUri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var at = Array.IndexOf(segments, "sessions");
        if (at < 1 || segments[at - 1] != "playback") return await send().ConfigureAwait(false);
        if (segments.Length > at + 1)
        {
            LocalSession? session = null;
            if (Guid.TryParse(segments[at + 1], out var id)) lock (gate) session = sessions.GetValueOrDefault(id);
            return session is null ? await send().ConfigureAwait(false) : await SessionAsync(id, session, request, segments[(at + 2)..], cancel).ConfigureAwait(false);
        }
        if (request.Method != HttpMethod.Post || request.Content is null) return await send().ConfigureAwait(false);
        var play = await KiotaJsonSerializer.DeserializeAsync(await request.Content.ReadAsStringAsync(cancel).ConfigureAwait(false),
            PlaybackRequest.CreateFromDiscriminatorValue, cancel).ConfigureAwait(false);
        if (play is null || play.Platform == PlaybackPlatform.Chromecast) return await send().ConfigureAwait(false);
        if (play.ProfileId is { } profile && (Settings(profile).PreferLocal || Offline)
            && await StartLocalAsync(play, request, anyEdition: Offline).ConfigureAwait(false) is { } local) return local;
        try
        {
            return await send().ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !cancel.IsCancellationRequested)
        {
            // Offline a kept copy plays whatever edition it is, as it plays the quality it was kept at.
            if (await StartLocalAsync(play, request, anyEdition: true).ConfigureAwait(false) is { } kept) return kept;
            throw;
        }
    }

    /// <summary>
    /// A session for a title on the device for the profile, playing its file from the start asked
    /// for, else from the profile's resume position; null when it is not on the device, or is another
    /// edition than the request names and anyEdition is off.
    /// </summary>
    private async Task<HttpResponseMessage?> StartLocalAsync(PlaybackRequest play, HttpRequestMessage request, bool anyEdition)
    {
        if (link is not { } signedIn || play is not { ProfileId: { } profile, ItemId: { } item }
            || OnDevice(item, profile) is not { File: { } file, MediaFileId: { } mediaFile } title
            || !anyEdition && play.EditionId is { } asked && asked != title.EditionId) return null;
        var watch = await signedIn.Sync.Replica.ReadAsync(db => db.Rows("SELECT position_ms, edition_id FROM watch_state WHERE account_id = ?1 AND item_id = ?2",
            r => (Position: r.GetInt64(0), Edition: r.IsDBNull(1) ? (Guid?)null : Sql.Id((byte[])r[1])), profile, item).FirstOrDefault()).ConfigureAwait(false);
        long? resume = watch.Edition is null || watch.Edition == title.EditionId ? watch.Position : null;
        var sidecars = title.Subtitles.Select(s => new Sidecar
        {
            TrackId = s.TrackId,
            Language = s.Language,
            Title = s.Title,
            Format = Sidecar_format.Webvtt,
            Forced = s.Forced,
            Url = new Uri(FileOf(s.File)).AbsoluteUri,
        }).ToList();
        var id = Guid.CreateVersion7();
        var stream = new PlaybackStream
        {
            SessionId = id,
            MediaFileId = mediaFile,
            Entry = new PlanEntry
            {
                Position = 0,
                Verdict = Verdict.Direct_play,
                VideoAction = StreamAction.Copy,
                AudioAction = StreamAction.Copy,
                SubtitleAction = sidecars.Count == 0 ? PlanEntry_subtitleAction.None : PlanEntry_subtitleAction.Sidecar,
                Bad = false,
            },
            StreamUrl = new Uri(FileOf(file)).AbsoluteUri,
            StreamKind = PlaybackStream_streamKind.File,
            PositionMs = play.PositionMs ?? resume ?? 0,
            Negotiated = new Negotiated { Verdict = Verdict.Direct_play, Width = 0, Height = 0, Bitrate = 0 },
            Rungs = [],
            Sidecars = sidecars,
        };
        lock (gate) sessions[id] = new LocalSession(item, profile, title.EditionId, stream);
        // The server, out of reach, would have moved the show's run itself.
        if (play.ShowId is { } show) await signedIn.Sync.Queue.PutShowRunAsync(profile, show, item).ConfigureAwait(false);
        return await JsonAsync(request, HttpStatusCode.Created, stream).ConfigureAwait(false);
    }

    /// <summary>What a local session's calls answer: its position is kept as watch state, and everything else carries on with the same file.</summary>
    private async Task<HttpResponseMessage> SessionAsync(Guid id, LocalSession session, HttpRequestMessage request, string[] rest, CancellationToken cancel)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        var failed = rest is ["events"] && (await KiotaJsonSerializer.DeserializeAsync(body!, PlaybackEvent.CreateFromDiscriminatorValue, cancel).ConfigureAwait(false))?.Kind == PlaybackEventKind.Client_failure;
        switch (rest)
        {
            case ["position"]:
                if ((await KiotaJsonSerializer.DeserializeAsync(body!, PositionReport.CreateFromDiscriminatorValue, cancel).ConfigureAwait(false))?.PositionMs is { } position)
                    await PlayedAsync(session, position).ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.NoContent) { RequestMessage = request };
            case ["throughput"]:
                if ((await KiotaJsonSerializer.DeserializeAsync(body!, ThroughputTelemetry.CreateFromDiscriminatorValue, cancel).ConfigureAwait(false))?.PositionMs is { } at)
                    await PlayedAsync(session, at).ConfigureAwait(false);
                break;
            case [] when request.Method == HttpMethod.Delete:
                if (long.TryParse(HttpUtility.ParseQueryString(request.RequestUri!.Query)["positionMs"], out var ended))
                    await PlayedAsync(session, ended).ConfigureAwait(false);
                lock (gate) sessions.Remove(id);
                return new HttpResponseMessage(HttpStatusCode.NoContent) { RequestMessage = request };
            case [] or ["move"]:
                throw new ApiFailure(404, "not_found", "Not on this device.");
            case ["events"] when failed:
                // The kept file is the only one: nothing else plays in its place.
                throw new ApiFailure(409, "conflict", "This download can’t play on this device.");
        }
        return await JsonAsync(request, HttpStatusCode.OK, new PlaybackUpdate { Action = PlaybackUpdate_action.Continue, Stream = session.Stream }).ConfigureAwait(false);
    }

    /// <summary>
    /// 90% played is one finished play, counted once, after which the session saves nothing more:
    /// the play marks it watched. Until then each new position is saved, watched as it was. Songs
    /// keep no watch state.
    /// </summary>
    private async Task PlayedAsync(LocalSession session, long positionMs)
    {
        if (link is not { } signedIn) return;
        bool finished;
        lock (gate)
        {
            if (session.Finished || session.SavedMs == positionMs || ledger.Titles.GetValueOrDefault(session.Item) is not { } title
                || title.Kind == DownloadTitle_kind.Song) return;
            finished = session.Finished = title.RuntimeMs is { } runtime && runtime > 0 && positionMs * 10 >= runtime * 9;
            session.SavedMs = positionMs;
        }
        var queue = signedIn.Sync.Queue;
        if (finished)
        {
            await queue.RecordPlayAsync(session.Item, session.Edition, time.GetUtcNow(), session.Profile).ConfigureAwait(false);
            await ApplyKeepPolicyAsync(session.Profile).ConfigureAwait(false);
            return;
        }
        var watched = await signedIn.Sync.Replica.ReadAsync(db => db.Long("SELECT watched FROM watch_state WHERE account_id = ?1 AND item_id = ?2",
            session.Profile, session.Item) == 1).ConfigureAwait(false);
        await queue.PutWatchStateAsync(watched, positionMs, session.Edition, session.Item, session.Profile).ConfigureAwait(false);
    }

    private static async Task<HttpResponseMessage> JsonAsync(HttpRequestMessage request, HttpStatusCode status, IParsable value) => new(status)
    {
        Content = new StringContent(await KiotaJsonSerializer.SerializeAsStringAsync(value).ConfigureAwait(false), Encoding.UTF8, "application/json"),
        RequestMessage = request,
    };
}
