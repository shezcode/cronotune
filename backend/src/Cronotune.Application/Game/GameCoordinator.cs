using Cronotune.Application.Abstractions;
using Cronotune.Domain.Entities;
using Cronotune.Domain.Rules;
using Cronotune.Domain.ValueObjects;
using Microsoft.Extensions.Logging;

namespace Cronotune.Application.Game;

// The room's state transitions (spec.md §7.1). Each call takes the room's lock, changes the GameSession, publishes
// the events it produced and returns them, in order. Publishing happens before the lock is released, so clients see
// events in the order the changes were made, even when two callers race. Framework-free: the hub, the deadline
// scanner (step 6.4) and the disconnect handling of chunk 9 all come through here.
public sealed class GameCoordinator(
    GameSessionRegistry sessions,
    IDeckRepository decks,
    IGameSessionRepository storedSessions,
    IGameResultRepository results,
    IGameEventPublisher publisher,
    IAudioTokenIssuer audio,
    TimeProvider time,
    ILogger<GameCoordinator> logger,
    DevModeSettings? devMode = null,
    Random? random = null)
{
    public const int MinimumPlayers = 2;

    // spec.md §7.3: a deck needs a starting card per player plus this many tracks to play.
    public const int MinimumTracksBeyondStartingCards = 10;

    private static readonly IReadOnlyList<GameEvent> NoEvents = [];

    private static readonly GameError NoSuchRoom = new(GameErrorCodes.NoSuchSeat, "There is no such room.");

    private static readonly GameError TakenOver = new(GameErrorCodes.SeatTakenOver, "This seat was opened somewhere else.");

    private static readonly GameError AlreadyStarted = new(GameErrorCodes.GameAlreadyStarted, "The game has already started.");

    private static readonly GameError Paused = new(GameErrorCodes.GamePaused, "The host has paused the game.");

    private readonly RoundStateMachine _rounds = new(time);

    private readonly Random _random = random ?? Random.Shared;

    // Attaches the caller's connection to the seat REST join gave their identity. A seat already attached elsewhere
    // is taken over: the old connection is told SeatTakenOver and can no longer act for it.
    public async Task<JoinRoomResult> JoinRoomAsync(
        RoomCode roomCode, Guid identityId, string connectionId, CancellationToken cancellationToken = default)
    {
        var result = await sessions.WithSessionAsync(roomCode, async session =>
        {
            var seat = session.FindSeatOf(identityId);
            if (seat is null)
            {
                return new JoinRoomResult(null, null, await PublishAsync(roomCode, connectionId,
                    [new GameError(GameErrorCodes.NoSuchSeat, "Join the room before connecting to it.")]));
            }

            var wasConnected = seat.IsConnected;
            var replaced = session.Attach(seat, connectionId);
            // The Audio token may have expired while the game stood still, so the turn's track gets a fresh one.
            if (session.RestartClockAfterEmpty(time.GetUtcNow()) && session.Phase == GamePhase.AwaitingPlacement
                && session.CurrentTrack is not null)
            {
                session.CurrentAudioToken = await audio.IssueAsync(session.CurrentTrack.DeezerId, session.RoundId!.Value,
                    session.Id, cancellationToken);
                ScheduleBotMove(session);
            }
            List<GameEvent> events = [];
            if (session.Phase == GamePhase.Lobby)
            {
                events.Add(new PlayerJoined(seat.Id, seat.DisplayName, seat.TurnOrder));
            }
            if (!wasConnected)
            {
                events.Add(new PlayerConnectionChanged(seat.Id, true));
            }

            if (replaced is not null)
            {
                events.Add(TakenOver with { Audience = Audience.Connection(replaced) });
            }

            // A disconnected Lobby host keeps the role through the grace window; an empty Lobby role is restored
            // when a Seat attaches. During a game, an absent host is replaced on the first connection.
            if (session.Phase == GamePhase.Lobby
                ? session.HostSeatId is null
                : session.FindSeat(session.HostSeatId ?? Guid.Empty) is not { IsConnected: true })
            {
                events.AddRange(PassHost(session));
            }

            events.Add(ReconnectSnapshot(session));

            return new JoinRoomResult(
                new SeatConnection(roomCode, seat.Id, connectionId), replaced,
                await PublishAsync(roomCode, connectionId, events));
        }, cancellationToken);

        return result.Found
            ? result.Value!
            : new JoinRoomResult(null, null, await PublishAsync(roomCode, connectionId, [NoSuchRoom]));
    }

    // A lobby name belongs to the caller's seat, never to an id supplied by the client.
    public Task<IReadOnlyList<GameEvent>> SetDisplayNameAsync(
        SeatConnection caller, string? displayName, CancellationToken cancellationToken = default) =>
        AsSeatAsync(caller, (session, seat) =>
        {
            if (session.Phase != GamePhase.Lobby)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>([AlreadyStarted]);
            }

            var name = PlayerDisplayName.Normalize(displayName);
            if (name is null)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>([new GameError(
                    GameErrorCodes.InvalidDisplayName, PlayerDisplayName.Requirement)]);
            }

            if (seat.DisplayName == name)
            {
                return Task.FromResult(NoEvents);
            }

            seat.DisplayName = name;
            return Task.FromResult<IReadOnlyList<GameEvent>>([new PlayerNameChanged(seat.Id, name)]);
        }, cancellationToken);

    public Task<IReadOnlyList<GameEvent>> SetReadyAsync(
        SeatConnection caller, bool ready, CancellationToken cancellationToken = default) =>
        AsSeatAsync(caller, (session, seat) =>
        {
            if (session.Phase != GamePhase.Lobby)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>([AlreadyStarted]);
            }

            // The host is ready from the moment they are seated (spec.md §7.1), so StartGame never waits on them.
            if (seat.Id == session.HostSeatId)
            {
                return Task.FromResult(NoEvents);
            }

            seat.IsReady = ready;
            return Task.FromResult<IReadOnlyList<GameEvent>>([new PlayerReadyChanged(seat.Id, ready)]);
        }, cancellationToken);

    // A lobby setting of the host's, locked once the game starts (CONTEXT.md "Audio mode").
    public Task<IReadOnlyList<GameEvent>> SetAudioModeAsync(
        SeatConnection caller, AudioMode mode, CancellationToken cancellationToken = default) =>
        AsSeatAsync(caller, (session, seat) =>
        {
            if (session.Phase != GamePhase.Lobby)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>([AlreadyStarted]);
            }

            if (seat.Id != session.HostSeatId)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>(
                    [new GameError(GameErrorCodes.NotHost, "Only the host can change the audio mode.")]);
            }

            // One person on one device: a Solo game is always AllDevices (CONTEXT.md "Solo game").
            if (session.IsSolo && mode != AudioMode.AllDevices)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>(
                    [new GameError(GameErrorCodes.InvalidAudioMode, "A Solo game plays on all devices.")]);
            }

            if (session.AudioMode == mode)
            {
                return Task.FromResult(NoEvents);
            }

            session.AudioMode = mode;
            return Task.FromResult<IReadOnlyList<GameEvent>>([new AudioModeChanged(mode)]);
        }, cancellationToken);

    // A lobby setting of the host's, like the audio mode. The hub has already checked the value is a preset.
    public Task<IReadOnlyList<GameEvent>> SetTurnDurationAsync(
        SeatConnection caller, int seconds, CancellationToken cancellationToken = default) =>
        AsSeatAsync(caller, (session, seat) =>
        {
            if (session.Phase != GamePhase.Lobby)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>([AlreadyStarted]);
            }

            if (seat.Id != session.HostSeatId)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>(
                    [new GameError(GameErrorCodes.NotHost, "Only the host can change the turn duration.")]);
            }

            if (session.TurnDurationSeconds == seconds)
            {
                return Task.FromResult(NoEvents);
            }

            session.TurnDurationSeconds = seconds;
            return Task.FromResult<IReadOnlyList<GameEvent>>([new TurnDurationChanged(seconds)]);
        }, cancellationToken);

    // A lobby setting of the host's, like the audio mode. The hub has already refused a value outside the presets.
    public Task<IReadOnlyList<GameEvent>> SetTargetCardsAsync(
        SeatConnection caller, int targetCards, CancellationToken cancellationToken = default) =>
        AsSeatAsync(caller, (session, seat) =>
        {
            if (session.Phase != GamePhase.Lobby)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>([AlreadyStarted]);
            }

            if (seat.Id != session.HostSeatId)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>(
                    [new GameError(GameErrorCodes.NotHost, "Only the host can change the target cards.")]);
            }

            if (session.TargetCards == targetCards)
            {
                return Task.FromResult(NoEvents);
            }

            session.TargetCards = targetCards;
            return Task.FromResult<IReadOnlyList<GameEvent>>([new TargetCardsChanged(targetCards)]);
        }, cancellationToken);

    // A lobby setting of the host's, like the audio mode: only a deck on offer (active) can be chosen. Whether it is
    // big enough for the room is StartGame's call (DeckTooSmall), since the room can still grow.
    public Task<IReadOnlyList<GameEvent>> SetDeckAsync(
        SeatConnection caller, Guid deckId, CancellationToken cancellationToken = default) =>
        AsSeatAsync(caller, async (session, seat) =>
        {
            if (session.Phase != GamePhase.Lobby)
            {
                return [AlreadyStarted];
            }

            if (seat.Id != session.HostSeatId)
            {
                return [new GameError(GameErrorCodes.NotHost, "Only the host can change the deck.")];
            }

            if (session.DeckId == deckId)
            {
                return NoEvents;
            }

            if (await decks.GetByIdAsync(deckId, cancellationToken) is not { IsActive: true })
            {
                return [new GameError(GameErrorCodes.InvalidDeck, "Choose one of the decks on offer.")];
            }

            session.DeckId = deckId;
            return [new DeckChanged(deckId)];
        }, cancellationToken);

    // In the lobby, and during a Pause: otherwise a game in progress keeps a seat until its reconnect grace window
    // ends, but a Pause holds it for as long as it lasts, so a player leaving then gives it up at once (CONTEXT.md
    // "Seat").
    public async Task<LeaveRoomResult> LeaveRoomAsync(SeatConnection caller, CancellationToken cancellationToken = default)
    {
        var left = false;
        var events = await AsSeatAsync(caller, async (session, seat) =>
        {
            // A Solo game follows its one person: their leaving abandons it, and the room goes once it has completed.
            if ((session.IsPaused || session.IsSolo) && session.IsInProgress)
            {
                left = true;
                return RemoveFromGame(session, [seat]);
            }

            // Its game is over and its audit row final, so nobody is left for the room to wait on.
            if (session.IsSolo && session.Phase is (GamePhase.Ended or GamePhase.Abandoned)
                && session.PendingCompletion is null)
            {
                left = true;
                sessions.Remove(session.RoomCode);
                return [new PlayerLeft(seat.Id)];
            }

            if (session.Phase != GamePhase.Lobby)
            {
                return [AlreadyStarted];
            }

            var removed = await RemoveFromLobbyAsync(session, seat, cancellationToken);
            left = true;
            return removed;
        }, cancellationToken);
        return new LeaveRoomResult(left, events);
    }

    // The caller's connection closed. The seat is only marked disconnected (spec.md §7.6): in the lobby and during
    // turns its reconnect grace window starts, and the scanner removes it if the window expires. A connection that was
    // already replaced closing changes nothing.
    public async Task<IReadOnlyList<GameEvent>> DisconnectAsync(
        SeatConnection caller, CancellationToken cancellationToken = default)
    {
        var result = await sessions.WithSessionAsync(caller.RoomCode, async session =>
        {
            var seat = session.FindSeat(caller.SeatId);
            if (seat is null || !session.IsAttached(seat.Id, caller.ConnectionId))
            {
                return NoEvents;
            }

            session.Detach(seat);
            List<GameEvent> events = [new PlayerConnectionChanged(seat.Id, false)];
            if (session.Phase is GamePhase.Lobby or GamePhase.BetweenTurns or GamePhase.AwaitingPlacement)
            {
                session.StartReconnectGrace(seat, time.GetUtcNow());
            }
            // Nobody is left to play: turns stop until someone returns, or the grace windows end the game.
            if (session.Phase is GamePhase.BetweenTurns or GamePhase.AwaitingPlacement
                && !session.Players.Any(player => player.IsConnected))
            {
                session.HoldClockWhileEmpty(time.GetUtcNow());
            }

            // After Detach: NextHost only considers connected seats, so it can't name the one who just left. The seat
            // is not the host again on return (spec.md §7.6 gives the role to whoever is connected). Once the game is
            // over this keeps someone on the results able to take the room back to the lobby. A lobby host keeps the
            // role through the grace window, so a locked phone doesn't cost them the Start button; it passes only if
            // the window expires.
            if (seat.Id == session.HostSeatId && session.Phase != GamePhase.Lobby)
            {
                events.AddRange(PassHost(session));
            }
            return await PublishAsync(caller, events);
        }, cancellationToken);
        return result.Found ? result.Value! : NoEvents;
    }

    // spec.md §7.1 and §7.3. The audit rows are written before anything in memory changes, so a failed write leaves
    // the room exactly as it was, in the lobby (§4.3).
    public Task<IReadOnlyList<GameEvent>> StartGameAsync(
        SeatConnection caller, CancellationToken cancellationToken = default) =>
        AsSeatAsync(caller, async (session, seat) =>
        {
            if (session.Phase != GamePhase.Lobby)
            {
                return [AlreadyStarted];
            }

            if (seat.Id != session.HostSeatId)
            {
                return [new GameError(GameErrorCodes.NotHost, "Only the host can start the game.")];
            }

            var players = session.Players.OrderBy(player => player.TurnOrder).ToList();
            if (players.Count < MinimumPlayers)
            {
                return [new GameError(GameErrorCodes.NotEnoughPlayers, $"A game needs at least {MinimumPlayers} players.")];
            }

            // The Bot never connects but is always there to play (ADR-0012).
            if (players.Any(player => !(player.IsConnected || player.IsBot) || !player.IsReady))
            {
                return [new GameError(GameErrorCodes.PlayersNotReady, "Every player must be connected and ready.")];
            }

            IReadOnlyList<Track> tracks;
            try
            {
                tracks = await decks.GetPlayableTracksAsync(session.DeckId, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return StartFailed(exception, session);
            }

            if (tracks.Count < players.Count + MinimumTracksBeyondStartingCards)
            {
                return [new GameError(GameErrorCodes.DeckTooSmall, "This deck has too few playable songs for this many players.")];
            }

            var drawPile = new DrawPile(tracks, Random.Shared);
            var startingCards = players.Select(player => (Player: player, Card: drawPile.Draw())).ToList();
            var now = time.GetUtcNow();
            try
            {
                await storedSessions.StartAsync(session, players, now, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return StartFailed(exception, session);
            }

            foreach (var (player, card) in startingCards)
            {
                player.Timeline.AddCard(card);
            }

            session.DrawPile = drawPile;
            session.Phase = GamePhase.BetweenTurns;
            session.PhaseDeadline = now + RoundStateMachine.BetweenTurnsPause;

            List<GameEvent> events =
            [
                new GameStarted(
                    [.. players.Select(Snapshot)],
                    [.. players.Select(player => player.Id)],
                    session.HostSeatId,
                    [.. startingCards.Select(dealt => new StartingCard(
                        dealt.Player.Id, new CardFace(dealt.Card.Title, dealt.Card.Artist, dealt.Card.ReleaseYear)))]),
            ];
            if (devMode is { Enabled: true, StartingTokens: > 0 })
            {
                // GameStarted carries no tokens, so the clients learn the dev-mode allowance as ordinary increases.
                foreach (var player in players)
                {
                    for (var i = 0; i < devMode.StartingTokens; i++)
                    {
                        player.AwardToken(); // false once at MaxTokens
                    }
                    events.Add(new TokensChanged(player.Id, player.Tokens));
                }
            }
            return events;
        }, cancellationToken);

    // Once a game is over, its host takes the room back to the lobby for another game with the same group. The next
    // game's audit row is written first, so a failed write leaves the room as it was, on its results.
    public Task<IReadOnlyList<GameEvent>> ReturnToLobbyAsync(
        SeatConnection caller, CancellationToken cancellationToken = default) =>
        AsSeatAsync(caller, async (session, seat) =>
        {
            // A completion still being retried has not reached every client, and its audit row is not final.
            if (session.Phase is not (GamePhase.Ended or GamePhase.Abandoned) || session.PendingCompletion is not null)
            {
                return [new GameError(GameErrorCodes.GameNotOver, "The game is not over yet.")];
            }

            if (seat.Id != session.HostSeatId)
            {
                return [new GameError(GameErrorCodes.NotHost, "Only the host can return the room to the lobby.")];
            }

            var nextSessionId = Guid.NewGuid();
            try
            {
                await storedSessions.CreateNextAsync(session, nextSessionId, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Could not return room {RoomCode} to the lobby.", session.RoomCode);
                return [new GameError(GameErrorCodes.ReturnToLobbyFailed, "The room could not return to the lobby. Try again.")];
            }

            session.ReturnToLobby(nextSessionId, seat);
            return [new ReturnedToLobby()];
        }, cancellationToken);

    public Task<IReadOnlyList<GameEvent>> SubmitGuessAsync(
        SeatConnection caller, string title, string artist, CancellationToken cancellationToken = default) =>
        AsSeatAsync(caller, (session, seat) =>
        {
            if (session.IsPaused)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>([Paused]);
            }

            if (!IsPlacementOpen(session))
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>(
                    [new GameError(GameErrorCodes.GuessNotAllowed, "Guesses must be submitted before placement and the turn deadline.")]);
            }

            if (session.ActivePlayerId != seat.Id)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>(
                    [new GameError(GameErrorCodes.NotYourTurn, "Only the active player can submit a guess.")]);
            }

            if (session.HasGuessedCurrentTrack)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>(
                    [new GameError(GameErrorCodes.GuessAlreadySubmitted, "You have already guessed this track.")]);
            }

            // Right or wrong, nothing is published: ResolvePlacement grants the token (spec.md §7.2).
            session.HasGuessedCurrentTrack = true;
            session.CorrectGuessForCurrentTrack = GuessMatcher.IsCorrect(session.CurrentTrack!, title, artist);
            return Task.FromResult(NoEvents);
        }, cancellationToken);

    public Task<IReadOnlyList<GameEvent>> UseSkipTokenAsync(
        SeatConnection caller, CancellationToken cancellationToken = default) =>
        AsSeatAsync(caller, async (session, seat) =>
        {
            if (session.IsPaused)
            {
                return [Paused];
            }

            if (!IsPlacementOpen(session))
            {
                return [new GameError(GameErrorCodes.SkipNotAllowed, "Skip before placement and the turn deadline.")];
            }

            if (session.ActivePlayerId != seat.Id)
            {
                return [new GameError(GameErrorCodes.NotYourTurn, "Only the active player can skip a track.")];
            }

            if (session.DrawPile!.Count == 0 || !seat.TrySpendTokenToSkip(session.HasSkippedThisTurn))
            {
                return [new GameError(GameErrorCodes.SkipNotAllowed, "Skipping needs a token and a replacement track, and is allowed once per turn.")];
            }

            session.HasSkippedThisTurn = true;
            session.DrawPile!.ReturnToBottom(session.CurrentTrack!);
            session.CurrentTrack = session.DrawPile.Draw();
            var events = await WithAudioAsync(session, [new TokensChanged(seat.Id, seat.Tokens)], cancellationToken);
            return [.. events, new DeadlineChanged(StartTurnClock(session), Skipped: true)];
        }, cancellationToken);

    public Task<IReadOnlyList<GameEvent>> SubmitPlacementAsync(
        SeatConnection caller, YearInterval interval, CancellationToken cancellationToken = default) =>
        AsSeatAsync(caller, (session, seat) =>
        {
            if (session.IsPaused)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>([Paused]);
            }

            if (!IsPlacementOpen(session))
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>(
                    [new GameError(GameErrorCodes.PlacementNotAllowed, "Placements must be submitted before the turn deadline and may only be locked once.")]);
            }

            if (session.ActivePlayerId != seat.Id)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>(
                    [new GameError(GameErrorCodes.NotYourTurn, "Only the active player can submit a placement.")]);
            }

            return Task.FromResult(ResolvePlacement(session, seat, interval));
        }, cancellationToken);

    // The active player's unconfirmed pick, kept so the deadline places the card where they left it. Private to the
    // caller: nothing is published, since only a confirmed or timed-out placement locks the round.
    public Task<IReadOnlyList<GameEvent>> SelectPlacementAsync(
        SeatConnection caller, YearInterval interval, CancellationToken cancellationToken = default) =>
        AsSeatAsync(caller, (session, seat) =>
        {
            if (session.IsPaused)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>([Paused]);
            }

            if (!IsPlacementOpen(session))
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>(
                    [new GameError(GameErrorCodes.PlacementNotAllowed, "Pick a spot before the turn deadline and before the placement locks.")]);
            }

            if (session.ActivePlayerId != seat.Id)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>(
                    [new GameError(GameErrorCodes.NotYourTurn, "Only the active player can pick a spot.")]);
            }

            if (!seat.Timeline.PlacementIntervals().Contains(interval))
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>(
                    [new GameError(GameErrorCodes.InvalidPlacement, "Choose a gap between adjacent cards or an edge of your timeline.")]);
            }

            session.PendingPlacement = interval;
            return Task.FromResult(NoEvents);
        }, cancellationToken);

    // CONTEXT.md "Pause": the Host stops the game at any moment of a turn or between turns. Nothing else changes, so a
    // skip already used stays used and the active player's unconfirmed pick is kept.
    public Task<IReadOnlyList<GameEvent>> PauseGameAsync(
        SeatConnection caller, CancellationToken cancellationToken = default) =>
        AsSeatAsync(caller, (session, seat) =>
        {
            if (seat.Id != session.HostSeatId)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>(
                    [new GameError(GameErrorCodes.NotHost, "Only the host can pause the game.")]);
            }

            if (!session.IsInProgress)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>(
                    [new GameError(GameErrorCodes.PauseNotAllowed, "Only a game in progress can be paused.")]);
            }

            if (session.IsPaused)
            {
                return Task.FromResult<IReadOnlyList<GameEvent>>([Paused]);
            }

            var now = time.GetUtcNow();
            session.Pause(now);
            return Task.FromResult<IReadOnlyList<GameEvent>>([new GamePaused(now)]);
        }, cancellationToken);

    // CONTEXT.md "Resume". The old Audio token may have expired while paused, so a turn's track gets a fresh one and
    // its preview plays again from the start. The clock restarts once that audio is issued, as at a turn's start, so
    // a slow preview fetch can't eat into it, and a failed one leaves the game paused.
    public Task<IReadOnlyList<GameEvent>> ResumeGameAsync(
        SeatConnection caller, CancellationToken cancellationToken = default) =>
        AsSeatAsync(caller, async (session, seat) =>
        {
            if (seat.Id != session.HostSeatId)
            {
                return [new GameError(GameErrorCodes.NotHost, "Only the host can resume the game.")];
            }

            if (!session.IsPaused || !session.IsInProgress)
            {
                return [new GameError(GameErrorCodes.NotPaused, "The game is not paused.")];
            }

            if (session.Phase is not GamePhase.AwaitingPlacement)
            {
                session.Resume(time.GetUtcNow());
                return [new GameResumed()];
            }

            var events = await WithAudioAsync(session, [new GameResumed()], cancellationToken);
            ScheduleBotMove(session);
            return [.. events, new DeadlineChanged(session.Resume(time.GetUtcNow()))];
        }, cancellationToken);

    private bool IsPlacementOpen(GameSession session) =>
        session.Phase == GamePhase.AwaitingPlacement && !session.PlacementLocked
        && session.CurrentTrack is not null && session.PhaseDeadline is { } deadline && deadline > time.GetUtcNow();

    // Manual placements and the scanner share resolution under the room lock. Snapshot the mystery track and the
    // guess before EndTurn clears them; only the reveal and later events carry the card face. A correct guess earns
    // its token only here, capped at this moment, so nothing before RoundResolved tells right from wrong.
    private IReadOnlyList<GameEvent> ResolvePlacement(
        GameSession session, GamePlayer seat, YearInterval interval, bool byDeadline = false)
    {
        var track = session.CurrentTrack!;
        var outcome = PlacementValidator.Validate(seat.Timeline, interval, track.ReleaseYear);
        if (outcome == PlacementOutcome.Illegal)
        {
            return [new GameError(GameErrorCodes.InvalidPlacement, "Choose a gap between adjacent cards or an edge of your timeline.")];
        }

        session.PlacementLocked = true;
        var revealed = new CardFace(track.Title, track.Artist, track.ReleaseYear);
        var tokenAwarded = session.CorrectGuessForCurrentTrack && seat.AwardToken();
        var roundId = session.RoundId!.Value;
        var cardAwarded = outcome == PlacementOutcome.Correct;
        var ended = _rounds.EndTurn(session, cardAwarded);
        List<GameEvent> events =
        [
            new PlacementLocked(seat.Id, interval.LowerBound, interval.UpperBound),
            new RoundResolved(roundId, revealed, outcome, cardAwarded ? seat.Id : null, tokenAwarded, byDeadline),
        ];
        if (tokenAwarded)
        {
            events.Add(new TokensChanged(seat.Id, seat.Tokens));
        }
        if (cardAwarded)
        {
            events.Add(new TimelineChanged(seat.Id,
                [.. seat.Timeline.Cards.Select(card => new CardFace(card.Title, card.Artist, card.ReleaseYear))]));
        }
        events.AddRange(ended);
        return events;
    }

    // The next turn starts once the pause between turns is over. Driven by the deadline scanner (step 6.4), not by a
    // client. Throws if the room is not between turns.
    public Task<IReadOnlyList<GameEvent>> BeginTurnAsync(RoomCode roomCode, CancellationToken cancellationToken = default) =>
        WithoutCallerAsync(roomCode, session => [_rounds.BeginTurn(session)], cancellationToken);

    // The current turn is over once its round has resolved; cardAwarded keeps the track on the active player's
    // timeline. Publishes GameEnded if that won the game. Throws if no turn is in progress.
    public Task<IReadOnlyList<GameEvent>> EndTurnAsync(
        RoomCode roomCode, bool cardAwarded, CancellationToken cancellationToken = default) =>
        WithoutCallerAsync(roomCode, session => _rounds.EndTurn(session, cardAwarded), cancellationToken);

    // Scanner work is not client activity. Re-evaluate after taking the lock: a client may have already
    // resolved this turn or refreshed the lobby since the scanner read its snapshot.
    public async Task<IReadOnlyList<GameEvent>> ProcessDeadlinesAsync(
        RoomCode roomCode, CancellationToken cancellationToken = default)
    {
        var result = await sessions.WithSessionAsync(roomCode, async session =>
        {
            if (session.PendingCompletion is not null)
            {
                return await CompleteAndPublishAsync(session, null, session.PendingCompletion, cancellationToken);
            }
            if (session.IsInProgress && session.PausedAt is { } pausedAt
                && time.GetUtcNow() - pausedAt >= DeadlineDecision.PauseTimeout)
            {
                return await CompleteAndPublishAsync(session, null, [Abandon(session)], cancellationToken);
            }
            var action = DeadlineDecision.Evaluate(
                session.Phase, session.PhaseDeadline, session.LastActivityAt, time.GetUtcNow());
            if (action == DeadlineAction.EvictOver)
            {
                // The audit row was final when the game ended, so there is nothing left to write.
                sessions.Remove(roomCode);
                return NoEvents;
            }
            if (session.Phase == GamePhase.Lobby)
            {
                var now = time.GetUtcNow();
                var expired = session.ExpiredUnattachedSeats(now).Union(session.ExpiredDisconnectedSeats(now))
                    .OrderBy(seat => seat.TurnOrder).ToList();
                var closingLobby = action == DeadlineAction.RemoveLobby;
                if (closingLobby || (expired.Count > 0 && expired.Count == session.Players.Count(player => !player.IsBot)))
                {
                    // Persist first: a failed audit write leaves the live lobby available for a retry.
                    await storedSessions.MarkAbandonedAsync(session.Id, cancellationToken);
                    var closureEvents = closingLobby
                        ? await PublishAsync(roomCode, callerConnectionId: null, [new RoomClosed()])
                        : null;
                    sessions.Remove(roomCode);
                    if (closureEvents is not null)
                    {
                        return closureEvents;
                    }
                }

                List<GameEvent> removed = [];
                foreach (var seat in expired)
                {
                    removed.AddRange(await RemoveFromLobbyAsync(session, seat, cancellationToken));
                }

                return await PublishAsync(roomCode, callerConnectionId: null, removed);
            }

            var expiredSeats = session.IsInProgress
                ? RemoveFromGame(session, session.ExpiredDisconnectedSeats(time.GetUtcNow()))
                : NoEvents;
            if (expiredSeats.Count > 0)
            {
                return await CompleteAndPublishAsync(session, null, expiredSeats, cancellationToken);
            }

            IReadOnlyList<GameEvent> events = action switch
            {
                DeadlineAction.BeginTurn => [_rounds.BeginTurn(session)],
                DeadlineAction.AutoSubmit => AutoPlace(session, byDeadline: true),
                // A held clock (Pause, Empty game) holds the Bot too.
                _ when session.Phase == GamePhase.AwaitingPlacement && session.PhaseDeadline is not null
                    && session.BotMoveAt <= time.GetUtcNow() && session.FindSeat(session.ActivePlayerId!.Value)!.IsBot
                    => AutoPlace(session),
                _ => NoEvents,
            };
            return await CompleteAndPublishAsync(session, null, events, cancellationToken);
        }, cancellationToken, recordActivity: false);
        return result.Found ? result.Value! : NoEvents;
    }

    // Seats leave a game in progress for good, by grace expiry or, while paused, on purpose. Their timelines go with
    // them (spec.md §7.6). Call under the room's lock.
    private IReadOnlyList<GameEvent> RemoveFromGame(GameSession session, IReadOnlyList<GamePlayer> leaving)
    {
        List<GameEvent> events = [];
        foreach (var seat in leaving)
        {
            var wasHost = session.HostSeatId == seat.Id;
            session.RemoveSeat(seat);
            events.Add(new PlayerLeft(seat.Id));
            if (wasHost)
            {
                events.AddRange(PassHost(session));
            }
        }
        if (leaving.Count == 0)
        {
            return events;
        }

        // A Pause holds the seats of players who are away, so they still count towards the game until Resume.
        if ((session.IsPaused ? session.Players.Count : session.Players.Count(player => player.IsConnected))
            < MinimumPlayers)
        {
            events.Add(Abandon(session));
        }
        else if (session.Phase == GamePhase.AwaitingPlacement
            && leaving.Any(seat => seat.Id == session.ActivePlayerId))
        {
            // The departed seat cannot place or own this track. Discard it and continue from its turn order.
            session.CurrentTrack = null;
            session.Phase = GamePhase.BetweenTurns;
            // A paused game stays paused: Resume restarts the gap.
            if (!session.IsPaused)
            {
                session.PhaseDeadline = time.GetUtcNow() + RoundStateMachine.BetweenTurnsPause;
            }
            events.AddRange(_rounds.EndIfDeckExhausted(session));
        }
        return events;
    }

    private static GameEnded Abandon(GameSession session)
    {
        session.Phase = GamePhase.Abandoned;
        session.PhaseDeadline = null;
        session.CurrentTrack = null;
        session.ActivePlayerId = null;
        return new GameEnded(null, [], Abandoned: true);
    }

    private IReadOnlyList<GameEvent> AutoPlace(GameSession session, bool byDeadline = false)
    {
        // The Bot guesses a gap uniformly (ADR-0012). A person's unconfirmed pick if they made one (legal when made,
        // and the timeline cannot change during the turn), otherwise after the latest card.
        var active = session.FindSeat(session.ActivePlayerId!.Value)!;
        if (active.IsBot)
        {
            var gaps = active.Timeline.PlacementIntervals();
            return ResolvePlacement(session, active, gaps[_random.Next(gaps.Count)]); // a Bot's move, even a late one
        }
        return ResolvePlacement(session, active, session.PendingPlacement
            ?? new YearInterval(active.Timeline.Cards.LastOrDefault()?.ReleaseYear, null), byDeadline);
    }

    // CONTEXT.md "Bot": it moves 10–15 s after its preview is ready, so every start of its Turn clock draws a fresh
    // wait. A Resume can leave under 15 s on the clock; then the deadline places for it first, the same way.
    private void ScheduleBotMove(GameSession session) =>
        session.BotMoveAt = session.FindSeat(session.ActivePlayerId!.Value)!.IsBot
            ? time.GetUtcNow() + TimeSpan.FromMilliseconds(_random.Next(10_000, 15_001))
            : null;

    private IReadOnlyList<GameEvent> StartFailed(Exception exception, GameSession session)
    {
        logger.LogError(exception, "Could not start room {RoomCode}.", session.RoomCode);
        return [new GameError(GameErrorCodes.StartFailed, "The game could not be started. Try again.")];
    }

    // Clients see the Bot as connected: it is always there to play, though the server's rules never count it.
    private static SeatSnapshot Snapshot(GamePlayer player) =>
        new(player.Id, player.DisplayName, player.TurnOrder, player.IsConnected || player.IsBot, player.IsReady, player.IsBot);

    // Copy live truth while the room is locked. Only owned card faces may appear in this event. In the lobby nobody
    // owns a card yet, so the timelines are empty.
    private static GameState ReconnectSnapshot(GameSession session)
    {
        var players = session.Players.OrderBy(player => player.TurnOrder).ToList();
        var currentRound = session.Phase == GamePhase.AwaitingPlacement
            && session.CurrentTrack is not null
            && session.ActivePlayerId is { } activePlayerId && (session.PhaseDeadline is not null || session.IsPaused)
                ? new CurrentRoundSnapshot(activePlayerId, session.RoundNumber, session.PhaseDeadline)
                : null;
        return new GameState(
            [.. players.Select(Snapshot)],
            [.. players.Select(player => player.Id)],
            session.HostSeatId,
            players.ToDictionary(player => player.Id, player => player.Tokens),
            session.Phase == GamePhase.Lobby
                ? []
                : [.. players.Select(player => new PlayerTimeline(player.Id,
                    [.. player.Timeline.Cards.Select(card => new CardFace(card.Title, card.Artist, card.ReleaseYear))]))],
            currentRound,
            // A paused game plays no preview until Resume issues a fresh token.
            currentRound is not null && !session.IsPaused ? session.CurrentAudioToken : null,
            session.AudioMode,
            session.DeckId,
            session.TurnDurationSeconds,
            session.TargetCards,
            // An ended game is not paused, whatever it was when it ended.
            session.IsInProgress ? session.PausedAt : null,
            session.IsSolo);
    }

    // Runs work for the caller's seat under the room's lock, after checking the room and seat still exist and the
    // caller's connection is still the seat's live one, then publishes what it produced.
    private async Task<IReadOnlyList<GameEvent>> AsSeatAsync(
        SeatConnection caller,
        Func<GameSession, GamePlayer, Task<IReadOnlyList<GameEvent>>> work,
        CancellationToken cancellationToken)
    {
        var result = await sessions.WithSessionAsync(caller.RoomCode, async session =>
        {
            var seat = session.FindSeat(caller.SeatId);
            IReadOnlyList<GameEvent> events = seat is null
                ? [new GameError(GameErrorCodes.NoSuchSeat, "You no longer have a seat in this room.")]
                : session.IsAttached(seat.Id, caller.ConnectionId)
                    ? await work(session, seat)
                    : [TakenOver];
            return await CompleteAndPublishAsync(session, caller.ConnectionId, events, cancellationToken);
        }, cancellationToken);
        return result.Found ? result.Value! : await PublishAsync(caller, [NoSuchRoom]);
    }

    // Runs a transition no client asked for, such as the scanner's, under the room's lock and publishes what it
    // produced. A room that no longer exists has nothing to move on.
    private async Task<IReadOnlyList<GameEvent>> WithoutCallerAsync(
        RoomCode roomCode, Func<GameSession, IReadOnlyList<GameEvent>> work, CancellationToken cancellationToken)
    {
        var result = await sessions.WithSessionAsync(
            roomCode, session => CompleteAndPublishAsync(session, null, work(session), cancellationToken), cancellationToken);
        return result.Found ? result.Value! : NoEvents;
    }

    // A lobby seat goes for good, and the room goes with its last seat (spec.md §6 Rooms). The host's seat going leaves
    // the room without a host until the creator is seated again (CONTEXT.md "Host").
    private async Task<IReadOnlyList<GameEvent>> RemoveFromLobbyAsync(
        GameSession session, GamePlayer seat, CancellationToken cancellationToken)
    {
        // Last-seat departures and timed expiry share the same audit write. Keep the seat and room
        // intact on failure, so a later departure or scanner pass can retry.
        // A Bot left alone has nobody to play against.
        if (!session.IsRemoved && session.Players.Count(player => !player.IsBot) == 1)
        {
            await storedSessions.MarkAbandonedAsync(session.Id, cancellationToken);
            sessions.Remove(session.RoomCode);
        }

        var wasHost = seat.Id == session.HostSeatId;
        session.RemoveSeat(seat);

        return wasHost ? [new PlayerLeft(seat.Id), .. PassHost(session)] : [new PlayerLeft(seat.Id)];
    }

    // spec.md §7.6: the host role passes to the lowest turn order among connected seats (TurnSequencer.NextHost). With
    // nobody connected there is no one to pass it to: a seat that is gone leaves the room without a host, while a
    // disconnected host keeps the role until they return or their grace window ends. Call under the room's lock.
    private static IReadOnlyList<GameEvent> PassHost(GameSession session)
    {
        var next = TurnSequencer.NextHost(session.Players);
        if (next is null)
        {
            return session.HostSeatId is null ? [new HostChanged(null)] : NoEvents;
        }

        var wasReady = next.IsReady;
        session.AssignHost(next);
        // The host is ready from the moment they hold the role (spec.md §7.1), so StartGame never waits on them.
        return session.Phase == GamePhase.Lobby && !wasReady
            ? [new HostChanged(next.Id), new PlayerReadyChanged(next.Id, true)]
            : [new HostChanged(next.Id)];
    }

    private async Task<IReadOnlyList<GameEvent>> CompleteAndPublishAsync(
        GameSession session, string? callerConnectionId, IReadOnlyList<GameEvent> events, CancellationToken cancellationToken)
    {
        if (events.Any(gameEvent => gameEvent is TurnStarted))
        {
            events = await WithAudioAsync(session, events, cancellationToken);
            var deadline = StartTurnClock(session);
            events = events.Select(gameEvent =>
                gameEvent is TurnStarted started ? started with { DeadlineUtc = deadline } : gameEvent).ToList();
        }
        var ended = events.OfType<GameEnded>().SingleOrDefault();
        if (ended is not null)
        {
            session.PendingCompletion = events;
            if (!session.ResultsSaved)
            {
                if (session.Phase == GamePhase.Abandoned)
                {
                    await storedSessions.MarkAbandonedAsync(session.Id, cancellationToken);
                }
                else if (session.IsSolo)
                {
                    // A Solo game doesn't count (ADR-0012): no Final standings, no stats, no match history.
                    await storedSessions.MarkFinishedWithoutResultsAsync(session.Id, time.GetUtcNow(), cancellationToken);
                }
                else
                {
                    await results.SaveResultsAsync(session.Id, ended.FinalStandings.Select(standing =>
                    {
                        var player = session.FindSeat(standing.PlayerId)!;
                        return new FinalStanding(standing.PlayerId, standing.FinalRank, standing.Cards,
                            standing.PlayerId == ended.WinnerId, player.CardsPlaced, player.CardsCorrect, player.TokensEarned);
                    }).ToList(), cancellationToken);
                }
                session.ResultsSaved = true;
            }
        }
        var published = await PublishAsync(session.RoomCode, callerConnectionId, events);
        if (ended is not null)
        {
            // A game abandoned with nobody connected has nobody to show the results to, so it leaves memory now. Its
            // audit row was written as it ended.
            if (session.Phase == GamePhase.Abandoned && !session.Players.Any(player => player.IsConnected))
            {
                sessions.Remove(session.RoomCode);
            }
            session.PendingCompletion = null;
            // The eviction clock runs from the end, even when the scanner ended the game with no client call.
            session.LastActivityAt = time.GetUtcNow();
            // Nothing draws again; a return to the lobby deals a new pile at the next StartGame.
            session.DrawPile = null;
        }
        return published;
    }

    // The turn's time runs from when its track's audio is issued, so a slow preview fetch can't eat into it.
    private DateTimeOffset StartTurnClock(GameSession session)
    {
        var deadline = time.GetUtcNow() + session.TurnDuration;
        session.PhaseDeadline = deadline;
        ScheduleBotMove(session);
        return deadline;
    }

    // Called under the room lock: a skip or placement cannot replace the track while its preview is resolving.
    // Then starts warming the track the next turn will draw (the warm-up itself never holds the lock), so that turn
    // rarely waits on Deezer. A skip that changes the next track only costs that turn a fetch of its own.
    private async Task<IReadOnlyList<GameEvent>> WithAudioAsync(
        GameSession session, IReadOnlyList<GameEvent> events, CancellationToken cancellationToken)
    {
        var token = await audio.IssueAsync(session.CurrentTrack!.DeezerId, session.RoundId!.Value,
            session.Id, cancellationToken);
        audio.Prefetch(session.DrawPile!.Peek()?.DeezerId);
        session.CurrentAudioToken = token;
        return token is { } value ? [.. events, new AudioReady(value)] : events;
    }

    private Task<IReadOnlyList<GameEvent>> PublishAsync(SeatConnection caller, IReadOnlyList<GameEvent> events) =>
        PublishAsync(caller.RoomCode, caller.ConnectionId, events);

    private async Task<IReadOnlyList<GameEvent>> PublishAsync(
        RoomCode roomCode, string? callerConnectionId, IReadOnlyList<GameEvent> events)
    {
        if (events.Count > 0)
        {
            await publisher.PublishAsync(roomCode, callerConnectionId, events);
        }

        return events;
    }
}

// The room and seat a hub connection is attached to, as recorded at JoinRoom. Every later call names its seat
// through this, never through an id the client sent.
public sealed record SeatConnection(RoomCode RoomCode, Guid SeatId, string ConnectionId);

// Attached is null when JoinRoom failed. ReplacedConnectionId is the connection the caller took the seat over from.
public sealed record JoinRoomResult(
    SeatConnection? Attached, string? ReplacedConnectionId, IReadOnlyList<GameEvent> Events);

public sealed record LeaveRoomResult(bool Left, IReadOnlyList<GameEvent> Events);
