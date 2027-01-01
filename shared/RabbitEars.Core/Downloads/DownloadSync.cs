using Microsoft.Data.Sqlite;
using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;

namespace RabbitEars.Core.Downloads;

public sealed partial class DownloadStore
{
    /// <summary>
    /// What downloading the target would keep, each title at its library's quality, as the server
    /// resolves it now for this device and profile. Throws <see cref="ApiFailure"/> as the server
    /// refuses, a 404 when the profile may no longer see the target.
    /// </summary>
    public async Task<DownloadPlan> PlanAsync(KeepTarget target, Guid profile)
    {
        var signedIn = link ?? throw new InvalidOperationException("Downloads are not signed in.");
        target = await signedIn.Sync.Replica.ReadAsync(db => Shaped(db, target)).ConfigureAwait(false);
        var quality = await QualityAsync(target, profile, signedIn).ConfigureAwait(false);
        var titles = await ResolveAsync(target, profile, signedIn).ConfigureAwait(false)
            ?? throw new ApiFailure(404, "not_found", "This is no longer available.");
        return new DownloadPlan(profile, target, quality, Kept(titles, target, profile));
    }

    /// <summary>
    /// The target as the replica names it, and for an item whether it stands: a movie, episode,
    /// song or video stands for itself, at the edition asked for only if a movie or episode.
    /// </summary>
    private static KeepTarget Shaped(SqliteConnection db, KeepTarget target)
    {
        switch (target.Scope)
        {
            case KeepScope.Collection:
                return target with { Name = db.Text("SELECT name FROM collection WHERE id = ?1", target.Id) ?? target.Name };
            case KeepScope.Playlist:
                return target with { Name = db.Text("SELECT name FROM playlist WHERE id = ?1", target.Id) ?? target.Name };
        }
        var item = db.Rows("""
            SELECT i.kind, COALESCE(NULLIF(m.title, ''), i.parsed_title) FROM item i LEFT JOIN shown_metadata m ON m.item_id = i.id
            WHERE i.id = ?1
            """, r => (Kind: r.GetString(0), Name: r.IsDBNull(1) ? null : r.GetString(1)), target.Id).FirstOrDefault();
        if (item.Kind is null) return target;
        var single = item.Kind is "movie" or "episode" or "song" or "video";
        return target with
        {
            Name = item.Name ?? target.Name,
            Standing = !single,
            Music = target.Music || item.Kind is "song" or "album" or "artist",
            EditionId = item.Kind is "movie" or "episode" ? target.EditionId : null,
        };
    }

    /// <summary>Plans and keeps a request in one go, unless it is big enough to ask about first; then the plan is answered.</summary>
    public async Task<DownloadPlan?> DownloadAsync(KeepTarget target, Guid profile)
    {
        var plan = await PlanAsync(target, profile).ConfigureAwait(false);
        if (NeedsConfirmation(plan)) return plan;
        Keep(plan);
        return null;
    }

    /// <summary>
    /// What the Downloads list names a request's quality: the profile's for the library holding the
    /// target's own item, else a movie's or a song's default. Each title keeps at its own library's.
    /// </summary>
    private async Task<DownloadQuality> QualityAsync(KeepTarget target, Guid profile, SignedIn signedIn)
    {
        var settings = Settings(profile);
        var library = target.Scope != KeepScope.Item ? null : await signedIn.Sync.Replica.ReadAsync(db => db.Rows(
            "SELECT l.id, l.kind FROM item i JOIN library l ON l.id = i.library_id WHERE i.id = ?1",
            r => ((Guid Id, string Kind)?)(Sql.Id((byte[])r[0]), r.GetString(1)), target.Id).FirstOrDefault()).ConfigureAwait(false);
        if (library is { } found && KindOfLibrary(found.Kind) is { } kind) return settings.Quality(found.Id, kind);
        return target.Music ? DownloadQuality.Aac256 : DownloadQuality.OneZeroEightZerop;
    }

    internal static LibraryKind? KindOfLibrary(string kind) => kind switch
    {
        "movies" => LibraryKind.Movies,
        "tv" => LibraryKind.Tv,
        "music" => LibraryKind.Music,
        "youtube" => LibraryKind.Youtube,
        _ => null,
    };

    /// <summary>
    /// The titles the target stands for, expanded from the replica, each resolved by the server at
    /// its library's quality in one call; null when the profile may no longer see the target, here
    /// or on the server.
    /// </summary>
    private async Task<List<DownloadTitle>?> ResolveAsync(KeepTarget target, Guid profile, SignedIn signedIn, CancellationToken cancel = default)
    {
        var titles = await signedIn.Sync.Replica.ReadAsync(db => DownloadRows.Titles(db, target, profile)).ConfigureAwait(false);
        if (titles is null) return null;
        if (titles.Count == 0) return [];
        var settings = Settings(profile);
        try
        {
            var resolved = await signedIn.Api.Profiles[profile].Downloads.Resolve.PostAsync(new DownloadResolveInput
            {
                Titles = titles.Select(t => new DownloadResolveTitle
                {
                    ItemId = t.ItemId,
                    EditionId = t.EditionId,
                    Quality = settings.Quality(t.LibraryId, DownloadSettings.LibraryOf(t.Kind)),
                }).ToList(),
                Snapshot = await Snapshot().ConfigureAwait(false),
            }, cancellationToken: cancel).ConfigureAwait(false);
            return resolved?.Titles ?? [];
        }
        catch (ApiFailure f) when (f.NotFound)
        {
            return null;
        }
    }

    /// <summary>
    /// While online with the profile active: drops what it may no longer keep, brings each standing
    /// request up to date, and fetches what is new. A profile the server no longer knows loses its
    /// downloads, and a device it no longer knows loses all of them, as its session ends. What
    /// already waits is fetched whether or not the rest went through.
    /// </summary>
    public async Task SyncAsync(Guid profile)
    {
        SignedIn signedIn;
        CancellationToken cancel;
        lock (gate)
        {
            if (link is null) return;
            (signedIn, cancel) = (link, attached.Token);
        }
        ForgetProfilesGone(signedIn.Me);
        try
        {
            await RefreshAsync(profile, signedIn, cancel).ConfigureAwait(false);
        }
        catch (ApiFailure f) when (f.NotFound)
        {
            Wipe(profile);
        }
        catch (Exception e) when (e is ApiFailure or HttpRequestException or OperationCanceledException)
        {
            // The next sync goes again.
        }
        await PumpAsync().ConfigureAwait(false);
    }

    /// <summary>Only the owner's Me lists pending adults, so only it names every profile the household has.</summary>
    private void ForgetProfilesGone(Me me)
    {
        if (me.Household?.AdultId is not { } owner || owner != me.ActiveProfileId) return;
        var known = (me.Profiles ?? []).Select(p => p.Id).OfType<Guid>().ToHashSet();
        List<Guid> gone;
        lock (gate) gone = ledger.Requests.Select(r => r.ProfileId).Concat(ledger.Settings.Keys).Where(p => !known.Contains(p)).Distinct().ToList();
        foreach (var profile in gone) Wipe(profile);
    }

    private async Task RefreshAsync(Guid profile, SignedIn signedIn, CancellationToken cancel)
    {
        var held = Requests(profile).SelectMany(r => r.Titles).Distinct().Order().ToList();
        foreach (var chunk in held.Chunk(5000))
        {
            var answer = await signedIn.Api.Profiles[profile].Downloads.Sync.PostAsync(new DownloadSyncInput { ItemIds = [.. chunk.Select(id => (Guid?)id)] }, cancellationToken: cancel).ConfigureAwait(false);
            lock (gate) Drop((answer?.Remove ?? []).OfType<Guid>().ToHashSet(), profile);
        }
        foreach (var request in Requests(profile).Where(r => r.Target.Standing))
        {
            var titles = await ResolveAsync(request.Target, profile, signedIn, cancel).ConfigureAwait(false);
            lock (gate)
            {
                if (titles is null)
                {
                    ledger.Requests.RemoveAll(r => r.ProfileId == profile && r.Target.Equals(request.Target));
                    Collect();
                }
                else Apply(titles, request.Target, profile, request.Quality);
            }
        }
        lock (gate)
        {
            foreach (var (id, title) in ledger.Titles.ToList())
                if (title.State == TitleState.Failed && !title.Unkeepable) ledger.Titles[id] = title with { State = TitleState.Pending, Reason = null };
            Collect();
        }
    }

    /// <summary>Takes titles the replica has watched out of the profile's standing requests where their library removes them.</summary>
    private async Task ApplyKeepPolicyAsync(Guid profile)
    {
        if (link is not { } signedIn) return;
        var watched = (await signedIn.Sync.Replica.ReadAsync(db => db.Rows("SELECT item_id FROM watch_state WHERE account_id = ?1 AND watched",
            r => Sql.Id((byte[])r[0]), profile)).ConfigureAwait(false)).ToHashSet();
        var settings = Settings(profile);
        lock (gate)
        {
            // Detached meanwhile: the folder may be going.
            if (link != signedIn) return;
            for (var i = 0; i < ledger.Requests.Count; i++)
            {
                var request = ledger.Requests[i];
                if (request.ProfileId != profile || !request.Target.Standing) continue;
                ledger.Requests[i] = request with
                {
                    Titles = request.Titles.Where(id => !watched.Contains(id) || ledger.Titles.GetValueOrDefault(id) is not { } title
                        || settings.Keeps(title.LibraryId, DownloadSettings.LibraryOf(title.Kind))).ToList(),
                };
            }
            Collect();
        }
    }

    /// <summary>The server answered again or went: the Downloaded filter follows, and a return syncs.</summary>
    private void Reached()
    {
        var reached = link?.Server.Reached;
        lock (gate)
        {
            if (reached == false && !filterOn) (filterOn, filterAutomatic) = (true, true);
            else if (reached == true && filterAutomatic) (filterOn, filterAutomatic) = (false, false);
        }
        Tell();
        if (reached == true) SyncActive();
    }
}
