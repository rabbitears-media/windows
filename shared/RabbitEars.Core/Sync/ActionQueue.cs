using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Serialization;
using RabbitEars.Api;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;

namespace RabbitEars.Core.Sync;

/// <summary>How a flush ended.</summary>
public enum FlushResult
{
    /// <summary>Every action sent was answered and none is queued.</summary>
    Done,

    /// <summary>Actions remain, to send again on reconnect.</summary>
    Offline,

    /// <summary>The server replays no batch from this build; the queue is kept for a newer one.</summary>
    Unsupported,

    /// <summary>The server refused the device itself, as <see cref="ActionQueue.Refusal"/> says; the queue is kept.</summary>
    Refused,
}

/// <summary>A call or touched rows replaySyncActions would refuse, which a caller made wrong.</summary>
public sealed class UnsendableActionException(string what) : Exception($"The action can't be queued: {what}.");

/// <summary>
/// Writes this device makes while it may be offline: each changes the replica at once and is queued
/// as the request that makes it on the server, sent later through replaySyncActions. A rejected
/// action is not undone here; the server marks the rows it touched, and catch-up brings them back.
/// </summary>
/// <param name="notice">Hears each rejection, by operationId and code.</param>
/// <param name="afterFlush">Runs after a flush that removed actions, to start a catch-up.</param>
/// <param name="debounce">The wait between an action and the flush it schedules.</param>
public sealed class ActionQueue(
    Replica replica, ServerConnection connection, Action<string, string?>? notice = null, Action? afterFlush = null,
    Func<Task>? debounce = null, TimeProvider? time = null, Func<ServerFeatures>? features = null)
{
    /// <summary>
    /// The apiVersion every batch carries: the oldest server release whose replaySyncActions takes
    /// each request this build queues as it records it, which may be older than
    /// <see cref="ClientInfo.ApiVersion"/>. Set by hand, with <see cref="ReplayFingerprint"/>, to the
    /// values ReplayVersionTests names when they no longer match the spec.
    /// </summary>
    public const string ReplayVersion = "0.60.0";

    /// <summary>What ReplayVersionTests computes from openapi.yaml for the requests of <see cref="Operations"/>; the spec of <see cref="ReplayVersion"/> gives the same.</summary>
    internal const string ReplayFingerprint = "52143ca6ae4f11eee1d0f77047b7170dc0c45a383942ddca64f0bd3d9db66b28";

    /// <summary>
    /// A part of a queued request that only a server whose Health.features lists Feature takes: an
    /// action records it only then (<see cref="Lists"/>), so a batch claiming <see cref="ReplayVersion"/>
    /// holds none for an older server. The fingerprint leaves these parts out, and only these: a
    /// Parameter, a BodyProperty of the request's JSON, or with neither the whole Operation.
    /// </summary>
    internal sealed record GatedPart(string Feature, string Operation, string? Parameter = null, string? BodyProperty = null);

    internal static readonly IReadOnlyList<GatedPart> GatedParts =
    [
        new(ServerFeatures.ShowRuns, "dismissWatchState", Parameter: "endRuns"),
        new(ServerFeatures.ShowRuns, "deletePlaylistProgress", Parameter: "clearPosition"),
        new(ServerFeatures.ShowRuns, "deleteCollectionProgress", Parameter: "clearPosition"),
        new(ServerFeatures.ShowRuns, "putShowRun"),
        new(ServerFeatures.ShowRuns, "deleteShowRun"),
        new(ServerFeatures.SubtitleMode, "setProfilePreferences", BodyProperty: "subtitleMode"),
    ];

    /// <summary>SyncActionBatch's actions maxItems.</summary>
    internal const int BatchLimit = 100;

    /// <summary>SyncAction's touched maxItems.</summary>
    internal const int TouchedLimit = 5000;

    /// <summary>The largest request body replaySyncActions takes, an `x-upload` operation's.</summary>
    internal const int BodyLimit = 16 << 20;

    /// <summary>The largest body one action records.</summary>
    internal const int RecordedLimit = 1 << 20;

    internal const string ChangesQueued = "SELECT count(*) FROM queue.action";

    /// <summary>
    /// Every operation an action may queue, with the method and path template openapi.yaml gives
    /// it; an action of any other is refused. ReplayVersionTests holds each to the spec as
    /// `x-replayable`, and hashes their requests into <see cref="ReplayFingerprint"/>.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, (string Method, string Path)> Operations = new Dictionary<string, (string, string)>
    {
        ["putWatchState"] = ("PUT", "/profiles/{profileId}/watch-state/{itemId}"),
        ["putWatchStates"] = ("PUT", "/profiles/{profileId}/watch-state/batch"),
        ["dismissWatchState"] = ("DELETE", "/profiles/{profileId}/watch-state/{itemId}/position"),
        ["putFavorite"] = ("PUT", "/profiles/{profileId}/favorites/{itemId}"),
        ["deleteFavorite"] = ("DELETE", "/profiles/{profileId}/favorites/{itemId}"),
        ["setAudience"] = ("PUT", "/items/{itemId}/audience"),
        ["clearAudience"] = ("DELETE", "/items/{itemId}/audience"),
        ["createPlaylist"] = ("POST", "/profiles/{profileId}/playlists"),
        ["replacePlaylist"] = ("PUT", "/profiles/{profileId}/playlists/{playlistId}"),
        ["deletePlaylist"] = ("DELETE", "/profiles/{profileId}/playlists/{playlistId}"),
        ["addPlaylistEntry"] = ("POST", "/profiles/{profileId}/playlists/{playlistId}/entries"),
        ["addPlaylistEntries"] = ("POST", "/profiles/{profileId}/playlists/{playlistId}/entries/batch"),
        ["replacePlaylistEntry"] = ("PUT", "/profiles/{profileId}/playlists/{playlistId}/entries/{entryId}"),
        ["removePlaylistEntry"] = ("DELETE", "/profiles/{profileId}/playlists/{playlistId}/entries/{entryId}"),
        ["createPlaylistShare"] = ("POST", "/profiles/{profileId}/playlists/{playlistId}/shares"),
        ["replacePlaylistShare"] = ("PUT", "/profiles/{profileId}/playlists/{playlistId}/shares/{shareProfileId}"),
        ["deletePlaylistShare"] = ("DELETE", "/profiles/{profileId}/playlists/{playlistId}/shares/{shareProfileId}"),
        ["createPlaylistHouseholdShare"] = ("POST", "/profiles/{profileId}/playlists/{playlistId}/household-shares"),
        ["replacePlaylistHouseholdShare"] = ("PUT", "/profiles/{profileId}/playlists/{playlistId}/household-shares/{householdId}"),
        ["deletePlaylistHouseholdShare"] = ("DELETE", "/profiles/{profileId}/playlists/{playlistId}/household-shares/{householdId}"),
        ["putPlaylistProgress"] = ("PUT", "/profiles/{profileId}/playlists/{playlistId}/progress"),
        ["deletePlaylistProgress"] = ("DELETE", "/profiles/{profileId}/playlists/{playlistId}/progress"),
        ["recordPlay"] = ("POST", "/profiles/{profileId}/watch-state/{itemId}/plays"),
        ["setProfilePreferences"] = ("PUT", "/profiles/{profileId}/preferences"),
        ["putCollectionProgress"] = ("PUT", "/profiles/{profileId}/collections/{collectionId}/progress"),
        ["deleteCollectionProgress"] = ("DELETE", "/profiles/{profileId}/collections/{collectionId}/progress"),
        ["putShowRun"] = ("PUT", "/profiles/{profileId}/shows/{showId}/run"),
        ["deleteShowRun"] = ("DELETE", "/profiles/{profileId}/shows/{showId}/run"),
        ["createStation"] = ("POST", "/stations"),
        ["replaceStation"] = ("PUT", "/stations/{stationId}"),
        ["deleteStation"] = ("DELETE", "/stations/{stationId}"),
        ["rescheduleStation"] = ("POST", "/stations/{stationId}/reschedule"),
        ["putYouTubeChannelWatchState"] = ("PUT", "/profiles/{profileId}/youtube/channels/{channelId}/watch-state"),
        ["sendFriendRequest"] = ("POST", "/friend-requests"),
        ["deleteFriendRequest"] = ("DELETE", "/friend-requests/{requestId}"),
        ["deleteFriend"] = ("DELETE", "/friends/{profileId}"),
        ["sendProfileOffer"] = ("POST", "/household/offers"),
        ["deleteProfileOffer"] = ("DELETE", "/household/offers/{offerId}"),
    };

    /// <summary>putWatchStates' itemIds maxItems: a larger selection is queued as several actions.</summary>
    internal const int ItemsLimit = 2000;

    /// <summary>
    /// A create under a client id answered conflict met its own row: the server made it, lost the
    /// answer and was sent it again. Its rows come by sync.
    /// </summary>
    private static readonly HashSet<string> CreatesById = ["createPlaylist", "addPlaylistEntry", "addPlaylistEntries", "createStation"];

    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly Func<Task> debounce = debounce ?? (() => Task.Delay(TimeSpan.FromSeconds(1), time ?? TimeProvider.System));
    private readonly object gate = new();
    private Task? pending;
    private Task<FlushResult>? draining;

    /// <summary>Counts flushes asked, so one asked while a drain runs gets a pass that starts after it.</summary>
    private int asked;

    private bool unsupported;

    private volatile bool stopped;

    /// <summary>
    /// The last flush ended offline, its call failing in transport: an action then waits for a flush
    /// asked outright, as a catch-up's, rather than trying the server on its own. A server that
    /// answers with an error is reached, and the debounce goes on.
    /// </summary>
    private bool offline;

    /// <summary>A call of the flush running failed in transport.</summary>
    private bool unreached;

    /// <summary>Whether the server's last known Health.features lists feature, which an action asks as it is recorded; unknown is not listed.</summary>
    public bool Lists(string feature) => (features?.Invoke() ?? ServerFeatures.None).Has(feature);

    /// <summary>The client whose To…RequestInformation builds an action's request.</summary>
    public RabbitEarsApiClient Api => connection.Api;

    /// <summary>The replica each action writes.</summary>
    public Replica Replica => replica;

    /// <summary>The server's refusal of the device, when the last flush ended <see cref="FlushResult.Refused"/>.</summary>
    public ApiFailure? Refusal { get; private set; }

    /// <summary>
    /// Queues request, which the caller builds with the generated client's To…RequestInformation
    /// and the action's instant, as operationId, one of <see cref="Operations"/>, acting as
    /// profileId; and in the same replica write runs apply, given the same instant, which writes the
    /// replica as the server will. touched names every replica row apply writes or deletes, by table
    /// and primary key (<see cref="Touch"/>); the server marks them for the next catch-up, and the
    /// replica's followers hear them once written. An operation ordering writes by time takes the
    /// instant in its body or query too. When apply throws nothing is queued. An action touching
    /// more than <see cref="TouchedLimit"/> rows cannot be queued: it is made on the server at once,
    /// after what is queued, and apply is not run; a catch-up brings the rows it wrote. While the
    /// queue cannot be sent then, it throws <see cref="HttpRequestException"/> and nothing is made.
    /// </summary>
    public async Task ActAsync(
        Guid profileId, string operationId, Func<DateTimeOffset, RequestInformation> request, IReadOnlyList<SyncTouched> touched,
        Action<SqliteConnection, DateTimeOffset> apply)
    {
        var ms = this.time.GetUtcNow().ToUnixTimeMilliseconds();
        var at = DateTimeOffset.FromUnixTimeMilliseconds(ms);
        var info = request(at);
        var (method, path, body) = Record(operationId, info);
        if (touched.Any(t => t.Table is null || t.Key is not { Count: >= 1 and <= 3 })) throw new UnsendableActionException("touched keys");
        if (touched.Count > TouchedLimit)
        {
            if (await FlushAsync().ConfigureAwait(false) != FlushResult.Done)
                throw new HttpRequestException(HttpRequestError.ConnectionError, "The server can't be reached to save this.");
            await connection.Adapter.SendNoContentAsync(info).ConfigureAwait(false);
            afterFlush?.Invoke();
            return;
        }
        var keys = touched.Select(t => (t.Table!, Parts: t.Key!.Select(Stored).ToList())).ToList();
        await replica.WriteAsync(db =>
        {
            apply(db, at);
            db.Execute("INSERT INTO queue.action(uuid, operation_id, method, path, body, profile_id, at) VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7)",
                Guid.NewGuid().ToString(), operationId, method, path, body, profileId, ms);
            var seq = db.Long("SELECT last_insert_rowid()");
            foreach (var (table, parts) in keys)
                db.Execute("INSERT INTO queue.action_touch(action, table_name, key1, key2, key3) VALUES (?1, ?2, ?3, ?4, ?5)",
                    seq, table, parts[0], parts.ElementAtOrDefault(1), parts.ElementAtOrDefault(2));
            db.Execute($"CREATE TABLE IF NOT EXISTS main.{Replica.AppliedTable} (seq INTEGER NOT NULL)");
            db.Execute($"DELETE FROM main.{Replica.AppliedTable}");
            db.Execute($"INSERT INTO main.{Replica.AppliedTable} VALUES (?1)", seq);
            return (0, SyncEngine.Changes(touched, db));
        }).ConfigureAwait(false);
        Schedule();
    }

    /// <summary>A call failed in transport: the server did not answer.</summary>
    internal static bool Unreached(Exception e) => e is HttpRequestException or TaskCanceledException or IOException;

    /// <summary>A replica row by table and its key parts in primary-key order: ids, integers or text.</summary>
    public static SyncTouched Touch(string table, params object[] key) => new()
    {
        Table = table,
        Key = [.. key.Select(part => part switch
        {
            Guid id => (UntypedNode)new UntypedString(id.ToString()),
            int number => new UntypedLong(number),
            long number => new UntypedLong(number),
            string text => new UntypedString(text),
            _ => throw new UnsendableActionException($"a key part {part}"),
        })],
    };

    /// <summary>
    /// Sends the queue in order until it is empty or a batch goes unanswered. A flush asked while one
    /// runs joins it, and that one goes on to send what was queued before the second was asked.
    /// </summary>
    public Task<FlushResult> FlushAsync()
    {
        lock (gate)
        {
            asked++;
            return draining ??= Task.Run(DrainAsync);
        }
    }

    /// <summary>
    /// Ends every drain and scheduled flush for good, as a session ends: nothing more is sent once a
    /// batch in flight is answered. Completes once the drain in flight has ended.
    /// </summary>
    public Task StopAsync()
    {
        stopped = true;
        lock (gate) return draining ?? Task.CompletedTask;
    }

    /// <summary>The first action of a burst starts the wait; the rest ride on it.</summary>
    private void Schedule()
    {
        lock (gate)
        {
            if (pending is not null) return;
            pending = Task.Run(async () =>
            {
                await debounce().ConfigureAwait(false);
                bool held;
                lock (gate)
                {
                    pending = null;
                    held = offline;
                }
                if (!held) await FlushAsync().ConfigureAwait(false);
            });
        }
    }

    private async Task<FlushResult> DrainAsync()
    {
        var served = 0;
        var removed = false;
        var outcome = FlushResult.Done;
        unreached = false;
        while (true)
        {
            lock (gate)
            {
                if (served >= asked || outcome != FlushResult.Done) break;
                served = asked;
            }
            (outcome, var some) = await SendAllAsync().ConfigureAwait(false);
            removed |= some;
        }
        if (outcome is FlushResult.Offline or FlushResult.Unsupported && await QueuedAsync().ConfigureAwait(false) == 0) outcome = FlushResult.Done;
        lock (gate)
        {
            offline = outcome == FlushResult.Offline && unreached;
            draining = null;
        }
        if (removed) afterFlush?.Invoke();
        return outcome;
    }

    private async Task<long?> QueuedAsync()
    {
        try
        {
            return await replica.ReadAsync(db => db.Long(ChangesQueued)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// A batch refused whole, as invalid or as too large, is sent again one action at a time until
    /// the action refused alone is dropped, so none blocks the queue for ever.
    /// </summary>
    private async Task<(FlushResult, bool Removed)> SendAllAsync()
    {
        var limit = BatchLimit;
        var removed = false;
        while (!unsupported && !stopped)
        {
            try
            {
                var batch = await replica.ReadAsync(db => Batch(db, limit)).ConfigureAwait(false);
                while (batch.Count > 1 && Oversized(batch)) batch.RemoveRange(batch.Count - batch.Count / 2, batch.Count / 2);
                if (batch.Count == 0) return (FlushResult.Done, removed);
                SyncActionResults? answer;
                try
                {
                    answer = await connection.Api.Sync.Actions.PostAsync(new SyncActionBatch { ApiVersion = ReplayVersion, Actions = batch }).ConfigureAwait(false);
                }
                catch (ApiFailure failure) when (failure.Status is 400 or 413)
                {
                    if (batch.Count > 1)
                    {
                        limit = 1;
                        continue;
                    }
                    await RemoveAsync([batch[0].Seq!.Value]).ConfigureAwait(false);
                    removed = true;
                    Tell(batch[0].OperationId!, failure.Code);
                    limit = BatchLimit;
                    continue;
                }
                var results = answer?.Results ?? [];
                if (results.Any(r => r.Code == "unsupported_version"))
                {
                    unsupported = true;
                    break;
                }
                var sent = batch.ToDictionary(a => a.Id!.Value);
                var answered = results.Where(r => r.Id is { } id && sent.ContainsKey(id)).Select(r => (Action: sent[r.Id!.Value], Result: r)).ToList();
                await RemoveAsync([.. answered.Select(a => a.Action.Seq!.Value)]).ConfigureAwait(false);
                removed |= answered.Count > 0;
                foreach (var (action, result) in answered)
                    if (result.Result == SyncActionResult_result.Rejected) Tell(action.OperationId!, result.Code);
                // The server stopped the batch at its first failure, short of an action of it: the rest go again later.
                if (answered.Count < batch.Count) return (FlushResult.Offline, removed);
            }
            catch (ApiFailure failure) when (failure.Code == "unauthorized")
            {
                Refusal = failure;
                return (FlushResult.Refused, removed);
            }
            catch (Exception e)
            {
                if (Unreached(e)) unreached = true;
                return (FlushResult.Offline, removed);
            }
        }
        return (unsupported ? FlushResult.Unsupported : FlushResult.Offline, removed);
    }

    /// <summary>Whether the batch's request body, as the client encodes it, is over <see cref="BodyLimit"/>.</summary>
    private bool Oversized(List<SyncAction> batch) =>
        connection.Api.Sync.Actions.ToPostRequestInformation(new SyncActionBatch { ApiVersion = ReplayVersion, Actions = batch }).Content.Length > BodyLimit;

    /// <summary>A rejection goes to notice unless it is of a create the server had made already.</summary>
    private void Tell(string operationId, string? code)
    {
        if (code == "conflict" && CreatesById.Contains(operationId)) return;
        notice?.Invoke(operationId, code);
    }

    private Task RemoveAsync(long[] seqs) => replica.WriteAsync(db =>
    {
        var list = Sql.Marks(seqs.Length);
        db.Execute($"DELETE FROM queue.action_touch WHERE action IN ({list}); DELETE FROM queue.action WHERE seq IN ({list})", [.. seqs.Cast<object?>()]);
        return (0, ReplicaChanges.None);
    });

    private static List<SyncAction> Batch(SqliteConnection db, int limit)
    {
        var actions = db.Rows("SELECT seq, uuid, operation_id, method, path, body, profile_id, at FROM queue.action ORDER BY seq LIMIT ?1", r => new SyncAction
        {
            Seq = r.GetInt64(0),
            Id = Guid.Parse(r.GetString(1)),
            OperationId = r.GetString(2),
            Method = Enum.Parse<SyncAction_method>(r.GetString(3)),
            Path = r.GetString(4),
            Body = r.IsDBNull(5) ? null : Untyped(JsonDocument.Parse((byte[])r.GetValue(5)).RootElement),
            ActingProfileId = Sql.Id((byte[])r.GetValue(6)),
            At = DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(7)),
            Touched = [],
        }, limit);
        if (actions.Count == 0) return actions;
        var bySeq = actions.ToDictionary(a => a.Seq!.Value);
        var touches = db.Rows(
            $"SELECT action, table_name, key1, key2, key3 FROM queue.action_touch WHERE action IN ({Sql.Marks(actions.Count)}) ORDER BY rowid",
            r => (Action: r.GetInt64(0), Touched: new SyncTouched
            {
                Table = r.GetString(1),
                Key = [.. Enumerable.Range(2, 3).Select(r.GetValue).TakeWhile(v => v is not DBNull).Select(v => v switch
                {
                    string text => (UntypedNode)new UntypedString(text),
                    long number => new UntypedLong(number),
                    _ => throw new UnsendableActionException($"a key part of {r.GetString(1)}"),
                })],
            }),
            [.. actions.Select(a => (object?)a.Seq)]);
        foreach (var (action, touched) in touches) bySeq[action].Touched!.Add(touched);
        return actions;
    }

    /// <summary>
    /// The request's method, its path relative to the API's base with its query, and its body, which
    /// replaySyncActions replays as operationId; nothing is sent.
    /// </summary>
    internal static (string Method, string Path, byte[]? Body) Record(string operationId, RequestInformation request)
    {
        if (!Operations.TryGetValue(operationId, out var operation)) throw new UnsendableActionException($"{operationId} is not an operation the queue sends");
        var method = request.HttpMethod.ToString().ToUpperInvariant();
        if (method != operation.Method) throw new UnsendableActionException($"{method} is not {operationId}'s method");
        var root = request.PathParameters.TryGetValue("baseurl", out var baseUrl) && baseUrl is string url ? new Uri(url).AbsolutePath.TrimEnd('/') : "";
        var full = request.URI.PathAndQuery;
        if (!full.StartsWith(root + "/", StringComparison.Ordinal)) throw new UnsendableActionException($"{full} is not under the API's base");
        var path = full[root.Length..];
        if (!Template(operation.Path).IsMatch(path)) throw new UnsendableActionException($"{path} is not {operationId}'s path");
        byte[]? body = null;
        if (request.Content is { } content)
        {
            if (content.Length > RecordedLimit) throw new UnsendableActionException("a body over 1 MiB");
            using var copy = new MemoryStream();
            content.CopyTo(copy);
            content.Position = 0;
            body = copy.Length == 0 ? null : copy.ToArray();
        }
        return (method, path, body);
    }

    /// <summary>A path template as a test of a relative path: each {parameter} one segment, then any query.</summary>
    private static Regex Template(string path) =>
        new("^" + Regex.Replace(Regex.Escape(path), @"\\\{[^}]+}", "[^/?]+") + @"(\?.*)?$", RegexOptions.CultureInvariant);

    /// <summary>A key part as the queue keeps it: an id as its text, an integer as one.</summary>
    private static object Stored(UntypedNode part) => part switch
    {
        UntypedString text => text.GetValue() ?? throw new UnsendableActionException("a null key part"),
        UntypedLong number => number.GetValue(),
        UntypedInteger number => (long)number.GetValue(),
        _ => throw new UnsendableActionException("a key part that is not an id, integer or text"),
    };

    /// <summary>JSON as the generated client's untyped values, to send as an action's body.</summary>
    private static UntypedNode Untyped(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => new UntypedObject(value.EnumerateObject().ToDictionary(p => p.Name, p => Untyped(p.Value))),
        JsonValueKind.Array => new UntypedArray([.. value.EnumerateArray().Select(Untyped)]),
        JsonValueKind.String => new UntypedString(value.GetString()),
        JsonValueKind.Number when value.TryGetInt64(out var number) => new UntypedLong(number),
        JsonValueKind.Number when value.TryGetDecimal(out var number) => new UntypedDecimal(number),
        JsonValueKind.Number => new UntypedDouble(value.GetDouble()),
        JsonValueKind.True => new UntypedBoolean(true),
        JsonValueKind.False => new UntypedBoolean(false),
        _ => new UntypedNull(),
    };
}
