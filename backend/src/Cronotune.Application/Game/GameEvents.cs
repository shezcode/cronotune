using Cronotune.Domain.ValueObjects;
using Cronotune.Domain.Rules;

namespace Cronotune.Application.Game;

// What GameCoordinator reports, in order. The Api's GameEventBroadcaster turns each one into a SignalR send
// (spec.md §7.2); nothing here knows about SignalR, so the deadline scanner can raise the same events.
public abstract record GameEvent(Audience Audience);

// Delivers events to clients. GameCoordinator calls it while holding the room's lock, so delivery order is the order
// the changes were made. callerConnectionId is the connection whose call produced them; null when no client did.
public interface IGameEventPublisher
{
    Task PublishAsync(RoomCode? roomCode, string? callerConnectionId, IReadOnlyList<GameEvent> events);
}

public enum AudienceKind
{
    // Every connection attached to the room.
    Room,

    // The connection whose call produced the event.
    Caller,

    // One named connection, such as the one a seat takeover evicted.
    Connection,
}

public sealed record Audience(AudienceKind Kind, string? ConnectionId = null)
{
    public static Audience Room { get; } = new(AudienceKind.Room);

    public static Audience Caller { get; } = new(AudienceKind.Caller);

    public static Audience Connection(string connectionId) => new(AudienceKind.Connection, connectionId);
}

// A seat as clients see it, copied under the lock so the broadcaster never reads live state.
public sealed record SeatSnapshot(
    Guid PlayerId, string DisplayName, int TurnOrder, bool IsConnected, bool IsReady, bool IsBot = false);

// A revealed card. Starting cards are dealt face up; a round's track becomes one only at RoundResolved (spec.md §7.2).
public sealed record CardFace(string Title, string Artist, int ReleaseYear);

public sealed record StartingCard(Guid PlayerId, CardFace Card);

public sealed record PlayerJoined(Guid PlayerId, string DisplayName, int TurnOrder) : GameEvent(Audience.Room);

public sealed record PlayerLeft(Guid PlayerId) : GameEvent(Audience.Room);

public sealed record RoomClosed() : GameEvent(Audience.Room);

public sealed record PlayerConnectionChanged(Guid PlayerId, bool IsConnected) : GameEvent(Audience.Room);

public sealed record PlayerNameChanged(Guid PlayerId, string DisplayName) : GameEvent(Audience.Room);

public sealed record PlayerReadyChanged(Guid PlayerId, bool Ready) : GameEvent(Audience.Room);

// PlayerId is null when the host's seat left the lobby: the room has no host until the creator joins again.
public sealed record HostChanged(Guid? PlayerId) : GameEvent(Audience.Room);

public sealed record AudioModeChanged(AudioMode Mode) : GameEvent(Audience.Room);

public sealed record DeckChanged(Guid DeckId) : GameEvent(Audience.Room);

public sealed record TurnDurationChanged(int Seconds) : GameEvent(Audience.Room);

public sealed record TargetCardsChanged(int TargetCards) : GameEvent(Audience.Room);

public sealed record GameStarted(
    IReadOnlyList<SeatSnapshot> Players,
    IReadOnlyList<Guid> TurnOrder,
    Guid? HostPlayerId,
    IReadOnlyList<StartingCard> StartingCards) : GameEvent(Audience.Room);

// spec.md §7.2. Nothing about the turn's track: RoundResolved is the first event that may carry it.
public sealed record TurnStarted(Guid RoundId, Guid ActivePlayerId, int RoundNumber, DateTimeOffset DeadlineUtc)
    : GameEvent(Audience.Room);

// Only the opaque credential crosses the wire; preview URL and track identity stay on the server.
public sealed record AudioReady(Guid AudioToken) : GameEvent(Audience.Room);

// The turn's deadline moved without a new turn starting: a skip restarts it at the full turn duration. Skipped is
// server-only (the broadcaster doesn't send it), for the skip counter.
public sealed record DeadlineChanged(DateTimeOffset DeadlineUtc, bool Skipped = false) : GameEvent(Audience.Room);

// CONTEXT.md "Pause": the Host stopped the clock. PausedAtUtc lets every client show how long it has been paused.
public sealed record GamePaused(DateTimeOffset PausedAtUtc) : GameEvent(Audience.Room);

// CONTEXT.md "Resume". Mid-turn it is followed by the turn's fresh AudioReady and its DeadlineChanged.
public sealed record GameResumed() : GameEvent(Audience.Room);

public sealed record PlacementLocked(Guid PlayerId, int? LowerBoundYear, int? UpperBoundYear) : GameEvent(Audience.Room);

// ByDeadline is server-only: the turn's deadline placed for the active player.
public sealed record RoundResolved(
    Guid RoundId, CardFace Track, PlacementOutcome Outcome, Guid? AwardedToPlayerId, bool TokenAwarded,
    bool ByDeadline = false)
    : GameEvent(Audience.Room);

public sealed record TimelineChanged(Guid PlayerId, IReadOnlyList<CardFace> Cards) : GameEvent(Audience.Room);

public sealed record TokensChanged(Guid PlayerId, int Tokens) : GameEvent(Audience.Room);

public sealed record PlayerTimeline(Guid PlayerId, IReadOnlyList<CardFace> Cards);

// DeadlineUtc is null while the game is paused: the turn's clock is stopped.
public sealed record CurrentRoundSnapshot(Guid ActivePlayerId, int RoundNumber, DateTimeOffset? DeadlineUtc);

// Rebuilds the returning caller's board or lobby from public state; never includes the mystery track.
public sealed record GameState(
    IReadOnlyList<SeatSnapshot> Players,
    IReadOnlyList<Guid> TurnOrder,
    Guid? HostPlayerId,
    IReadOnlyDictionary<Guid, int> Tokens,
    IReadOnlyList<PlayerTimeline> Timelines,
    CurrentRoundSnapshot? CurrentRound,
    Guid? AudioToken,
    AudioMode AudioMode,
    Guid DeckId,
    int TurnDurationSeconds,
    int TargetCards,
    DateTimeOffset? PausedAtUtc,
    bool IsSolo = false) : GameEvent(Audience.Caller);

// A seat's place at the end of a game, most cards first.
public sealed record PlayerStanding(Guid PlayerId, int Cards, int FinalRank);

// Abandoned is server-only; clients tell an abandoned game by its empty standings.
public sealed record GameEnded(Guid? WinnerId, IReadOnlyList<PlayerStanding> FinalStandings, bool Abandoned = false)
    : GameEvent(Audience.Room);

// The game is over and the room is a lobby again, with a fresh seat for each player still on the results. Clients
// learn their new seat by joining again over REST (idempotent on identity), then JoinRoom.
public sealed record ReturnedToLobby() : GameEvent(Audience.Room);

// Sent to the caller unless Audience says otherwise. Codes are GameErrorCodes.
public sealed record GameError(string Code, string Message) : GameEvent(Audience.Caller);

// spec.md §7.2. A client shows the message; only SeatTakenOver changes what it does (it must not reconnect). RoomFull
// is not here: REST join answers a full room with 409 and the hub never seats anyone.
public static class GameErrorCodes
{
    public const string InvalidDisplayName = "InvalidDisplayName";
    public const string SkipNotAllowed = nameof(SkipNotAllowed);
    public const string PlacementNotAllowed = nameof(PlacementNotAllowed);
    public const string InvalidPlacement = nameof(InvalidPlacement);
    public const string InvalidGuess = nameof(InvalidGuess);
    public const string GuessNotAllowed = nameof(GuessNotAllowed);
    public const string GuessAlreadySubmitted = nameof(GuessAlreadySubmitted);
    public const string NotYourTurn = nameof(NotYourTurn);
    public const string NotHost = nameof(NotHost);
    public const string NotEnoughPlayers = nameof(NotEnoughPlayers);
    public const string PlayersNotReady = nameof(PlayersNotReady);
    public const string NoSuchSeat = nameof(NoSuchSeat);
    public const string GameAlreadyStarted = nameof(GameAlreadyStarted);
    public const string SeatTakenOver = nameof(SeatTakenOver);
    public const string StartFailed = nameof(StartFailed);
    public const string DeckTooSmall = nameof(DeckTooSmall);
    public const string GameNotOver = nameof(GameNotOver);
    public const string ReturnToLobbyFailed = nameof(ReturnToLobbyFailed);
    public const string InvalidAudioMode = nameof(InvalidAudioMode);
    public const string InvalidDeck = nameof(InvalidDeck);
    public const string InvalidTurnDuration = nameof(InvalidTurnDuration);
    public const string InvalidTargetCards = nameof(InvalidTargetCards);
    public const string GamePaused = nameof(GamePaused);
    public const string NotPaused = nameof(NotPaused);
    public const string PauseNotAllowed = nameof(PauseNotAllowed);
    // REST join's 409 body when someone but its creator tries to join a Solo game's room.
    public const string SoloGame = nameof(SoloGame);
}
