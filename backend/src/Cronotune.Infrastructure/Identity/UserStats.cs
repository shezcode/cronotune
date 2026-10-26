namespace Cronotune.Infrastructure.Identity;

// spec.md §4.2 user_stats: registered players only, updated once per game at GameEnded (§3.3).
public class UserStats
{
    public Guid UserId { get; init; }

    public int GamesPlayed { get; set; }

    public int GamesWon { get; set; }

    public int CardsPlaced { get; set; }

    public int CardsCorrect { get; set; }

    public int TokensEarned { get; set; }
}
