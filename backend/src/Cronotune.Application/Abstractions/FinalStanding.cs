namespace Cronotune.Application.Abstractions;

// One player's line in the final standings (CONTEXT.md), persisted as a game_results row. PlayerId is the seat's
// game_players.id, not a user or guest id. Per-game counters update registered-user stats in the same transaction.
public sealed record FinalStanding(Guid PlayerId, int FinalRank, int CardsAtEnd, bool Won,
    int CardsPlaced = 0, int CardsCorrect = 0, int TokensEarned = 0);
