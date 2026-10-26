namespace Cronotune.Domain.Entities;

public class Track
{
    public Guid Id { get; init; }

    public required string SpotifyId { get; init; }

    public long? DeezerId { get; set; }

    public required string Title { get; set; }

    public required string Artist { get; set; }

    public required int ReleaseYear { get; set; }

    public required YearSource YearSource { get; set; }

    public bool YearVerified { get; set; }

    public int DurationMs { get; set; }

    public float MatchConfidence { get; set; }

    public bool IsPlayable() => DeezerId is not null;
}
