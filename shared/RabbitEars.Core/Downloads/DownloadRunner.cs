using System.Net;
using System.Net.Http.Headers;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Downloads;

public sealed partial class DownloadStore
{
    /// <summary>By title: each transfer in flight, which cancelling stops.</summary>
    private readonly Dictionary<Guid, CancellationTokenSource> transfers = [];

    /// <summary>By title: the share each transfer in flight has fetched, kept out of the ledger.</summary>
    private readonly Dictionary<Guid, double> shares = [];

    private bool pumping;
    private bool pumpAgain;
    private bool waitingToPump;

    /// <summary>Pumps stopped in a row, which lengthen the wait before the next.</summary>
    private int stops;

    private CancellationTokenSource attached = new();

    /// <summary>
    /// While signed in: claims every waiting title that fits the free storage, oldest request first,
    /// in one batch per profile, so the server prepares them back to back; then fetches each claimed
    /// title, all at once, and returns once those transfers end. One that would leave less than
    /// <see cref="ReserveBytes"/> free waits for space, and a smaller one behind it may go first.
    /// One the server stops goes again by itself, after a wait that doubles up to five minutes.
    /// </summary>
    public async Task PumpAsync()
    {
        SignedIn signedIn;
        List<Guid> next;
        CancellationToken cancel;
        lock (gate)
        {
            if (link is null) return;
            signedIn = link;
            cancel = attached.Token;
            if (pumping)
            {
                pumpAgain = true;
                return;
            }
            pumping = true;
            next = NextTitles();
        }
        var started = new List<Task<bool>>();
        bool stopped;
        try
        {
            stopped = !await ClaimAsync(next, signedIn, cancel).ConfigureAwait(false);
            lock (gate)
            {
                foreach (var id in next)
                {
                    if (ledger.Titles.GetValueOrDefault(id)?.Claim is null || transfers.ContainsKey(id) || link != signedIn) continue;
                    var transfer = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    transfers[id] = transfer;
                    started.Add(Task.Run(() => TransferAsync(id, signedIn, transfer)));
                }
            }
            await ReleaseFetchedAsync(signedIn, cancel).ConfigureAwait(false);
        }
        finally
        {
            bool again;
            lock (gate)
            {
                pumping = false;
                again = pumpAgain;
                pumpAgain = false;
            }
            if (again) Start(PumpAsync);
        }
        foreach (var going in await Task.WhenAll(started).ConfigureAwait(false))
            if (!going) stopped = true;
        lock (gate)
        {
            if (stopped && link == signedIn && ledger.Titles.Values.Any(t => t.State == TitleState.Pending)) PumpLater();
            else if (!stopped) stops = 0;
        }
    }

    /// <summary>Pumps again after a wait that starts at the poll interval and doubles with each pump stopped in a row. Under the gate.</summary>
    private void PumpLater()
    {
        if (waitingToPump) return;
        waitingToPump = true;
        var wait = TimeSpan.FromTicks(Math.Min(pollInterval.Ticks << Math.Min(stops, 10), TimeSpan.FromMinutes(5).Ticks));
        stops++;
        var cancel = attached.Token;
        Start(async () =>
        {
            try
            {
                await Task.Delay(wait, time, cancel).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                lock (gate) waitingToPump = false;
            }
            await PumpAsync().ConfigureAwait(false);
        });
    }

    /// <summary>The titles to claim and fetch now, in download order: each one waiting and not in flight that leaves <see cref="ReserveBytes"/> free. Under the gate.</summary>
    private List<Guid> NextTitles()
    {
        // A title in flight counts whole, which errs toward waiting.
        var room = freeBytes() - ReserveBytes - transfers.Keys.Sum(id => ledger.Titles.GetValueOrDefault(id)?.SizeBytes ?? 0);
        var next = new List<Guid>();
        var seen = new HashSet<Guid>();
        foreach (var id in ledger.Requests.OrderBy(r => r.CreatedAt).SelectMany(r => r.Titles))
        {
            if (!seen.Add(id) || transfers.ContainsKey(id) || !ledger.Titles.TryGetValue(id, out var title)
                || title.State is not (TitleState.Pending or TitleState.WaitingForSpace)) continue;
            if (title.SizeBytes > room)
            {
                ledger.Titles[id] = title with { State = TitleState.WaitingForSpace };
                continue;
            }
            room -= title.SizeBytes;
            next.Add(id);
        }
        Save();
        Tell();
        return next;
    }

    /// <summary>
    /// Claims those of the titles not yet claimed, in one batch per profile of at most 5000, each at
    /// its own quality, in order. A title the server refuses fails alone. False when the server is
    /// gone or refuses the device for now.
    /// </summary>
    private async Task<bool> ClaimAsync(IReadOnlyList<Guid> items, SignedIn signedIn, CancellationToken cancel)
    {
        List<(Guid Profile, List<StoredTitle> Titles)> batches = [];
        lock (gate)
            foreach (var id in items)
            {
                if (ledger.Titles.GetValueOrDefault(id) is not { Claim: null } title || Claimant(id, signedIn.Me) is not { } profile) continue;
                var at = batches.FindIndex(b => b.Profile == profile && b.Titles.Count < 5000);
                if (at < 0) batches.Add((profile, [title]));
                else batches[at].Titles.Add(title);
            }
        foreach (var (profile, titles) in batches)
        {
            DownloadBatch? answer;
            try
            {
                answer = await signedIn.Api.Profiles[profile].Downloads.Batch.PostAsync(new DownloadBatchInput
                {
                    Titles = titles.Select(t => new DownloadBatchTitle { ItemId = t.ItemId, EditionId = t.EditionId, Quality = t.Quality }).ToList(),
                    Snapshot = await Snapshot().ConfigureAwait(false),
                }, cancellationToken: cancel).ConfigureAwait(false);
            }
            catch (ApiFailure f)
            {
                lock (gate)
                {
                    foreach (var title in titles)
                        if (!Refused(title.ItemId, f)) return false;
                    Save();
                }
                Tell();
                continue;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
            {
                return false;
            }
            lock (gate)
            {
                foreach (var result in answer?.Results ?? [])
                {
                    if (result.ItemId is not { } id || !ledger.Titles.ContainsKey(id)) continue;
                    if (result.Download is { Id: { } download } made)
                        Update(id, t => t with { Claim = new DownloadClaim(download, profile, made.Container ?? "mp4"), SizeBytes = made.SizeBytes ?? t.SizeBytes });
                    else
                        Update(id, t => t with
                        {
                            State = TitleState.Failed,
                            Reason = result.Error?.Code == Error_code.Conflict ? Unkeepable : result.Error?.Message ?? "The server answered nothing",
                        });
                }
                Save();
            }
            Tell();
        }
        return true;
    }

    /// <summary>Who claims the title now: the active profile when it asked for it, else a profile the server answers for that did. Under the gate.</summary>
    private Guid? Claimant(Guid item, Me me)
    {
        var asking = ledger.Requests.Where(r => r.Titles.Contains(item)).Select(r => r.ProfileId).ToList();
        if (me.ActiveProfileId is { } active && asking.Contains(active)) return active;
        return asking.FirstOrDefault(p => Answers(p, me)) is var found && found != Guid.Empty ? found : null;
    }

    /// <summary>Whether the server answers for the profile now: the active one, or a kid while an adult is.</summary>
    private static bool Answers(Guid profile, Me me)
    {
        var kids = (me.Profiles ?? []).Where(p => p.Kind == AccountKind.Kid).Select(p => p.Id).ToHashSet();
        return profile == me.ActiveProfileId || !kids.Contains(me.ActiveProfileId) && kids.Contains(profile);
    }

    /// <summary>
    /// Fetches a claimed title once the server has it ready, resuming what an earlier transfer kept,
    /// with its subtitles, then releases the claim. A claim the server lost is made again once.
    /// False stops the pump: the server is gone or refuses the device for now.
    /// </summary>
    private async Task<bool> TransferAsync(Guid id, SignedIn signedIn, CancellationTokenSource transfer, bool again = false)
    {
        var cancel = transfer.Token;
        try
        {
            StoredTitle title;
            DownloadClaim claim;
            lock (gate)
            {
                if (ledger.Titles.GetValueOrDefault(id) is not { Claim: { } held } found) return true;
                (title, claim) = (found, held);
                Update(id, t => t with { State = TitleState.Preparing });
                Save();
            }
            Tell();
            var name = $"{id}.{claim.Container}";
            void Validated(string? etag)
            {
                lock (gate)
                {
                    Update(id, t => t with { ETag = etag });
                    Save();
                }
            }

            var part = FileOf(name + ".part");
            await FetchAsync(signedIn.Server, claim.File, part, title.ETag, share => Progressed(id, share), Validated, cancel).ConfigureAwait(false);
            var ready = await signedIn.Api.Profiles[claim.ProfileId].Downloads[claim.Id].GetAsync(cancellationToken: cancel).ConfigureAwait(false);
            var subtitles = await KeepSubtitlesAsync(signedIn.Server, id, ready, cancel).ConfigureAwait(false);
            var (above, addresses) = await signedIn.Sync.Replica.ReadAsync(db =>
            {
                var up = DownloadRows.Above(db, id);
                return (up, DownloadRows.Art(db, claim.ProfileId, [id, .. up]));
            }).ConfigureAwait(false);
            var art = await KeepArtAsync(signedIn.Server, addresses, cancel).ConfigureAwait(false);
            lock (gate)
            {
                if (!ledger.Titles.ContainsKey(id))
                {
                    TryDelete(part);
                    return true;
                }
                File.Move(part, FileOf(name), overwrite: true);
                Update(id, t => t with
                {
                    File = name,
                    MediaFileId = ready?.MediaFileId,
                    SizeBytes = ready?.SizeBytes ?? new FileInfo(FileOf(name)).Length,
                    Subtitles = subtitles,
                    Above = above,
                    Art = art,
                    ETag = null,
                    State = TitleState.OnDevice,
                });
                Save();
            }
            Tell();
            if (await ReleaseAsync(claim, signedIn, cancel).ConfigureAwait(false))
                lock (gate)
                {
                    Update(id, t => t with { Claim = null });
                    Save();
                }
            return true;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // Removed, or signed out: a removed title's part goes at the next collect.
            lock (gate)
                if (ledger.Titles.GetValueOrDefault(id) is { State: TitleState.Preparing or TitleState.Downloading })
                    Update(id, t => t with { State = TitleState.Pending });
            return true;
        }
        catch (Exception e)
        {
            return await StoppedAsync(id, e, signedIn, again, transfer).ConfigureAwait(false);
        }
        finally
        {
            lock (gate)
            {
                if (transfers.TryGetValue(id, out var current) && current == transfer) transfers.Remove(id);
                shares.Remove(id);
                Save();
            }
            Tell();
        }
    }

    /// <summary>
    /// GETs relative into file, resuming from what file holds when etag names the copy it is of; an
    /// answer of the whole file starts it over, and validated hears its strong ETag, which a later
    /// fetch resumes against.
    /// </summary>
    private static async Task FetchAsync(ServerConnection server, string relative, string file, string? etag, Action<double>? progress, Action<string?>? validated, CancellationToken cancel)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(server.Endpoint.BaseUri, relative));
        var have = File.Exists(file) ? new FileInfo(file).Length : 0;
        if (have > 0 && etag is not null)
        {
            request.Headers.Range = new RangeHeaderValue(have, null);
            request.Headers.IfRange = new RangeConditionHeaderValue(EntityTagHeaderValue.Parse(etag));
        }
        using var response = await server.SendAsync(request, cancel).ConfigureAwait(false);
        var resumed = response.StatusCode == HttpStatusCode.PartialContent;
        if (!resumed) validated?.Invoke(response.Headers.ETag is { IsWeak: false } tag ? tag.ToString() : null);
        var total = (resumed ? have : 0) + (response.Content.Headers.ContentLength ?? 0);
        await using var source = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        await using var sink = new FileStream(file, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read);
        var received = resumed ? have : 0;
        var buffer = new byte[1 << 20];
        int read;
        while ((read = await source.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
        {
            await sink.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
            received += read;
            if (total > 0) progress?.Invoke((double)received / total);
        }
    }

    /// <summary>The text subtitles of a ready download, each kept as WebVTT beside it; one that does not come is left out.</summary>
    private async Task<List<StoredSubtitle>> KeepSubtitlesAsync(ServerConnection server, Guid id, Download? ready, CancellationToken cancel)
    {
        var kept = new List<StoredSubtitle>();
        foreach (var subtitle in ready?.Subtitles ?? [])
        {
            if (subtitle is not { TrackId: { } track, Url: { Length: > 0 } url }) continue;
            var file = $"{id}-{track}.vtt";
            try
            {
                await FetchAsync(server, url, FileOf(file), null, null, null, cancel).ConfigureAwait(false);
            }
            catch (Exception e) when (e is ApiFailure or HttpRequestException or IOException)
            {
                continue;
            }
            kept.Add(new StoredSubtitle(track, subtitle.Language, subtitle.Title, subtitle.IsForced == true, file));
        }
        return kept;
    }

    /// <summary>Keeps the artwork a kept collection or playlist shows with, as the replica names it to the profile.</summary>
    private async Task DescribeAsync(KeepTarget target, Guid profile)
    {
        SignedIn? signedIn;
        CancellationToken cancel;
        lock (gate) (signedIn, cancel) = (link, attached.Token);
        if (signedIn is null) return;
        var addresses = await signedIn.Sync.Replica.ReadAsync(db => DownloadRows.Art(db, profile, target)).ConfigureAwait(false);
        var art = await KeepArtAsync(signedIn.Server, addresses, cancel).ConfigureAwait(false);
        lock (gate)
        {
            var at = ledger.Requests.FindIndex(r => r.ProfileId == profile && r.Target.Equals(target));
            if (at < 0) return;
            ledger.Requests[at] = ledger.Requests[at] with { Art = art };
            Save();
        }
    }

    /// <summary>The addresses of the artwork kept, each fetched once whichever titles share it; one the server does not send is left out.</summary>
    private async Task<List<string>> KeepArtAsync(ServerConnection server, List<string> addresses, CancellationToken cancel)
    {
        var kept = new List<string>();
        foreach (var address in addresses)
        {
            var file = ArtFileOf(address);
            if (!File.Exists(file))
                try
                {
                    var bytes = await server.GetBytesAsync(address, cancel).ConfigureAwait(false);
                    Directory.CreateDirectory(ArtFolder);
                    await File.WriteAllBytesAsync(file + ".part", bytes, cancel).ConfigureAwait(false);
                    File.Move(file + ".part", file, overwrite: true);
                }
                catch (Exception e) when (e is ApiFailure or HttpRequestException or IOException)
                {
                    continue;
                }
            kept.Add(address);
        }
        return kept;
    }

    /// <summary>Where a title stands after its transfer threw; false stops the pump.</summary>
    private async Task<bool> StoppedAsync(Guid id, Exception e, SignedIn signedIn, bool again, CancellationTokenSource transfer)
    {
        if (e is ApiFailure { NotFound: true }) return await ReclaimAsync(id, signedIn, again, transfer).ConfigureAwait(false);
        lock (gate)
        {
            if (e is ApiFailure f)
            {
                var going = Refused(id, f);
                Save();
                return going;
            }
            // No answer, or one cut short: what arrived stays for the next transfer to resume.
            Update(id, t => t with { State = TitleState.Pending });
            Save();
            return false;
        }
    }

    /// <summary>The claim expired or went: claimed again once, then the title fails.</summary>
    private async Task<bool> ReclaimAsync(Guid id, SignedIn signedIn, bool again, CancellationTokenSource transfer)
    {
        lock (gate)
        {
            if (ledger.Titles.GetValueOrDefault(id) is not { } title) return true;
            // Another profile's 404 is the server not answering for it now; its claim waits for it.
            if (title.Claim is { } claim && !Answers(claim.ProfileId, signedIn.Me))
            {
                Update(id, t => t with { State = TitleState.Pending });
                return true;
            }
            TryDelete(FileOf($"{id}.{title.Claim?.Container}.part"));
            Update(id, t => t with { Claim = null, ETag = null, State = again ? TitleState.Failed : TitleState.Pending, Reason = again ? "The server answered 404" : null });
            Save();
            if (again) return true;
        }
        if (!await ClaimAsync([id], signedIn, transfer.Token).ConfigureAwait(false)) return false;
        return await TransferAsync(id, signedIn, transfer, again: true).ConfigureAwait(false);
    }

    /// <summary>Lets the server forget the claims of titles already on the device.</summary>
    private async Task ReleaseFetchedAsync(SignedIn signedIn, CancellationToken cancel)
    {
        List<(Guid Id, DownloadClaim Claim)> fetched;
        lock (gate) fetched = ledger.Titles.Values.Where(t => t is { State: TitleState.OnDevice, Claim: not null }).Select(t => (t.ItemId, t.Claim!)).ToList();
        foreach (var (id, claim) in fetched)
        {
            if (!await ReleaseAsync(claim, signedIn, cancel).ConfigureAwait(false)) continue;
            lock (gate)
            {
                Update(id, t => t with { Claim = null });
                Save();
            }
        }
    }

    /// <summary>Whether the server no longer holds the claim, released now or gone before.</summary>
    private async Task<bool> ReleaseAsync(DownloadClaim claim, SignedIn signedIn, CancellationToken cancel)
    {
        if (!Answers(claim.ProfileId, signedIn.Me)) return false;
        try
        {
            await signedIn.Api.Profiles[claim.ProfileId].Downloads[claim.Id].DeleteAsync(cancellationToken: cancel).ConfigureAwait(false);
            return true;
        }
        catch (ApiFailure f)
        {
            return f.NotFound;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// A 401 or 403 waits, as a device signed out, which the session wipes, or at Who's watching;
    /// 404 is a download gone, which the next pump claims again; 409 is a title this device may
    /// never keep. Under the gate; false stops the pump.
    /// </summary>
    private bool Refused(Guid id, ApiFailure failure)
    {
        var (state, reason, going) = failure.Status switch
        {
            401 or 403 => (TitleState.Pending, null, false),
            404 => (TitleState.Pending, null, true),
            409 => (TitleState.Failed, Unkeepable, true),
            _ => (TitleState.Failed, failure.Message, true),
        };
        Update(id, t => t with { State = state, Reason = reason, ETag = null });
        return going;
    }

    /// <summary>The ledger hears only that bytes arrived; the share goes to <see cref="shares"/>, and only a new whole percent of it.</summary>
    private void Progressed(Guid id, double share)
    {
        lock (gate)
        {
            if (ledger.Titles.GetValueOrDefault(id)?.State == TitleState.Preparing) Update(id, t => t with { State = TitleState.Downloading });
            else if ((int)(shares.GetValueOrDefault(id, -1) * 100) == (int)(share * 100)) return;
            shares[id] = share;
        }
        Tell();
    }

    /// <summary>Under the gate.</summary>
    private void StopTransfers()
    {
        attached.Cancel();
        attached = new CancellationTokenSource();
        transfers.Clear();
        shares.Clear();
        waitingToPump = false;
        stops = 0;
    }
}
