using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.StationKit;
using static RabbitEars.Core.Tests.Sync.SyncKit;

namespace RabbitEars.Core.Tests.Playlists;

/// <summary>The cover is set and removed on the server, which the replica then follows.</summary>
public class PlaylistImageViewModelTests
{
    private static string ImagePath(Guid list) => $"/profiles/{Admin}/playlists/{list}/image";

    private sealed record Rig(PlaylistViewModel Vm, FakeServer Server, SignedIn SignedIn, Guid List);

    private static async Task<Rig> Open(string access = "owner", int titles = 1, Me? me = null, bool collectionOnly = false, bool cover = false)
    {
        var server = new FakeServer();
        var signedIn = server.SignIn(me ?? AdultMe());
        var list = Guid.Empty;
        await WriteAsync(signedIn, (db, _) =>
        {
            var items = Enumerable.Range(1, titles).Select(n => SeedTitle(db, $"Movie {n}")).ToArray();
            list = SeedList(db, "Weekend", owner: access == "owner" ? Admin : Kid, items: collectionOnly ? [] : items);
            if (access != "owner") SeedShare(db, list, Admin, access);
            if (collectionOnly)
            {
                db.Execute("INSERT INTO collection (id, name) VALUES (?1, 'Trilogy')", P(5));
                db.Execute("INSERT INTO playlist_entry (id, playlist_id, collection_id, rank, added_at) VALUES (?1, ?2, ?3, 'a0', 1)", Guid.CreateVersion7(), list, P(5));
            }
            if (cover) db.Execute("INSERT INTO cover (id, playlist_id, created_at) VALUES (?1, ?2, 1)", Guid.CreateVersion7(), list);
        });
        return new(new PlaylistViewModel(signedIn, new PlaylistRoute(list)), server, signedIn, list);
    }

    [Fact]
    public void ChoicesOfferEachTitleOnceAPosterAndForAVideoLibraryTitleABackdrop()
    {
        PlaylistEntry Movie() => new()
        {
            ItemId = P(1),
            Kind = PlaylistEntryKind.Movie,
            Item = new Item { Id = P(1), ParsedTitle = "Alien", PosterUrl = "/api/v2/artwork/poster/1", BackdropUrl = "/api/v2/artwork/backdrop/1" },
        };
        var entries = new[]
        {
            Movie(), Movie(),
            new PlaylistEntry { ItemId = P(3), Kind = PlaylistEntryKind.Song, Song = new MusicSong { Id = P(3), Title = "Hey", PosterUrl = "/api/v2/artwork/poster/album" } },
            new PlaylistEntry { ItemId = P(4), Kind = PlaylistEntryKind.Video, Video = new YouTubeVideo { Id = P(4), Title = "Clip" } },
            new PlaylistEntry { CollectionId = P(5), Kind = PlaylistEntryKind.Collection, Collection = new Collection { Id = P(5), Name = "Trilogy", PosterUrl = "/c" } },
        };

        var choices = PlaylistImageViewModel.ChoicesOf(entries);

        Assert.Equal(
            [
                (P(1), ArtworkKind.Poster, "Alien, poster", "/api/v2/artwork/poster/1"),
                (P(1), ArtworkKind.Backdrop, "Alien, backdrop", "/api/v2/artwork/backdrop/1"),
                (P(3), ArtworkKind.Poster, "Hey, poster", "/api/v2/artwork/poster/album"),
                (P(4), ArtworkKind.Poster, "Clip, poster", null),
            ],
            choices.Select(c => (c.ItemId, c.Kind, c.Label, c.Artwork)));
    }

    [Fact]
    public async Task OnlyTheOwnerSetsAnImageAndTheDialogReadsEveryEntrysChoices()
    {
        var shared = await Open("write");
        await shared.Vm.AppearAsync();
        Assert.Null(shared.Vm.CreateImageEditor());
        var kids = await Open(me: KidMe());
        await kids.Vm.AppearAsync();
        Assert.Null(kids.Vm.CreateImageEditor());

        var many = await Open(titles: 250);
        await many.Vm.AppearAsync();
        var editor = Assert.IsType<PlaylistImageViewModel>(many.Vm.CreateImageEditor());
        Assert.False(editor.HasImage);
        await editor.AppearAsync();
        Assert.Equal((500, ""), (editor.Choices.Count, editor.ChoicesNote));
    }

    [Fact]
    public async Task APlaylistOfOnlyCollectionsHasNothingToPick()
    {
        var rig = await Open(collectionOnly: true);
        await rig.Vm.AppearAsync();
        var editor = rig.Vm.CreateImageEditor()!;
        await editor.AppearAsync();
        Assert.Equal((0, "Nothing in it has artwork to pick."), (editor.Choices.Count, editor.ChoicesNote));
    }

    [Fact]
    public async Task PickingATitlesArtworkSetsItOnTheServerAndTheReplicaFollows()
    {
        var rig = await Open();
        rig.Server.Json("PUT", ImagePath(rig.List), "{}");
        await rig.Vm.AppearAsync();
        var editor = rig.Vm.CreateImageEditor()!;
        await editor.AppearAsync();
        var title = editor.Choices[1].ItemId;

        Assert.True(await editor.SetChoiceAsync(editor.Choices[1]));

        var body = JsonDocument.Parse(Assert.Single(rig.Server.Sent("PUT", ImagePath(rig.List))).Body!).RootElement;
        Assert.Equal((title.ToString(), "backdrop"), (body.GetProperty("itemId").GetString(), body.GetProperty("kind").GetString()));
        Assert.Equal((null, true), (editor.ChangeError, editor.IsIdle));
        Assert.False(rig.Vm.HasImage);

        // The cover reaches the replica with the next sync.
        await WriteAsync(rig.SignedIn, (db, changes) =>
        {
            var id = Guid.CreateVersion7();
            db.Execute("INSERT INTO cover (id, playlist_id, created_at) VALUES (?1, ?2, 1)", id, rig.List);
            changes.Add("cover", new RowKey(id));
        });
        await Until(() => rig.Vm.HasImage);
        Assert.StartsWith($"/api/v2/profiles/{Admin}/playlists/{rig.List}/image?v=", rig.Vm.Artwork);
    }

    [Fact]
    public async Task ALinkIsSentTrimmedAndABlankOneSendsNothing()
    {
        var rig = await Open();
        rig.Server.Json("PUT", ImagePath(rig.List), "{}");
        await rig.Vm.AppearAsync();
        var editor = rig.Vm.CreateImageEditor()!;
        Assert.False(await editor.SetLinkAsync("   "));
        Assert.Empty(rig.Server.Sent("PUT", ImagePath(rig.List)));
        Assert.True(await editor.SetLinkAsync("  https://example.com/a.png "));
        Assert.Equal("https://example.com/a.png", JsonDocument.Parse(Assert.Single(rig.Server.Sent("PUT", ImagePath(rig.List))).Body!).RootElement.GetProperty("url").GetString());
    }

    [Fact]
    public async Task AFileIsSentAsItsBytes()
    {
        var rig = await Open();
        rig.Server.Json("PUT", ImagePath(rig.List), "{}");
        await rig.Vm.AppearAsync();
        Assert.True(await rig.Vm.CreateImageEditor()!.SetFileAsync("GIF89a"u8.ToArray()));
        var sent = Assert.Single(rig.Server.Sent("PUT", ImagePath(rig.List)));
        Assert.Equal(("GIF89a", "application/octet-stream"), (sent.Body, sent.Request.Content!.Headers.ContentType!.MediaType));
    }

    [Fact]
    public async Task AFileThatCouldNotBeReadSendsNothingAndSaysSo()
    {
        var rig = await Open();
        await rig.Vm.AppearAsync();
        var editor = rig.Vm.CreateImageEditor()!;
        Assert.False(await editor.SetFileAsync(null));
        Assert.Equal("That file is not an image.", editor.ChangeError);
        Assert.Empty(rig.Server.Sent("PUT", ImagePath(rig.List)));
    }

    [Fact]
    public async Task ARefusalStaysInTheDialogAndSaysWhy()
    {
        var rig = await Open();
        rig.Server.On("PUT", ImagePath(rig.List), _ => FakeServer.Refusal(400, "invalid", "That link is not an image."));
        await rig.Vm.AppearAsync();
        var editor = rig.Vm.CreateImageEditor()!;
        Assert.False(await editor.SetLinkAsync("https://example.com/a.txt"));
        Assert.Equal(("That link is not an image.", true), (editor.ChangeError, editor.IsIdle));

        rig.Server.Unreachable = true;
        Assert.False(await editor.SetLinkAsync("https://example.com/a.png"));
        Assert.Equal(("Can’t reach that server.", true), (editor.ChangeError, editor.IsIdle));
    }

    [Fact]
    public async Task RemoveImageFromTheMenuOrTheDialogDeletesItAndTheReplicaFollows()
    {
        var rig = await Open(cover: true);
        rig.Server.Json("DELETE", ImagePath(rig.List), "", 204);
        await rig.Vm.AppearAsync();
        Assert.True(rig.Vm.HasImage);
        var editor = rig.Vm.CreateImageEditor()!;
        Assert.True(editor.HasImage);

        await rig.Vm.RemoveImageCommand.ExecuteAsync(null);
        Assert.Single(rig.Server.Sent("DELETE", ImagePath(rig.List)));
        Assert.Null(rig.Vm.ActionError);

        await WriteAsync(rig.SignedIn, (db, changes) =>
        {
            db.Execute("DELETE FROM cover WHERE playlist_id = ?1", rig.List);
            changes.Add("cover", new RowKey(Guid.CreateVersion7()));
        });
        await Until(() => !rig.Vm.HasImage);
        Assert.True(await editor.RemoveAsync());
        Assert.Equal(2, rig.Server.Sent("DELETE", ImagePath(rig.List)).Count);
    }
}
