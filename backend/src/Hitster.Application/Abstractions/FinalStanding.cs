namespace Hitster.Application.Abstractions;

// One player's line in the final standings (CONTEXT.md), persisted as a game_results row. PlayerId is the seat's
// game_players.id, not a user or guest id.
public sealed record FinalStanding(Guid PlayerId, int FinalRank, int CardsAtEnd, bool Won);
