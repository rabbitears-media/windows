using RabbitEars.Api.Models;
using RabbitEars.Core.Music;

namespace RabbitEars.Core.Tests.Music;

public class AudioQueueTests
{
    internal static MusicSong Song(string title, long durationMs = 200_000) => new()
    {
        Id = Guid.NewGuid(),
        AlbumId = Guid.NewGuid(),
        AlbumArtistId = Guid.NewGuid(),
        ArtistId = Guid.NewGuid(),
        AlbumTitle = "In Rainbows",
        ArtistName = "Radiohead",
        Title = title,
        DurationMs = durationMs,
    };

    private static readonly MusicSong[] Songs = [Song("A"), Song("B"), Song("C"), Song("D")];

    /// <summary>A shuffle that reverses, so a test can tell the order it makes.</summary>
    private static IEnumerable<QueueEntry> Reverse(IReadOnlyList<QueueEntry> entries) => entries.Reverse();

    private static string Titles(IEnumerable<QueueEntry> entries) => string.Concat(entries.Select(e => e.Song.Title));

    [Fact]
    public void StartsAtTheIndexAskedAndAtTheFirstForOneOutOfRange()
    {
        Assert.Equal("C", new AudioQueue(Songs, 2, "Album").Current?.Song.Title);
        Assert.Equal("A", new AudioQueue(Songs, 9, "Album").Current?.Song.Title);
        Assert.Null(new AudioQueue().Current);
    }

    [Fact]
    public void ShuffledItStartsWithTheShufflesFirstAndTurnedOffPutsEverySongBack()
    {
        var queue = new AudioQueue(Songs, 0, "Album", shuffled: true, order: Reverse);
        Assert.Equal("DCBA", Titles(queue.Entries));
        Assert.Equal(0, queue.Index);
        queue.Next(auto: false);
        queue.SetShuffle(false, Reverse);
        Assert.Equal("ABCD", Titles(queue.Entries));
        Assert.Equal("C", queue.Current?.Song.Title);
    }

    [Fact]
    public void ShuffleOnKeepsTheCurrentSongFirstAndShufflesTheRestIntoUpNext()
    {
        var queue = new AudioQueue(Songs, 1, "Album");
        queue.SetShuffle(true, Reverse);
        Assert.Equal("BDCA", Titles(queue.Entries));
        Assert.Equal("DCA", Titles(queue.UpNext));
    }

    [Fact]
    public void RepeatOneHoldsTheSongOnlyWhenItEndsOnItsOwn()
    {
        var queue = new AudioQueue(Songs, 1, "Album") { Repeat = RepeatMode.One };
        Assert.True(queue.Next(auto: true));
        Assert.Equal("B", queue.Current?.Song.Title);
        Assert.True(queue.Next(auto: false));
        Assert.Equal("C", queue.Current?.Song.Title);
    }

    [Fact]
    public void TheEndStopsUnlessTheQueueRepeats()
    {
        var queue = new AudioQueue(Songs, 3, "Album");
        Assert.False(queue.Next(auto: true));
        queue.Repeat = RepeatMode.All;
        Assert.True(queue.Next(auto: true));
        Assert.Equal("A", queue.Current?.Song.Title);
    }

    [Fact]
    public void PreviousWrapsToTheEndOnlyWhenTheQueueRepeats()
    {
        var queue = new AudioQueue(Songs, 0, "Album");
        queue.Previous();
        Assert.Equal(0, queue.Index);
        queue.Repeat = RepeatMode.All;
        queue.Previous();
        Assert.Equal("D", queue.Current?.Song.Title);
        queue.Previous();
        Assert.Equal("C", queue.Current?.Song.Title);
    }

    [Fact]
    public void UpNextEditsLeaveWhatHasPlayedAndThePlayingSongAlone()
    {
        var queue = new AudioQueue(Songs, 1, "Album");
        var a = queue.Entries[0].Id;
        var b = queue.Entries[1].Id;
        queue.Remove(a);
        queue.Remove(b);
        Assert.Equal("ABCD", Titles(queue.Entries));
        queue.Remove(queue.Entries[2].Id);
        Assert.Equal("ABD", Titles(queue.Entries));
        queue.ClearUpNext();
        Assert.Equal("AB", Titles(queue.Entries));
        Assert.Empty(queue.UpNext);
    }

    [Fact]
    public void AMoveInUpNextIsKeptWhenShuffleTurnsOff()
    {
        var queue = new AudioQueue(Songs, 0, "Album");
        queue.MoveUpNext(2, 0);
        Assert.Equal("ADBC", Titles(queue.Entries));
        queue.SetShuffle(true, Reverse);
        queue.SetShuffle(false, Reverse);
        Assert.Equal("ADBC", Titles(queue.Entries));
    }

    [Fact]
    public void AMoveOutsideUpNextChangesNothing()
    {
        var queue = new AudioQueue(Songs, 1, "Album");
        queue.MoveUpNext(2, 0);
        queue.MoveUpNext(0, 2);
        Assert.Equal("ABCD", Titles(queue.Entries));
    }

    [Fact]
    public void JumpPlaysAnEntryNowAndAnUnknownOneChangesNothing()
    {
        var queue = new AudioQueue(Songs, 0, "Album");
        Assert.True(queue.Jump(queue.Entries[2].Id));
        Assert.Equal("C", queue.Current?.Song.Title);
        Assert.False(queue.Jump(99));
        Assert.Equal("C", queue.Current?.Song.Title);
    }

    [Fact]
    public void SettleMakesAgainAShuffleMadeWhileTheSongStarted()
    {
        var queue = new AudioQueue(Songs, 0, "Album");
        var candidate = queue.Clone();
        candidate.Next(auto: false);
        queue.SetShuffle(true, Reverse);
        Assert.True(queue.Settle(candidate.Current!.Id, candidate, Reverse));
        Assert.Equal("B", queue.Current?.Song.Title);
        Assert.Equal("BCDA", Titles(queue.Entries));
    }

    [Fact]
    public void ASongQueuedTwiceIsTwoEntries()
    {
        var song = Song("A");
        var queue = new AudioQueue([song, song], 0, "Mix");
        Assert.NotEqual(queue.Entries[0].Id, queue.Entries[1].Id);
    }

    [Theory]
    [InlineData(RepeatMode.Off, RepeatMode.All)]
    [InlineData(RepeatMode.All, RepeatMode.One)]
    [InlineData(RepeatMode.One, RepeatMode.Off)]
    public void RepeatCycles(RepeatMode from, RepeatMode to) => Assert.Equal(to, from.Cycled());
}
