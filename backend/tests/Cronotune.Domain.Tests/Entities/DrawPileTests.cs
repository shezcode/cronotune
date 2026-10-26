using Cronotune.Domain.Entities;
using Cronotune.Domain.Tests.TestData;

namespace Cronotune.Domain.Tests.Entities;

public class DrawPileTests
{
    private static List<Track> TracksFrom(int firstYear, int count) =>
        Enumerable.Range(firstYear, count).Select(Tracks.FromYear).ToList();

    private static List<Track> DrawAll(DrawPile pile)
    {
        var drawn = new List<Track>();
        while (pile.Count > 0)
        {
            drawn.Add(pile.Draw());
        }

        return drawn;
    }

    [Fact]
    public void Draw_HandsOutEveryTrackExactlyOnce()
    {
        var tracks = TracksFrom(1960, 20);
        var pile = new DrawPile(tracks, new Random(7));

        var drawn = DrawAll(pile);

        Assert.Equal(tracks.Select(track => track.Id).Order(), drawn.Select(track => track.Id).Order());
    }

    [Fact]
    public void NewPile_IsShuffled()
    {
        var tracks = TracksFrom(1960, 20);

        var drawn = DrawAll(new DrawPile(tracks, new Random(7)));

        Assert.NotEqual(tracks.Select(track => track.Id), drawn.Select(track => track.Id));
    }

    [Fact]
    public void NewPile_DoesNotReorderTheCallersList()
    {
        var tracks = TracksFrom(1960, 20);
        var original = tracks.Select(track => track.Id).ToList();

        _ = new DrawPile(tracks, new Random(7));

        Assert.Equal(original, tracks.Select(track => track.Id));
    }

    [Fact]
    public void Peek_ShowsTheNextDrawWithoutTakingIt()
    {
        var pile = new DrawPile(TracksFrom(1960, 2), new Random(7));

        var next = pile.Peek();

        Assert.Equal(2, pile.Count);
        Assert.Same(next, pile.Draw());
        Assert.Same(pile.Peek(), pile.Draw());
        Assert.Null(pile.Peek());
    }

    [Fact]
    public void Count_FallsByOnePerDraw()
    {
        var pile = new DrawPile(TracksFrom(1960, 3), new Random(7));

        pile.Draw();

        Assert.Equal(2, pile.Count);
    }

    [Fact]
    public void ReturnToBottom_IsDrawnAfterEveryOtherTrack()
    {
        var pile = new DrawPile(TracksFrom(1960, 5), new Random(7));
        var skipped = pile.Draw();

        pile.ReturnToBottom(skipped);

        var drawn = DrawAll(pile);
        Assert.Equal(5, drawn.Count);
        Assert.Same(skipped, drawn[^1]);
    }

    [Fact]
    public void Draw_FromAnEmptyPile_Throws()
    {
        var pile = new DrawPile([], new Random(7));

        Assert.Throws<InvalidOperationException>(() => pile.Draw());
    }
}
