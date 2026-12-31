using System.Text.Json;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;
using static RabbitEars.Core.Tests.Playlists.PlaylistFixtures;
using static RabbitEars.Core.Tests.Stations.Fixtures;

namespace RabbitEars.Core.Tests.Playlists;

public class PlaylistImageViewModelTests
{
    private static readonly string ImagePath = $"{Base}/{{id}}/image";

    private static (PlaylistViewModel Vm, FakeServer Server, RabbitEars.Core.Session.SignedIn SignedIn) Open(string? playlist = null, string[]? entries = null, Me? me = null)
    {
        var server = new FakeServer().Json("GET", $"{Base}/{{id}}", playlist ?? Playlist(7, "Weekend"))
            .Paged($"{Base}/{{id}}/entries", entries ?? [Entry(1, "Alien")])
            .Paged($"{Base}/{{id}}/play-order", [Row(1, 1, "Alien")]);
        var signedIn = server.SignIn(me ?? Adult());
        return (new PlaylistViewModel(signedIn, new PlaylistRoute(P(7))), server, signedIn);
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
        var (shared, _, _) = Open(Playlist(7, "Weekend", access: "write"));
        await shared.AppearAsync();
        Assert.Null(shared.CreateImageEditor());
        var (kids, _, _) = Open(me: Kid());
        await kids.AppearAsync();
        Assert.Null(kids.CreateImageEditor());

        var many = Enumerable.Range(1, 250).Select(n => Entry(n, $"Movie {n}")).ToArray();
        var (vm, _, _) = Open(entries: many);
        await vm.AppearAsync();
        var editor = Assert.IsType<PlaylistImageViewModel>(vm.CreateImageEditor());
        Assert.False(editor.HasImage);
        await editor.AppearAsync();
        Assert.Equal((500, ""), (editor.Choices.Count, editor.ChoicesNote));
    }

    [Fact]
    public async Task APlaylistOfOnlyCollectionsHasNothingToPick()
    {
        var collection = $$$"""{"id":"{{{Id(1005)}}}","kind":"collection","collectionId":"{{{Id(5)}}}","itemCount":2,"collection":{"id":"{{{Id(5)}}}","name":"Trilogy"}}""";
        var (vm, _, _) = Open(entries: [collection]);
        await vm.AppearAsync();
        var editor = vm.CreateImageEditor()!;
        await editor.AppearAsync();
        Assert.Equal((0, "Nothing in it has artwork to pick."), (editor.Choices.Count, editor.ChoicesNote));
    }

    [Fact]
    public async Task PickingATitlesArtworkSetsItThenReloadsThePlaylistWithoutItsEcho()
    {
        var (vm, server, signedIn) = Open();
        server.Json("PUT", ImagePath, Playlist(7, "Weekend", extra: ",\"imageUrl\":\"/api/v2/x/image?v=1\""));
        await vm.AppearAsync();
        var editor = vm.CreateImageEditor()!;
        await editor.AppearAsync();
        server.Json("GET", $"{Base}/{{id}}", Playlist(7, "Weekend", extra: ",\"imageUrl\":\"/api/v2/x/image?v=1\",\"posterUrl\":\"/p\""));

        Assert.True(await editor.SetChoiceAsync(editor.Choices[1]));
        var body = JsonDocument.Parse(Assert.Single(server.Sent("PUT", ImagePath)).Body!).RootElement;
        Assert.Equal((Id(1), "backdrop"), (body.GetProperty("itemId").GetString(), body.GetProperty("kind").GetString()));
        Assert.Equal(("/api/v2/x/image?v=1", true, null), (vm.Artwork, vm.HasImage, editor.ChangeError));
        Assert.True(editor.IsIdle);

        var reads = server.Sent("GET", $"{Base}/{{id}}").Count;
        signedIn.Live.Dispatch(new Event { Kind = EventKind.Playlist, PlaylistId = P(7) });
        Assert.Equal(reads, server.Sent("GET", $"{Base}/{{id}}").Count);
    }

    [Fact]
    public async Task ALinkIsSentTrimmedAndABlankOneSendsNothing()
    {
        var (vm, server, _) = Open();
        server.Json("PUT", ImagePath, Playlist(7, "Weekend"));
        await vm.AppearAsync();
        var editor = vm.CreateImageEditor()!;
        Assert.False(await editor.SetLinkAsync("   "));
        Assert.Empty(server.Sent("PUT", ImagePath));
        Assert.True(await editor.SetLinkAsync("  https://example.com/a.png "));
        Assert.Equal("https://example.com/a.png", JsonDocument.Parse(Assert.Single(server.Sent("PUT", ImagePath)).Body!).RootElement.GetProperty("url").GetString());
    }

    [Fact]
    public async Task AFileIsSentAsItsBytes()
    {
        var (vm, server, _) = Open();
        server.Json("PUT", ImagePath, Playlist(7, "Weekend"));
        await vm.AppearAsync();
        Assert.True(await vm.CreateImageEditor()!.SetFileAsync("GIF89a"u8.ToArray()));
        var sent = Assert.Single(server.Sent("PUT", ImagePath));
        Assert.Contains(Id(7), sent.Path);
        Assert.Equal(("GIF89a", "application/octet-stream"), (sent.Body, sent.Request.Content!.Headers.ContentType!.MediaType));
    }

    [Fact]
    public async Task AFileThatCouldNotBeReadSendsNothingAndSaysSo()
    {
        var (vm, server, _) = Open();
        await vm.AppearAsync();
        var editor = vm.CreateImageEditor()!;
        Assert.False(await editor.SetFileAsync(null));
        Assert.Equal("That file is not an image.", editor.ChangeError);
        Assert.Empty(server.Sent("PUT", ImagePath));
    }

    [Fact]
    public async Task ARefusalStaysInTheDialogAndSaysWhy()
    {
        var (vm, server, _) = Open();
        server.On("PUT", ImagePath, _ => FakeServer.Refusal(400, "invalid", "That link is not an image."));
        await vm.AppearAsync();
        var editor = vm.CreateImageEditor()!;
        var reads = server.Sent("GET", $"{Base}/{{id}}").Count;
        Assert.False(await editor.SetLinkAsync("https://example.com/a.txt"));
        Assert.Equal(("That link is not an image.", true), (editor.ChangeError, editor.IsIdle));
        Assert.Equal(reads, server.Sent("GET", $"{Base}/{{id}}").Count);
    }

    [Fact]
    public async Task RemoveImageFromTheMenuOrTheDialogDeletesItAndShowsThePosterAgain()
    {
        var withImage = Playlist(7, "Weekend", extra: ",\"imageUrl\":\"/api/v2/x/image?v=1\",\"posterUrl\":\"/p\"");
        var (vm, server, _) = Open(withImage);
        server.Json("DELETE", ImagePath, "", 204);
        await vm.AppearAsync();
        Assert.Equal(("/api/v2/x/image?v=1", true), (vm.Artwork, vm.HasImage));
        var editor = vm.CreateImageEditor()!;
        Assert.True(editor.HasImage);

        server.Json("GET", $"{Base}/{{id}}", Playlist(7, "Weekend", extra: ",\"posterUrl\":\"/p\""));
        await vm.RemoveImageCommand.ExecuteAsync(null);
        Assert.Equal(("/p", false, null), (vm.Artwork, vm.HasImage, vm.ActionError));
        Assert.True(await editor.RemoveAsync());
        Assert.Equal(2, server.Sent("DELETE", ImagePath).Count);
    }
}
