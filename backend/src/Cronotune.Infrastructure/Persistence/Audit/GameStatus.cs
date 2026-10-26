namespace Cronotune.Infrastructure.Persistence.Audit;

// spec.md §4.3 game_sessions.status. Stored as text so a new member can't renumber rows.
public enum GameStatus
{
    Lobby,
    InProgress,
    Finished,
    Abandoned,
}
