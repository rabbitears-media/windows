using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Playback;

/// <summary>A chapter strip card: the frame after the chapter's start, its label, and its start time, which reads "10:00 · Playing" on the chapter at the playhead.</summary>
public sealed partial class ChapterCard(ChapterRow row, Uri? frame) : ObservableObject
{
    public ChapterRow Row => row;

    public Uri? Frame => frame;

    public string Label => row.Label;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Time))]
    public partial bool Playing { get; internal set; }

    public string Time => TimeText.Clock(row.Start) + (Playing ? " · Playing" : "");

    // The container's screen-reader name comes from ToString.
    public override string ToString() => Words.List([Label, Time]);
}

/// <summary>
/// The TV players' chapter strip, one card a chapter: focus starts on the chapter at the playhead,
/// or the first before it, and picking a card plays from that chapter's start.
/// </summary>
public sealed class ChapterStrip(PlayerViewModel player)
{
    public ObservableCollection<ChapterCard> Cards { get; } = [];

    /// <summary>Fills the cards afresh; the index of the card focus starts on.</summary>
    public int Open()
    {
        Cards.Clear();
        foreach (var row in player.ChapterRows) Cards.Add(new ChapterCard(row, player.PreviewFrameAfter(row.Start)));
        return Math.Max(0, Follow());
    }

    /// <summary>Marks the chapter at the playhead Playing; its index, or -1 before the first.</summary>
    public int Follow()
    {
        var ms = (long)(player.Position * 1000);
        var at = -1;
        for (var i = 0; i < Cards.Count; i++)
            if (Cards[i].Row.StartMs <= ms) at = i;
        for (var i = 0; i < Cards.Count; i++) Cards[i].Playing = i == at;
        return at;
    }

    public void Pick(ChapterCard card)
    {
        player.Seek(card.Row.Start);
        player.Play();
    }
}
