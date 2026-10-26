using Cronotune.Domain.ValueObjects;

namespace Cronotune.Domain.Entities;

public class Timeline
{
    private readonly List<Track> _cards = [];

    public IReadOnlyList<Track> Cards => _cards.AsReadOnly();

    public void AddCard(Track track)
    {
        var insertAt = _cards.FindLastIndex(card => card.ReleaseYear <= track.ReleaseYear) + 1;
        _cards.Insert(insertAt, track);
    }

    public IReadOnlyList<YearInterval> PlacementIntervals() =>
        Enumerable.Range(0, _cards.Count + 1)
            .Select(gap => new YearInterval(
                gap == 0 ? null : _cards[gap - 1].ReleaseYear,
                gap == _cards.Count ? null : _cards[gap].ReleaseYear))
            .ToList();
}
