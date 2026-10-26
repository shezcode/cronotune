namespace Cronotune.Domain.Entities;

// A game's shuffled queue of the deck's playable tracks (CONTEXT.md "Draw pile"). Starting cards and every round's
// track come from it, so no track appears twice; a skipped track goes to the bottom (spec.md §7.3).
public class DrawPile
{
    private readonly Queue<Track> _tracks;

    public DrawPile(IEnumerable<Track> tracks, Random random)
    {
        var shuffled = tracks.ToArray();
        random.Shuffle(shuffled);
        _tracks = new Queue<Track>(shuffled);
    }

    public int Count => _tracks.Count;

    // StartGame refuses a deck too small to start (DeckTooSmall), so running dry is a bug, not a game outcome.
    public Track Draw() =>
        _tracks.TryDequeue(out var track) ? track : throw new InvalidOperationException("The draw pile is empty.");

    // The track the next Draw returns, or null once the pile is empty.
    public Track? Peek() => _tracks.TryPeek(out var track) ? track : null;

    public void ReturnToBottom(Track track) => _tracks.Enqueue(track);

    // Top first. A copy, for the dev-mode inspector only: nothing in play may look past Peek.
    public IReadOnlyList<Track> Snapshot() => [.. _tracks];
}
