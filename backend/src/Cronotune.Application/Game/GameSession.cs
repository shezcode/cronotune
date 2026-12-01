using System.Diagnostics.CodeAnalysis;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;

namespace Cronotune.Application.Game;

// Live room state. The database row is audit metadata, not the authority (spec.md §7.4).
public sealed class GameSession
{
    // spec.md §6 Rooms: a room is full at 8 players.
    public const int MaxPlayers = 8;

    private readonly List<GamePlayer> _players = [];

    // Each attached seat's one live connection (spec.md §7.1 JoinRoom). Seats absent here are disconnected.
    private readonly Dictionary<Guid, string> _connections = [];

    // Only seats which have never reached the hub; attachment removes their entry permanently.
    private readonly Dictionary<Guid, DateTimeOffset> _unattachedSince = [];

    private readonly Dictionary<Guid, DateTimeOffset> _disconnectedSince = [];

    private volatile bool _isRemoved;

    private long _lastActivityUtcTicks;

    private long _phaseDeadlineUtcTicks = NoDeadline;

    private const long NoDeadline = long.MinValue;

    // Serialises every read and write of the seat list and round state; taken only through
    // GameSessionRegistry.WithSessionAsync.
    internal SemaphoreSlim Gate { get; } = new(1, 1);

    // The audit row of the room's current game; a return to the lobby opens the next game under a new one.
    public Guid Id { get; private set; } = Guid.NewGuid();

    public required RoomCode RoomCode { get; init; }

    // Chosen by the host in the lobby; the game draws from it, and a return to the lobby keeps it for the next game.
    public required Guid DeckId { get; set; }

    // The Target cards the host may choose from in the lobby. POST /rooms is looser (2–20), so a room can start on any.
    public static readonly IReadOnlyList<int> TargetCardsPresets = [5, 10, 15, 20];

    // Chosen by the host in the lobby (one of TargetCardsPresets); a return to the lobby keeps it for the next game.
    public required int TargetCards { get; set; }

    // Chosen by the host in the lobby; a return to the lobby keeps it for the next game.
    public AudioMode AudioMode { get; set; } = AudioMode.AllDevices;

    // spec.md §2.4: the Turn duration the host may choose from in the lobby.
    public static readonly IReadOnlyList<int> TurnDurationPresets = [30, 45, 60, 90];

    // Chosen by the host in the lobby (one of TurnDurationPresets); a return to the lobby keeps it for the next game.
    public int TurnDurationSeconds { get; set; } = 45;

    public TimeSpan TurnDuration => TimeSpan.FromSeconds(TurnDurationSeconds);

    public GamePhase Phase { get; set; } = GamePhase.Lobby;

    // Set by the registry when the room is dropped; work that waited for the lock checks it before running.
    public bool IsRemoved
    {
        get => _isRemoved;
        internal set => _isRemoved = value;
    }

    // When the registry last added the room or ran work under its lock, or when its game ended. Lobby idle expiry and
    // the eviction of a room whose game is over read it (step 6.4) without the lock, so it is held as one 64-bit
    // value: a DateTimeOffset is 16 bytes and a read could tear.
    public DateTimeOffset LastActivityAt
    {
        get => new(Volatile.Read(ref _lastActivityUtcTicks), TimeSpan.Zero);
        internal set => Volatile.Write(ref _lastActivityUtcTicks, value.UtcTicks);
    }

    // When the current phase times out; null while there is nothing to time (Lobby, Ended). One deadline per
    // session gives the scanner one rule (spec.md §7.5). The scanner reads it without the lock, so like
    // LastActivityAt it is held as one 64-bit value.
    public DateTimeOffset? PhaseDeadline
    {
        get => Volatile.Read(ref _phaseDeadlineUtcTicks) is var ticks and not NoDeadline
            ? new DateTimeOffset(ticks, TimeSpan.Zero)
            : null;
        set => Volatile.Write(ref _phaseDeadlineUtcTicks, value?.UtcTicks ?? NoDeadline);
    }

    // The time PhaseDeadline had left when the last connected seat went (CONTEXT.md "Empty game"). While it is set
    // PhaseDeadline is null, so the scanner neither starts nor places a turn; seat grace clocks keep running. A paused
    // game never holds its clock this way: PhaseDeadline is already null, and only Resume sets it going again.
    public TimeSpan? EmptyGameTimeLeft { get; private set; }

    // A game nobody is connected to stands still. Call under the room's lock, after detaching the last seat.
    public void HoldClockWhileEmpty(DateTimeOffset now)
    {
        if (EmptyGameTimeLeft is not null || PhaseDeadline is not { } deadline)
        {
            return;
        }

        EmptyGameTimeLeft = deadline > now ? deadline - now : TimeSpan.Zero;
        PhaseDeadline = null;
    }

    // The first seat back restarts the clock with the time that was left, but a turn gets at least
    // RoundStateMachine.ShortestTurnTimeLeft so the returning player isn't met by an at-once placement. Returns
    // whether the game was empty. Call under the room's lock.
    public bool RestartClockAfterEmpty(DateTimeOffset now)
    {
        if (EmptyGameTimeLeft is not { } left)
        {
            return false;
        }

        if (Phase is GamePhase.AwaitingPlacement && left < RoundStateMachine.ShortestTurnTimeLeft)
        {
            left = RoundStateMachine.ShortestTurnTimeLeft;
        }

        PhaseDeadline = now + left;
        EmptyGameTimeLeft = null;
        return true;
    }

    // When the Host paused the game (CONTEXT.md "Pause"); null when it isn't paused. While paused PhaseDeadline is
    // null, so the scanner neither starts nor places a turn.
    public DateTimeOffset? PausedAt { get; private set; }

    public bool IsPaused => PausedAt is not null;

    // Between turns or during one: the phases a Pause can stop.
    public bool IsInProgress => Phase is GamePhase.BetweenTurns or GamePhase.AwaitingPlacement;

    // The time a paused turn had left; Resume gives it back.
    private TimeSpan _pausedTurnTimeLeft;

    // Call under the room's lock, between turns or during one, when the game isn't already paused.
    public void Pause(DateTimeOffset now)
    {
        _pausedTurnTimeLeft = PhaseDeadline is { } deadline && deadline > now ? deadline - now : TimeSpan.Zero;
        PausedAt = now;
        PhaseDeadline = null;
    }

    // CONTEXT.md "Resume": a turn gets back the time it had left, but at least RoundStateMachine.ShortestTurnTimeLeft;
    // between turns the full gap restarts. Every seat still disconnected starts a fresh grace window. Returns the new
    // deadline. Call under the room's lock, when paused.
    public DateTimeOffset Resume(DateTimeOffset now)
    {
        foreach (var seatId in _disconnectedSince.Keys.ToList())
        {
            _disconnectedSince[seatId] = now;
        }

        var deadline = Phase is GamePhase.AwaitingPlacement
            ? now + (_pausedTurnTimeLeft < RoundStateMachine.ShortestTurnTimeLeft
                ? RoundStateMachine.ShortestTurnTimeLeft
                : _pausedTurnTimeLeft)
            : now + RoundStateMachine.BetweenTurnsPause;
        PausedAt = null;
        PhaseDeadline = deadline;
        return deadline;
    }

    // The game's shuffled tracks, built at StartGame; null in the lobby.
    public DrawPile? DrawPile { get; set; }

    // The current round (CONTEXT.md). A skip keeps all three; null/0 until the first turn starts.
    public Guid? RoundId { get; set; }

    public int RoundNumber { get; set; }

    // The seat whose turn it is.
    public Guid? ActivePlayerId { get; set; }

    // Retains the turn cursor after grace expiry removes the last active seat.
    public int? LastActiveTurnOrder { get; set; }

    // Kept until the audit write and publication succeed, so the scanner can retry a failed completion.
    public IReadOnlyList<GameEvent>? PendingCompletion { get; set; }

    public bool ResultsSaved { get; set; }

    // The mystery track. Its identity must NEVER reach a client before RoundResolved (spec.md §7.4, §9).
    private Track? _currentTrack;

    public Track? CurrentTrack
    {
        get => _currentTrack;
        set
        {
            _currentTrack = value;
            CurrentAudioToken = null;
            HasGuessedCurrentTrack = false;
            CorrectGuessForCurrentTrack = false;
        }
    }

    // The shared opaque credential for CurrentTrack; replacing or resolving that track clears it.
    public Guid? CurrentAudioToken { get; set; }

    // Reset only when a turn begins; changing CurrentTrack must not permit another skip.
    public bool HasSkippedThisTurn { get; set; }

    // The gap the active player last picked without confirming; the deadline places the card there. Reset only when
    // a turn begins: the pick is on the timeline, which a skip does not change, so it outlives a skip.
    public YearInterval? PendingPlacement { get; set; }

    // When the Bot places during its Turn; null on a person's Turn. Only read while the Turn clock runs.
    public DateTimeOffset? BotMoveAt { get; set; }

    public bool HasGuessedCurrentTrack { get; set; }

    // The pending award: whether the guess on CurrentTrack was right. The token is granted, cap permitting, only when
    // the round resolves, so a skip (which replaces the track) forfeits it. Never published before RoundResolved.
    public bool CorrectGuessForCurrentTrack { get; set; }

    // Set by placement resolution. Guesses are accepted only before the placement locks.
    public bool PlacementLocked { get; set; }

    // The identity that created the room. It is the host once it has a seat (CONTEXT.md).
    public required Guid CreatorIdentityId { get; init; }

    // CONTEXT.md "Solo game": closed to all but its creator, who plays the Bot seated after them.
    public bool IsSolo { get; init; }

    // The Bot's fixed name; clients show their own translation of it.
    public const string BotDisplayName = "Cronobot";

    // The host's seat id, or null until the creator joins. It passes to a connected seat when the host leaves or disconnects (spec.md §7.6).
    public Guid? HostSeatId { get; private set; }

    // A copy, so a caller can enumerate while the seat list changes. Call under the room's lock.
    public IReadOnlyList<GamePlayer> Players => [.. _players];

    // Lobby seating (spec.md §6 Rooms): idempotent on the caller's identity, so a second call returns the same seat,
    // whatever the phase. A new identity is refused once the room is full or has left the lobby (there is no spectator
    // mode, §7.6). Turn order is the join order. Call under the room's lock.
    public bool TrySeat(
        Guid identityId, bool isGuest, string displayName, [NotNullWhen(true)] out GamePlayer? seat)
    {
        var existing = FindSeatOf(identityId);
        if (existing is not null)
        {
            seat = existing;
            return true;
        }

        if (Phase != GamePhase.Lobby || _players.Count >= MaxPlayers || (IsSolo && identityId != CreatorIdentityId))
        {
            seat = null;
            return false;
        }

        seat = new GamePlayer(userId: isGuest ? null : identityId, guestId: isGuest ? identityId : null)
        {
            DisplayName = displayName,
            TurnOrder = NextTurnOrder(),
            // Seated over REST; the seat connects when its owner attaches over the hub (spec.md §6 Rooms).
            IsConnected = false,
        };
        // Only while the room has no host: once the role has passed to someone else the creator does not take it back.
        if (identityId == CreatorIdentityId && HostSeatId is null)
        {
            AssignHost(seat);
        }

        _players.Add(seat);
        // REST join runs under WithSessionAsync, which stamps LastActivityAt from the injected clock.
        _unattachedSince[seat.Id] = LastActivityAt;
        // Seated after the person, so turn order gives them the first Turn.
        if (IsSolo && !_players.Any(player => player.IsBot))
        {
            SeatBot();
        }
        return true;
    }

    // One past the highest, not the count, so a seat that left never leaves a duplicate behind.
    private int NextTurnOrder() => _players.Count == 0 ? 0 : _players.Max(player => player.TurnOrder) + 1;

    // ADR-0012: owned by an identity no client can present, ready from the start, and never on a seat-expiry clock
    // since it never attaches.
    private void SeatBot() => _players.Add(new GamePlayer(userId: null, guestId: Guid.NewGuid())
    {
        DisplayName = BotDisplayName,
        TurnOrder = NextTurnOrder(),
        IsConnected = false,
        IsReady = true,
        IsBot = true,
    });

    // The host is ready from the moment they hold the role (spec.md §7.1). Call under the room's lock.
    public void AssignHost(GamePlayer seat)
    {
        HostSeatId = seat.Id;
        seat.IsReady = true;
    }

    // Lobby cleanup only. Call under the room's lock, like Players.
    public IReadOnlyList<GamePlayer> ExpiredUnattachedSeats(DateTimeOffset now) =>
        [.. _players.Where(seat => _unattachedSince.TryGetValue(seat.Id, out var seatedAt)
            && DeadlineDecision.UnattachedSeatExpired(seatedAt, now))];

    // Call under the room's lock.
    public GamePlayer? FindSeat(Guid seatId) => _players.FirstOrDefault(player => player.Id == seatId);

    // Call under the room's lock.
    public GamePlayer? FindSeatOf(Guid identityId) => _players.FirstOrDefault(player => player.IdentityId == identityId);

    // Makes connectionId the seat's one live connection and marks the seat connected. Returns the connection it
    // replaced, or null if there was none or it was the same one. Call under the room's lock.
    public string? Attach(GamePlayer seat, string connectionId)
    {
        _connections.TryGetValue(seat.Id, out var previous);
        _connections[seat.Id] = connectionId;
        _unattachedSince.Remove(seat.Id);
        _disconnectedSince.Remove(seat.Id);
        seat.IsConnected = true;
        return previous == connectionId ? null : previous;
    }

    // Whether connectionId is the seat's current connection, so a replaced one can't act for it or disconnect it.
    // Call under the room's lock.
    public bool IsAttached(Guid seatId, string connectionId) =>
        _connections.TryGetValue(seatId, out var current) && current == connectionId;

    // Call under the room's lock.
    public void Detach(GamePlayer seat)
    {
        _connections.Remove(seat.Id);
        seat.IsConnected = false;
    }

    // Reconnect grace clocks, in the lobby as in a game; read only under the room lock by the shared deadline scanner.
    public void StartReconnectGrace(GamePlayer seat, DateTimeOffset now) =>
        _disconnectedSince.TryAdd(seat.Id, now);

    // A Pause holds every seat however long it lasts (CONTEXT.md "Pause"), so none expires while paused.
    public IReadOnlyList<GamePlayer> ExpiredDisconnectedSeats(DateTimeOffset now) =>
        IsPaused ? [] : [.. _players.Where(seat => !seat.IsConnected
            && _disconnectedSince.TryGetValue(seat.Id, out var disconnectedAt)
            && now - disconnectedAt >= DeadlineDecision.ReconnectGraceWindow)];

    // A seat leaves for good (spec.md §7.6). The host's seat leaving leaves the room without a host until
    // the creator is seated again. Call under the room's lock.
    public void RemoveSeat(GamePlayer seat)
    {
        _players.Remove(seat);
        _disconnectedSince.Remove(seat.Id);
        _unattachedSince.Remove(seat.Id);
        _connections.Remove(seat.Id);
        if (HostSeatId == seat.Id)
        {
            HostSeatId = null;
        }
    }

    // After a game is over, the room becomes a fresh lobby for the next one under sessionId (CONTEXT.md "Lobby").
    // Seats still connected are seated again, in the same turn order but under new ids, since game_players rows are
    // keyed by seat; seats already gone stay behind. Each new seat waits, unattached, for its owner to join it like
    // any REST-seated one, and host keeps the role. Call under the room's lock.
    public void ReturnToLobby(Guid sessionId, GamePlayer host)
    {
        var staying = _players.Where(player => player.IsConnected).OrderBy(player => player.TurnOrder).ToList();
        _players.Clear();
        _connections.Clear();
        _unattachedSince.Clear();
        _disconnectedSince.Clear();
        HostSeatId = null;
        foreach (var previous in staying)
        {
            var seat = new GamePlayer(previous.UserId, previous.GuestId)
            {
                DisplayName = previous.DisplayName,
                TurnOrder = previous.TurnOrder,
                IsConnected = false,
            };
            if (previous == host)
            {
                AssignHost(seat);
            }

            _players.Add(seat);
            _unattachedSince[seat.Id] = LastActivityAt;
        }
        // The Bot never connects, so it isn't among those staying; a Solo room seats a fresh one to play again.
        if (IsSolo)
        {
            SeatBot();
        }

        Id = sessionId;
        Phase = GamePhase.Lobby;
        PhaseDeadline = null;
        EmptyGameTimeLeft = null;
        PausedAt = null;
        DrawPile = null;
        CurrentTrack = null;
        RoundId = null;
        RoundNumber = 0;
        ActivePlayerId = null;
        LastActiveTurnOrder = null;
        HasSkippedThisTurn = false;
        PendingPlacement = null;
        PlacementLocked = false;
        PendingCompletion = null;
        ResultsSaved = false;
    }
}
