namespace Cronotune.Domain.Entities;

public class Deck
{
    public const int ActivationThresholdPercent = 95;

    public Guid Id { get; init; }

    public required string Name { get; set; }

    public Region Region { get; set; }

    public required string SourcePlaylistId { get; set; }

    public bool IsActive { get; set; }

    public static bool MeetsActivationThreshold(int verifiedCount, int totalCount) =>
        totalCount > 0 && verifiedCount * 100 >= totalCount * ActivationThresholdPercent;
}
