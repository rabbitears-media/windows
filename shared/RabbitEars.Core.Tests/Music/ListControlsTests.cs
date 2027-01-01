using RabbitEars.Api.Models;
using RabbitEars.Core.Music;
using static RabbitEars.Core.Tests.Music.MusicRig;

namespace RabbitEars.Core.Tests.Music;

public class ListControlsTests
{
    private static readonly SortOption[] Options = [new("Title", MusicAlbumSort.Title), new("Year", MusicAlbumSort.Year)];

    [Fact]
    public void ASortReversesByChoosingItAgainOrByTheToggleAndNeverWithoutAChange()
    {
        var sort = new ListSort(new MusicRig().SignedIn, null, Options);
        var changes = 0;
        sort.Changed += () => changes++;

        sort.SetReversed(false);
        Assert.Equal(0, changes);
        sort.Choose(Options[1]);
        Assert.Equal((Options[1], false, 1), (sort.Chosen, sort.Reversed, changes));
        sort.Choose(Options[1]);
        Assert.Equal((true, 2), (sort.Reversed, changes));
        sort.Choose(Options[1]);
        Assert.Equal((false, 3), (sort.Reversed, changes));
        sort.SetReversed(true);
        Assert.Equal((true, 4), (sort.Reversed, changes));
        sort.Choose(Options[0]);
        Assert.Equal((Options[0], false), (sort.Chosen, sort.Reversed));
        Assert.Equal("Sort: Title", sort.Label);
        sort.Choose(Options[1]);
        Assert.Equal("Sort: Year", sort.Label);
    }

    [Fact]
    public void FiltersCountLabelClearAndLastForTheProfileUntilTheAppQuits()
    {
        var rig = new MusicRig();
        var filters = new ListFilters(rig.SignedIn, "albums", true, true, "Genre");
        var changes = 0;
        filters.Changed += () => changes++;
        Assert.Equal(("Filter", 0, false), (filters.Label, filters.Count, filters.IsOn));

        filters.Unwatched = true;
        filters.Favorites = true;
        Assert.Equal(("Filter (2)", 2, 2), (filters.Label, filters.Count, changes));

        var again = new ListFilters(rig.SignedIn, "albums", true, true, "Genre");
        Assert.Equal((true, true), (again.Unwatched, again.Favorites));
        Assert.Equal("Filter", new ListFilters(rig.SignedIn, "songs", true, true, "Genre").Label);

        filters.ClearCommand.Execute(null);
        Assert.Equal(("Filter", 3), (filters.Label, changes));
        Assert.False(new ListFilters(rig.SignedIn, "albums", true, true, "Genre").IsOn);
    }

    [Fact]
    public void AKeptPickIsPickedAgainOnceItsChoicesArrive()
    {
        var rig = new MusicRig();
        var filters = new ListFilters(rig.SignedIn, "albums", false, true, "Genre");
        var rock = new ListChoice(Id(800), "Rock");
        filters.Offer([rock]);
        filters.Picked = rock;

        var again = new ListFilters(rig.SignedIn, "albums", false, true, "Genre");
        Assert.Null(again.Picked.Id);
        again.Offer([rock]);
        Assert.Equal(rock, again.Picked);
        Assert.Equal("Genre: Rock", again.PickLabel);
    }
}
