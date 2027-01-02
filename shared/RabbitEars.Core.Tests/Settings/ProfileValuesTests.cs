using RabbitEars.Api.Models;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Music;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using RabbitEars.Core.Settings;
using RabbitEars.Core.Tests.Music;
using RabbitEars.Core.YouTube;

namespace RabbitEars.Core.Tests.Settings;

/// <summary>What the device keeps for a profile through the screens' real keys: each server's profile has its own.</summary>
public class ProfileValuesTests
{
    private static readonly Guid Profile = Guid.Parse("01a2d45c-70be-7269-8fa1-7139b049beed");
    private static readonly Guid Other = Guid.Parse("01a2cbfa-61b6-774f-9e0a-6dc75db45d6e");

    private static SignedIn SignIn(IAppStore store, string host, Guid profile) =>
        new FakeServer().SignIn(new Me { ActiveProfileId = profile, Profiles = [new Account { Id = profile, Name = "Me", Kind = AccountKind.Adult }] }, store: store, endpoint: new ServerEndpoint(new Uri($"https://{host}")));

    private static (SignedIn A, SignedIn B, SignedIn OtherProfile) Three()
    {
        var store = new MemoryStore();
        return (SignIn(store, "a.example", Profile), SignIn(store, "b.example", Profile), SignIn(store, "a.example", Other));
    }

    [Fact]
    public void AValueIsKeptPerServerAndPerProfile()
    {
        var (a, b, other) = Three();
        new ProfileValues(a).Set("sort", "title");
        Assert.Equal("title", new ProfileValues(a).Get("sort"));
        Assert.Null(new ProfileValues(b).Get("sort"));
        Assert.Null(new ProfileValues(other).Get("sort"));
        Assert.Null(a.Store.Get("sort"));
    }

    [Fact]
    public void ALibrarysSortIsNotSharedAcrossServersOrProfiles()
    {
        var (a, b, other) = Three();
        var first = new LibraryViewModel(a, new LibraryRoute(LibraryKind.Movies));
        first.ChooseSortCommand.Execute(LibrarySort.Title);

        Assert.Equal(LibrarySort.Title, new LibraryViewModel(a, new LibraryRoute(LibraryKind.Movies)).Sort);
        Assert.Equal(LibrarySort.RecentlyAdded, new LibraryViewModel(b, new LibraryRoute(LibraryKind.Movies)).Sort);
        Assert.Equal(LibrarySort.RecentlyAdded, new LibraryViewModel(other, new LibraryRoute(LibraryKind.Movies)).Sort);
    }

    [Fact]
    public void AMusicListsSortAndTheMusicTabAreNotSharedAcrossServersOrProfiles()
    {
        var (a, b, other) = Three();
        var music = Music(a);
        music.Tab = MusicTab.Songs;
        var title = music.AlbumSort.Options.First(o => o.Title == "Title");
        music.AlbumSort.Choose(title);

        var again = Music(a);
        Assert.Equal(MusicTab.Songs, again.Tab);
        Assert.Equal(title, again.AlbumSort.Chosen);
        foreach (var elsewhere in new[] { Music(b), Music(other) })
        {
            Assert.Equal(MusicTab.Albums, elsewhere.Tab);
            Assert.NotEqual(title, elsewhere.AlbumSort.Chosen);
        }
    }

    [Fact]
    public void TheYouTubeTabAndItsSortAreNotSharedAcrossServersOrProfiles()
    {
        var (a, b, other) = Three();
        var youtube = new YouTubeViewModel(a, new YouTubeRoute()) { Tab = YouTubeTab.Channels };
        var title = youtube.VideoSort.Options.First(o => o.Title == "Title");
        youtube.VideoSort.Choose(title);

        var again = new YouTubeViewModel(a, new YouTubeRoute());
        Assert.Equal(YouTubeTab.Channels, again.Tab);
        Assert.Equal(title, again.VideoSort.Chosen);
        foreach (var elsewhere in new[] { b, other }.Select(s => new YouTubeViewModel(s, new YouTubeRoute())))
        {
            Assert.Equal(YouTubeTab.Videos, elsewhere.Tab);
            Assert.NotEqual(title, elsewhere.VideoSort.Chosen);
        }
    }

    private static MusicViewModel Music(SignedIn signedIn) =>
        new(signedIn, new MusicRoute(), new MusicPlayer(signedIn, new FakeAudio(), _ => Task.FromResult(new CapabilitySnapshot())));
}
