using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Application.Abstractions;
using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cronotune.Api.Tests.Game;

// The lobby transitions behind the hub (spec.md §7.1, §7.2, §7.6), driven without SignalR or a database.
public sealed partial class GameCoordinatorTests
{
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero));
    private readonly GameSessionRegistry _registry;
    private readonly FakeDecks _decks = new();
    private readonly FakeStoredSessions _storedSessions = new();
    private readonly RecordingPublisher _publisher = new();
    private readonly Prometheus.CollectorRegistry _metrics = Prometheus.Metrics.NewCustomRegistry();
    private readonly FakeAudio _audio = new();
    private readonly PinnedRandom _random = new();
    private readonly RecordingResults _results = new();
    private readonly GameCoordinator _coordinator;

    public GameCoordinatorTests()
    {
        _registry = new GameSessionRegistry(_time);
        _coordinator = new GameCoordinator(
            _registry, _decks, _storedSessions, _results, new Cronotune.Api.GameEventMetrics(_publisher, _metrics), _audio, _time, NullLogger<GameCoordinator>.Instance,
            random: _random);
        _decks.Playable.AddRange(Enumerable.Range(1970, 30).Select(TrackFrom));
    }

    private static Track TrackFrom(int year) => new()
    {
        Id = Guid.NewGuid(),
        SpotifyId = Guid.NewGuid().ToString("N"),
        DeezerId = year,
        Title = $"Song of {year}",
        Artist = "Artist",
        ReleaseYear = year,
        YearSource = YearSource.Deezer,
    };

    private GameSession AddRoom(int targetCards = 10)
    {
        var session = new GameSession
        {
            RoomCode = RoomCode.Generate(),
            DeckId = Guid.NewGuid(),
            TargetCards = targetCards,
            CreatorIdentityId = Guid.NewGuid(),
        };
        Assert.True(_registry.TryAdd(session));
        return session;
    }

    // A seat as REST join leaves it: seated, not connected.
    private static GamePlayer Seat(GameSession session, Guid identityId, string name = "Player")
    {
        Assert.True(session.TrySeat(identityId, isGuest: true, name, out var seat));
        return seat;
    }

    private async Task<SeatConnection> AttachAsync(GameSession session, GamePlayer seat, string? connectionId = null)
    {
        var result = await _coordinator.JoinRoomAsync(session.RoomCode, seat.IdentityId, connectionId ?? $"conn-{seat.Id:N}");
        return Assert.IsType<SeatConnection>(result.Attached);
    }

    // A host and a guest, both attached; the guest is ready unless told otherwise.
    private async Task<(GameSession Session, SeatConnection Host, SeatConnection Guest)> ReadyLobbyAsync(
        bool guestReady = true, int targetCards = 10)
    {
        var session = AddRoom(targetCards);
        var host = await AttachAsync(session, Seat(session, session.CreatorIdentityId, "Host"));
        var guest = await AttachAsync(session, Seat(session, Guid.NewGuid(), "Guest"));
        if (guestReady)
        {
            await _coordinator.SetReadyAsync(guest, ready: true);
        }

        return (session, host, guest);
    }

    private static void AssertError(IReadOnlyList<GameEvent> events, string code)
    {
        var error = Assert.IsType<GameError>(Assert.Single(events));
        Assert.Equal(code, error.Code);
        Assert.Equal(Audience.Caller, error.Audience);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    [Fact]
    public async Task Deadlines_ExpireTurnThenBeginTheNextAfterThePause()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        await _coordinator.StartGameAsync(host);
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        _time.Advance(TimeSpan.FromSeconds(5));
        var first = Assert.IsType<TurnStarted>(Assert.Single(await _coordinator.ProcessDeadlinesAsync(session.RoomCode)));
        Assert.Equal(host.SeatId, first.ActivePlayerId);
        // The timeout now performs real placement. Make the current track newer than every starting card.
        session.CurrentTrack = TrackFrom(2000);
        _time.Advance(TimeSpan.FromSeconds(45));
        var resolved = await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.Collection(resolved,
            item => Assert.IsType<PlacementLocked>(item),
            item => Assert.Equal(Cronotune.Domain.Rules.PlacementOutcome.Correct, Assert.IsType<RoundResolved>(item).Outcome),
            item => Assert.IsType<TimelineChanged>(item));
        Assert.Equal(GamePhase.BetweenTurns, session.Phase);
        Assert.Equal(2, session.FindSeat(host.SeatId)!.Timeline.Cards.Count);
        _time.Advance(TimeSpan.FromSeconds(5));
        var next = Assert.IsType<TurnStarted>(Assert.Single(await _coordinator.ProcessDeadlinesAsync(session.RoomCode)));
        Assert.Equal(guest.SeatId, next.ActivePlayerId);
    }

    [Fact]
    public async Task Deadlines_RemoveIdleLobbyWithoutKeepingItAliveByScanning()
    {
        var session = AddRoom();
        var lastActivity = session.LastActivityAt;
        _time.Advance(TimeSpan.FromMinutes(29));
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        Assert.Equal(lastActivity, session.LastActivityAt);
        Assert.True(_registry.TryGet(session.RoomCode, out _));
        _time.Advance(TimeSpan.FromMinutes(1));
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.False(_registry.TryGet(session.RoomCode, out _));
        Assert.Contains(session.Id, _storedSessions.Abandoned);
    }

    [Fact]
    public async Task Deadlines_RemoveOnlySeatsThatNeverAttachedUsingEachSeatsOwnClock()
    {
        var session = AddRoom();
        var host = Seat(session, session.CreatorIdentityId);
        _time.Advance(TimeSpan.FromSeconds(40));
        await _registry.WithSessionAsync(session.RoomCode, room =>
        {
            Seat(room, Guid.NewGuid(), "Recent");
            return Task.CompletedTask;
        });
        _time.Advance(TimeSpan.FromSeconds(21));
        var events = await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.Equal(host.Id, Assert.IsType<PlayerLeft>(events[0]).PlayerId);
        Assert.Null(Assert.IsType<HostChanged>(events[1]).PlayerId);
        Assert.Equal("Recent", Assert.Single(session.Players).DisplayName);
        Assert.True(_registry.TryGet(session.RoomCode, out _));
        _time.Advance(TimeSpan.FromSeconds(40));
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.False(_registry.TryGet(session.RoomCode, out _));
        Assert.Contains(session.Id, _storedSessions.Abandoned);
    }

    [Fact]
    public async Task Deadlines_KeepAttachedSeatsAndInGameDisconnectedSeats()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        _time.Advance(TimeSpan.FromSeconds(61));
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.Equal(2, session.Players.Count);
        await _coordinator.StartGameAsync(host);
        await _coordinator.DisconnectAsync(guest);
        _time.Advance(TimeSpan.FromSeconds(61));
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.Equal(2, session.Players.Count);
    }

    [Fact]
    public async Task Deadlines_RecheckAfterWaitingForTheLock_WhenTurnWasAlreadyResolved()
    {
        var (session, host, _) = await ReadyLobbyAsync();
        await _coordinator.StartGameAsync(host);
        await _coordinator.BeginTurnAsync(session.RoomCode);
        _time.Advance(TimeSpan.FromSeconds(45));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resolve = _registry.WithSessionAsync(session.RoomCode, async room =>
        {
            entered.SetResult();
            await release.Task;
            new RoundStateMachine(_time).EndTurn(room, cardAwarded: true);
        });
        await entered.Task;
        var scan = _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.False(scan.IsCompleted);
        release.SetResult();
        await resolve;
        Assert.Empty(await scan);
        Assert.Equal(GamePhase.BetweenTurns, session.Phase);
        Assert.Equal(2, session.FindSeat(host.SeatId)!.Timeline.Cards.Count);
    }

    [Fact]
    public async Task Deadlines_RecheckIdleTimeAndAttachmentAfterWaitingForTheLock()
    {
        var session = AddRoom();
        var seat = Seat(session, session.CreatorIdentityId);
        _time.Advance(TimeSpan.FromMinutes(30));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var join = _registry.WithSessionAsync(session.RoomCode, async room =>
        {
            entered.SetResult();
            await release.Task;
            room.Attach(seat, "new-connection");
        });
        await entered.Task;
        var scan = _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.False(scan.IsCompleted);
        release.SetResult();
        await join;
        Assert.Empty(await scan);
        Assert.True(_registry.TryGet(session.RoomCode, out _));
        Assert.True(Assert.Single(session.Players).IsConnected);
        Assert.Empty(_storedSessions.Abandoned);
    }

    [Fact]
    public async Task Deadlines_LeaveEndedRoomsAloneEvenWithAnExpiredDeadline()
    {
        var session = AddRoom();
        session.Phase = GamePhase.Ended;
        session.PhaseDeadline = _time.GetUtcNow().AddMinutes(-1);
        _time.Advance(TimeSpan.FromHours(1));
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        Assert.Equal(GamePhase.Ended, session.Phase);
        Assert.Empty(_storedSessions.Abandoned);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LastSeatLeaving_MarksLobbyAbandoned(bool disconnect)
    {
        var session = AddRoom();
        var caller = await AttachAsync(session, Seat(session, session.CreatorIdentityId));
        if (disconnect)
        {
            await _coordinator.DisconnectAsync(caller);
            Assert.True(_registry.TryGet(session.RoomCode, out _));
            _time.Advance(DeadlineDecision.ReconnectGraceWindow);
            await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        }
        else
        {
            await _coordinator.LeaveRoomAsync(caller);
        }

        Assert.False(_registry.TryGet(session.RoomCode, out _));
        Assert.Equal(session.Id, Assert.Single(_storedSessions.Abandoned));
    }

    [Fact]
    public async Task LastSeatLeaving_WhenAbandonmentWriteFails_KeepsLobbyForRetry()
    {
        var session = AddRoom();
        var caller = await AttachAsync(session, Seat(session, session.CreatorIdentityId));
        _storedSessions.OnAbandon = () => throw new InvalidOperationException("Database unavailable");
        await Assert.ThrowsAsync<InvalidOperationException>(() => _coordinator.LeaveRoomAsync(caller));
        Assert.True(_registry.TryGet(session.RoomCode, out _));
        Assert.Equal(caller.SeatId, Assert.Single(session.Players).Id);
        _storedSessions.OnAbandon = null;
        await _coordinator.LeaveRoomAsync(caller);
        Assert.False(_registry.TryGet(session.RoomCode, out _));
        Assert.Equal(session.Id, Assert.Single(_storedSessions.Abandoned));
    }

    // ---------------------------------------------------------------- JoinRoom

    [Fact]
    public async Task JoinRoom_WithoutASeat_IsNoSuchSeat()
    {
        var session = AddRoom();

        var result = await _coordinator.JoinRoomAsync(session.RoomCode, Guid.NewGuid(), "conn-1");

        Assert.Null(result.Attached);
        AssertError(result.Events, GameErrorCodes.NoSuchSeat);
    }

    [Fact]
    public async Task JoinRoom_ForAnUnknownRoom_IsNoSuchSeat()
    {
        var result = await _coordinator.JoinRoomAsync(RoomCode.Generate(), Guid.NewGuid(), "conn-1");

        Assert.Null(result.Attached);
        AssertError(result.Events, GameErrorCodes.NoSuchSeat);
    }

    [Fact]
    public async Task JoinRoom_AttachesTheConnectionAndTellsTheRoom()
    {
        var session = AddRoom();
        var seat = Seat(session, session.CreatorIdentityId, "Ada");

        var result = await _coordinator.JoinRoomAsync(session.RoomCode, seat.IdentityId, "conn-1");

        Assert.Equal(new SeatConnection(session.RoomCode, seat.Id, "conn-1"), result.Attached);
        Assert.Null(result.ReplacedConnectionId);
        Assert.True(seat.IsConnected);
        Assert.Equal<GameEvent>(
            [new PlayerJoined(seat.Id, "Ada", seat.TurnOrder), new PlayerConnectionChanged(seat.Id, true)],
            result.Events.Take(2));
        Assert.All(result.Events.Take(2), gameEvent => Assert.Equal(Audience.Room, gameEvent.Audience));
        Assert.Equal(Audience.Caller, Assert.IsType<GameState>(result.Events[2]).Audience);
    }

    [Fact]
    public async Task JoinRoom_FromASecondConnection_TakesTheSeatOverAndEvictsTheFirst()
    {
        var session = AddRoom();
        var seat = Seat(session, Guid.NewGuid());
        await AttachAsync(session, seat, "conn-old");

        var result = await _coordinator.JoinRoomAsync(session.RoomCode, seat.IdentityId, "conn-new");

        Assert.Equal("conn-old", result.ReplacedConnectionId);
        var eviction = Assert.Single(result.Events.OfType<GameError>());
        Assert.Equal(GameErrorCodes.SeatTakenOver, eviction.Code);
        Assert.Equal(Audience.Connection("conn-old"), eviction.Audience);
        // Still connected throughout, so the room hears no connection change.
        Assert.DoesNotContain(result.Events, gameEvent => gameEvent is PlayerConnectionChanged);
        Assert.Contains(result.Events, gameEvent => gameEvent is PlayerJoined);
    }

    [Fact]
    public async Task JoinRoom_AgainFromTheSameConnection_EvictsNobody()
    {
        var session = AddRoom();
        var seat = Seat(session, Guid.NewGuid());
        await AttachAsync(session, seat, "conn-1");

        var result = await _coordinator.JoinRoomAsync(session.RoomCode, seat.IdentityId, "conn-1");

        Assert.Null(result.ReplacedConnectionId);
        Assert.DoesNotContain(result.Events, gameEvent => gameEvent is GameError);
    }

    [Fact]
    public async Task AnEvictedConnection_CanNoLongerActForTheSeat()
    {
        var session = AddRoom();
        await AttachAsync(session, Seat(session, session.CreatorIdentityId), "conn-host");
        var seat = Seat(session, Guid.NewGuid());
        var old = await AttachAsync(session, seat, "conn-old");
        await AttachAsync(session, seat, "conn-new");

        AssertError(await _coordinator.SetReadyAsync(old, ready: true), GameErrorCodes.SeatTakenOver);
        Assert.False(seat.IsReady);
    }

    [Fact]
    public async Task AnEvictedConnectionClosing_LeavesTheSeatConnected()
    {
        var session = AddRoom();
        var seat = Seat(session, Guid.NewGuid());
        var old = await AttachAsync(session, seat, "conn-old");
        await AttachAsync(session, seat, "conn-new");

        var events = await _coordinator.DisconnectAsync(old);

        Assert.Empty(events);
        Assert.True(seat.IsConnected);
        Assert.Contains(seat, session.Players);
    }

    // ---------------------------------------------------------------- publishing

    [Fact]
    public async Task EveryCall_PublishesTheEventsItReturns_ForItsRoomAndCaller()
    {
        var session = AddRoom();
        await AttachAsync(session, Seat(session, session.CreatorIdentityId), "conn-host");
        var seat = Seat(session, Guid.NewGuid());
        var caller = await AttachAsync(session, seat, "conn-1");
        _publisher.Published.Clear();

        var events = await _coordinator.SetReadyAsync(caller, ready: true);

        var published = Assert.Single(_publisher.Published);
        Assert.Equal((session.RoomCode, "conn-1"), (published.RoomCode, published.CallerConnectionId));
        Assert.Same(events, published.Events);
    }

    [Fact]
    public async Task Events_ArePublishedBeforeTheRoomLockIsReleased()
    {
        var session = AddRoom();
        await AttachAsync(session, Seat(session, session.CreatorIdentityId), "conn-host");
        var caller = await AttachAsync(session, Seat(session, Guid.NewGuid()));
        var lockFreeDuringPublish = true;
        _publisher.OnPublish = () =>
        {
            var other = _registry.WithSessionAsync(session.RoomCode, _ => Task.CompletedTask);
            lockFreeDuringPublish = other.Wait(TimeSpan.FromMilliseconds(100));
        };

        await _coordinator.SetReadyAsync(caller, ready: true);

        Assert.False(lockFreeDuringPublish);
    }

    [Fact]
    public async Task SetDisplayName_ChangesOnlyTheAttachedSeatAndBroadcastsTheTrimmedName()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        var events = await _coordinator.SetDisplayNameAsync(guest, "  DJ Ñandú 🎵  ");
        Assert.Equal<GameEvent>([new PlayerNameChanged(guest.SeatId, "DJ Ñandú 🎵")], events);
        Assert.Equal("DJ Ñandú 🎵", session.FindSeat(guest.SeatId)!.DisplayName);
        Assert.Equal("Host", session.FindSeat(host.SeatId)!.DisplayName);
        Assert.True(session.FindSeat(guest.SeatId)!.IsReady);
        Assert.Equal(Audience.Room, Assert.Single(events).Audience);
        Assert.Equal(events, _publisher.Published.Last().Events);

        await _coordinator.SetDisplayNameAsync(host, "New host");
        var started = (await _coordinator.StartGameAsync(host)).OfType<GameStarted>().Single();
        Assert.Contains(started.Players, p => p.PlayerId == guest.SeatId && p.DisplayName == "DJ Ñandú 🎵");
        Assert.Contains(started.Players, p => p.PlayerId == host.SeatId && p.DisplayName == "New host");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("x")]
    [InlineData("123456789012345678901234567890123")]
    [InlineData("DJ\nName")]
    public async Task SetDisplayName_InvalidNamesLeaveTheRosterUnchanged(string? name)
    {
        var (session, _, guest) = await ReadyLobbyAsync();
        AssertError(await _coordinator.SetDisplayNameAsync(guest, name), GameErrorCodes.InvalidDisplayName);
        Assert.Equal("Guest", session.FindSeat(guest.SeatId)!.DisplayName);
    }

    [Fact]
    public async Task SetDisplayName_CannotBeChangedAfterStarting()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        await _coordinator.StartGameAsync(host);
        AssertError(await _coordinator.SetDisplayNameAsync(guest, "Too late"), GameErrorCodes.GameAlreadyStarted);
        Assert.Equal("Guest", session.FindSeat(guest.SeatId)!.DisplayName);
    }

    [Fact]
    public async Task SetDisplayName_RejectsAnEvictedConnectionAndRetainsTheNameOnReattach()
    {
        var (session, _, guest) = await ReadyLobbyAsync();
        await _coordinator.SetDisplayNameAsync(guest, "Chosen name");
        var rejoined = await _coordinator.JoinRoomAsync(session.RoomCode,
            session.FindSeat(guest.SeatId)!.IdentityId, "new-connection");
        Assert.Contains(rejoined.Events, e => e is PlayerJoined { DisplayName: "Chosen name" });
        AssertError(await _coordinator.SetDisplayNameAsync(guest, "Evicted"), GameErrorCodes.SeatTakenOver);
        Assert.Equal("Chosen name", session.FindSeat(guest.SeatId)!.DisplayName);
    }

    // ---------------------------------------------------------------- SetReady

    [Fact]
    public async Task SetReady_InTheLobby_ChangesTheSeatAndTellsTheRoom()
    {
        var session = AddRoom();
        await AttachAsync(session, Seat(session, session.CreatorIdentityId), "conn-host");
        var seat = Seat(session, Guid.NewGuid());
        var caller = await AttachAsync(session, seat);

        var events = await _coordinator.SetReadyAsync(caller, ready: true);

        Assert.True(seat.IsReady);
        Assert.Equal<GameEvent>([new PlayerReadyChanged(seat.Id, true)], events);

        Assert.Equal<GameEvent>([new PlayerReadyChanged(seat.Id, false)], await _coordinator.SetReadyAsync(caller, ready: false));
        Assert.False(seat.IsReady);
    }

    [Fact]
    public async Task SetReady_ByTheHost_CannotUnreadyThem()
    {
        var session = AddRoom();
        var host = Seat(session, session.CreatorIdentityId);
        var caller = await AttachAsync(session, host);

        var events = await _coordinator.SetReadyAsync(caller, ready: false);

        Assert.Empty(events);
        Assert.True(host.IsReady);
    }

    [Fact]
    public async Task SetReady_AfterTheGameStarted_IsGameAlreadyStarted()
    {
        var (session, _, guest) = await ReadyLobbyAsync();
        session.Phase = GamePhase.BetweenTurns;

        AssertError(await _coordinator.SetReadyAsync(guest, ready: false), GameErrorCodes.GameAlreadyStarted);
    }

    [Fact]
    public async Task SetReady_ForASeatThatLeft_IsNoSuchSeat()
    {
        var (_, _, guest) = await ReadyLobbyAsync();
        await _coordinator.LeaveRoomAsync(guest);

        AssertError(await _coordinator.SetReadyAsync(guest, ready: true), GameErrorCodes.NoSuchSeat);
    }

    // ---------------------------------------------------------------- LeaveRoom and disconnects

    [Fact]
    public async Task LeaveRoom_InTheLobby_RemovesTheSeat()
    {
        var (session, _, guest) = await ReadyLobbyAsync();

        var result = await _coordinator.LeaveRoomAsync(guest);

        Assert.True(result.Left);
        Assert.Equal<GameEvent>([new PlayerLeft(guest.SeatId)], result.Events);
        Assert.DoesNotContain(session.Players, player => player.Id == guest.SeatId);
    }

    [Fact]
    public async Task LeaveRoom_ByTheHost_PassesHostToTheConnectedGuest()
    {
        var (session, host, guest) = await ReadyLobbyAsync();

        var result = await _coordinator.LeaveRoomAsync(host);

        Assert.Equal(guest.SeatId, session.HostSeatId);
        Assert.True(session.FindSeat(guest.SeatId)!.IsReady);
        Assert.Equal<GameEvent>([new PlayerLeft(host.SeatId), new HostChanged(guest.SeatId)], result.Events);
    }

    [Fact]
    public async Task LeaveRoom_ByTheHost_WithNobodyElseConnected_LeavesTheRoomWithoutAHost()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        await _coordinator.DisconnectAsync(guest);
        var other = Seat(session, Guid.NewGuid());

        var result = await _coordinator.LeaveRoomAsync(host);

        Assert.Null(session.HostSeatId);
        Assert.False(other.IsConnected);
        Assert.Equal<GameEvent>([new PlayerLeft(host.SeatId), new HostChanged(null)], result.Events);
    }

    [Fact]
    public async Task Creator_ReseatedAfterTheHostPassed_DoesNotReclaimTheHost()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        await _coordinator.LeaveRoomAsync(host);

        var returned = Seat(session, session.CreatorIdentityId, "Host again");

        Assert.Equal(guest.SeatId, session.HostSeatId);
        Assert.False(returned.IsReady);
    }

    [Fact]
    public async Task Disconnect_ByTheHostInTheLobby_KeepsTheHostThroughTheGraceWindow()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        _publisher.Published.Clear();

        var events = await _coordinator.DisconnectAsync(host);
        _time.Advance(DeadlineDecision.ReconnectGraceWindow - TimeSpan.FromSeconds(1));
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        var returned = await _coordinator.JoinRoomAsync(
            session.RoomCode, session.FindSeat(host.SeatId)!.IdentityId, "conn-host-again");

        Assert.Equal<GameEvent>([new PlayerConnectionChanged(host.SeatId, false)], events);
        Assert.Equal(host.SeatId, returned.Attached!.SeatId);
        Assert.Equal(host.SeatId, session.HostSeatId);
        Assert.DoesNotContain(_publisher.Published.SelectMany(published => published.Events), e => e is HostChanged);
        AssertError(await _coordinator.StartGameAsync(guest), GameErrorCodes.NotHost);
    }

    [Fact]
    public async Task LobbyGraceExpiry_OfTheHost_PassesHostToTheLowestConnectedSeatAndMarksThemReady()
    {
        var (session, host, guest) = await ReadyLobbyAsync(guestReady: false);
        await AttachAsync(session, Seat(session, Guid.NewGuid(), "Third"));
        await _coordinator.DisconnectAsync(host);
        _time.Advance(DeadlineDecision.ReconnectGraceWindow);

        var events = await _coordinator.ProcessDeadlinesAsync(session.RoomCode);

        Assert.Equal<GameEvent>(
            [new PlayerLeft(host.SeatId), new HostChanged(guest.SeatId), new PlayerReadyChanged(guest.SeatId, true)],
            events);
        Assert.Equal(guest.SeatId, session.HostSeatId);
        Assert.True(session.FindSeat(guest.SeatId)!.IsReady);
        Assert.Same(events, _publisher.Published[^1].Events);
    }

    [Fact]
    public async Task Disconnect_ByTheHostDuringAGame_PassesHostAfterMarkingThemDisconnected()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        var third = await AttachAsync(session, Seat(session, Guid.NewGuid(), "Third"));
        await _coordinator.SetReadyAsync(third, true);
        await _coordinator.StartGameAsync(host);
        _publisher.Published.Clear();

        var events = await _coordinator.DisconnectAsync(host);

        Assert.Equal<GameEvent>(
            [new PlayerConnectionChanged(host.SeatId, false), new HostChanged(guest.SeatId)], events);
        Assert.Equal(guest.SeatId, session.HostSeatId);
        Assert.NotNull(session.FindSeat(host.SeatId));
    }

    [Fact]
    public async Task Disconnect_ByTheHostDuringAGame_WithNobodyElseConnected_KeepsTheHost()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        session.Phase = GamePhase.BetweenTurns;
        await _coordinator.DisconnectAsync(guest);

        var events = await _coordinator.DisconnectAsync(host);

        Assert.Equal<GameEvent>([new PlayerConnectionChanged(host.SeatId, false)], events);
        Assert.Equal(host.SeatId, session.HostSeatId);
    }

    [Fact]
    public async Task AnEvictedHostConnectionClosing_DoesNotTransferTheHost()
    {
        var (session, host, _) = await ReadyLobbyAsync();
        session.Phase = GamePhase.BetweenTurns;
        var seat = session.FindSeat(host.SeatId)!;
        await AttachAsync(session, seat, "conn-new");

        var events = await _coordinator.DisconnectAsync(host);

        Assert.Empty(events);
        Assert.Equal(host.SeatId, session.HostSeatId);
    }

    [Fact]
    public async Task Reconnect_OfASeat_WhileTheDisconnectedHostKeptTheRole_PassesHostToThemBeforeTheSnapshot()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        session.Phase = GamePhase.BetweenTurns;
        await _coordinator.DisconnectAsync(guest);
        await _coordinator.DisconnectAsync(host);
        Assert.Equal(host.SeatId, session.HostSeatId);

        var result = await _coordinator.JoinRoomAsync(session.RoomCode, session.FindSeat(guest.SeatId)!.IdentityId, "conn-guest-again");

        Assert.Equal(guest.SeatId, session.HostSeatId);
        Assert.Equal(
            [typeof(PlayerConnectionChanged), typeof(HostChanged), typeof(GameState)],
            result.Events.Select(e => e.GetType()));
        Assert.Equal(guest.SeatId, Assert.IsType<HostChanged>(result.Events[1]).PlayerId);
    }

    [Fact]
    public async Task LeaveRoom_ByTheLastSeat_RemovesTheRoom()
    {
        var session = AddRoom();
        var caller = await AttachAsync(session, Seat(session, Guid.NewGuid()));

        await _coordinator.LeaveRoomAsync(caller);

        Assert.True(session.IsRemoved);
        Assert.False(_registry.TryGet(session.RoomCode, out _));
    }

    [Fact]
    public async Task LeaveRoom_DuringAGame_IsGameAlreadyStarted()
    {
        var (session, _, guest) = await ReadyLobbyAsync();
        session.Phase = GamePhase.AwaitingPlacement;

        var result = await _coordinator.LeaveRoomAsync(guest);

        Assert.False(result.Left);
        AssertError(result.Events, GameErrorCodes.GameAlreadyStarted);
        Assert.Contains(session.Players, player => player.Id == guest.SeatId);
    }

    [Fact]
    public async Task Disconnect_InTheLobby_KeepsTheSeatDisconnectedWithItsTurnOrderAndReadyFlag()
    {
        var (session, _, guest) = await ReadyLobbyAsync();
        var seat = session.FindSeat(guest.SeatId)!;
        var turnOrder = seat.TurnOrder;

        var events = await _coordinator.DisconnectAsync(guest);

        Assert.Equal<GameEvent>([new PlayerConnectionChanged(guest.SeatId, false)], events);
        Assert.Same(seat, session.FindSeat(guest.SeatId));
        Assert.False(seat.IsConnected);
        Assert.True(seat.IsReady);
        Assert.Equal(turnOrder, seat.TurnOrder);
    }

    [Fact]
    public async Task LobbyGraceExpiry_RemovesTheSeatWithoutAnyClientAction()
    {
        var (session, _, guest) = await ReadyLobbyAsync();
        await _coordinator.DisconnectAsync(guest);
        _time.Advance(DeadlineDecision.ReconnectGraceWindow - TimeSpan.FromSeconds(1));
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        Assert.NotNull(session.FindSeat(guest.SeatId));

        _time.Advance(TimeSpan.FromSeconds(1));
        var events = await _coordinator.ProcessDeadlinesAsync(session.RoomCode);

        Assert.Equal<GameEvent>([new PlayerLeft(guest.SeatId)], events);
        Assert.Null(session.FindSeat(guest.SeatId));
        Assert.True(_registry.TryGet(session.RoomCode, out _));
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
    }

    [Fact]
    public async Task LobbyGraceExpiry_OfEverySeat_AbandonsTheLobby()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        await _coordinator.DisconnectAsync(guest);
        await _coordinator.DisconnectAsync(host);
        Assert.True(_registry.TryGet(session.RoomCode, out _));
        _time.Advance(DeadlineDecision.ReconnectGraceWindow);

        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);

        Assert.False(_registry.TryGet(session.RoomCode, out _));
        Assert.Equal(session.Id, Assert.Single(_storedSessions.Abandoned));
    }

    [Fact]
    public async Task StartGame_WithASeatInItsLobbyGraceWindow_IsPlayersNotReady()
    {
        var (_, host, guest) = await ReadyLobbyAsync();
        await _coordinator.DisconnectAsync(guest);

        AssertError(await _coordinator.StartGameAsync(host), GameErrorCodes.PlayersNotReady);
    }

    [Fact]
    public async Task ReconnectInTheLobby_ReattachesTheSameSeatAndSendsWhatItMissed()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        var original = session.FindSeat(guest.SeatId)!;
        await _coordinator.DisconnectAsync(guest);
        var third = await AttachAsync(session, Seat(session, Guid.NewGuid(), "Third"));
        await _coordinator.SetReadyAsync(third, true);
        await _coordinator.SetAudioModeAsync(host, AudioMode.ActivePlayerOnly);
        _time.Advance(DeadlineDecision.ReconnectGraceWindow - TimeSpan.FromSeconds(1));

        var result = await _coordinator.JoinRoomAsync(session.RoomCode, original.IdentityId, "conn-guest-again");
        _time.Advance(TimeSpan.FromSeconds(1));
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);

        Assert.Equal(guest.SeatId, result.Attached!.SeatId);
        Assert.Same(original, session.FindSeat(guest.SeatId));
        Assert.Contains(new PlayerConnectionChanged(guest.SeatId, true), result.Events);
        var state = Assert.IsType<GameState>(result.Events[^1]);
        Assert.Equal(Audience.Caller, state.Audience);
        Assert.Equal(new[] { host.SeatId, guest.SeatId, third.SeatId }, state.TurnOrder);
        Assert.Equal(
            [
                new SeatSnapshot(host.SeatId, "Host", 0, true, true),
                new SeatSnapshot(guest.SeatId, "Guest", 1, true, true),
                new SeatSnapshot(third.SeatId, "Third", 2, true, true),
            ],
            state.Players);
        Assert.Equal(host.SeatId, state.HostPlayerId);
        Assert.Equal(session.DeckId, state.DeckId);
        Assert.Equal(AudioMode.ActivePlayerOnly, state.AudioMode);
        Assert.Empty(state.Timelines);
        Assert.Null(state.CurrentRound);
        Assert.Null(state.AudioToken);
    }

    [Fact]
    public async Task Disconnect_DuringAGame_KeepsTheSeatButMarksItDisconnected()
    {
        var (session, _, guest) = await ReadyLobbyAsync();
        session.Phase = GamePhase.BetweenTurns;

        var events = await _coordinator.DisconnectAsync(guest);

        Assert.Equal<GameEvent>([new PlayerConnectionChanged(guest.SeatId, false)], events);
        var seat = Assert.Single(session.Players, player => player.Id == guest.SeatId);
        Assert.False(seat.IsConnected);
    }

    [Fact]
    public async Task GraceExpiry_RemovesSeatAndTimelineWithoutRedistribution()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        var third = Seat(session, Guid.NewGuid());
        var thirdConnection = await AttachAsync(session, third);
        await _coordinator.SetReadyAsync(thirdConnection, true);
        await _coordinator.StartGameAsync(host);
        var remainingCards = session.Players.Where(player => player.Id != guest.SeatId)
            .SelectMany(player => player.Timeline.Cards).Select(card => card.Id).ToArray();
        var pileCount = session.DrawPile!.Count;
        await _coordinator.DisconnectAsync(guest);
        // Keep the turn deadline later than grace expiry to isolate the removal clock.
        session.PhaseDeadline = _time.GetUtcNow().AddMinutes(3);
        _time.Advance(TimeSpan.FromSeconds(119));
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        Assert.NotNull(session.FindSeat(guest.SeatId));

        _time.Advance(TimeSpan.FromSeconds(1));
        var events = await _coordinator.ProcessDeadlinesAsync(session.RoomCode);

        Assert.Equal<GameEvent>([new PlayerLeft(guest.SeatId)], events);
        Assert.Null(session.FindSeat(guest.SeatId));
        Assert.Equal(remainingCards, session.Players.SelectMany(player => player.Timeline.Cards).Select(card => card.Id));
        Assert.Equal(pileCount, session.DrawPile.Count);
        Assert.Equal(GamePhase.BetweenTurns, session.Phase);
        Assert.Same(events, _publisher.Published[^1].Events);
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
    }

    [Fact]
    public async Task GraceExpiry_AbandonsWithOneConnectedPlayerAndPublishesNoWinner()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        await _coordinator.StartGameAsync(host);
        await _coordinator.DisconnectAsync(guest);
        _time.Advance(TimeSpan.FromMinutes(2));

        var events = await _coordinator.ProcessDeadlinesAsync(session.RoomCode);

        Assert.Equal(GamePhase.Abandoned, session.Phase);
        Assert.Null(session.PhaseDeadline);
        Assert.Null(session.CurrentTrack);
        Assert.Null(session.FindSeat(guest.SeatId));
        Assert.Equal(session.Id, Assert.Single(_storedSessions.Abandoned));
        var ended = Assert.IsType<GameEnded>(events[^1]);
        Assert.Null(ended.WinnerId);
        Assert.Empty(ended.FinalStandings);
        Assert.Equal(Audience.Room, ended.Audience);
        Assert.Same(events, _publisher.Published[^1].Events);
        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        Assert.Single(_storedSessions.Abandoned);
    }

    [Fact]
    public async Task ReconnectBeforeGraceExpiry_KeepsSameSeatTimelineAndTokens()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        await _coordinator.StartGameAsync(host);
        var original = session.FindSeat(guest.SeatId)!;
        var cards = original.Timeline.Cards.ToArray();
        await _coordinator.DisconnectAsync(guest);
        _time.Advance(TimeSpan.FromSeconds(119));
        var rejoined = await _coordinator.JoinRoomAsync(session.RoomCode, original.IdentityId, "reconnected");
        _time.Advance(TimeSpan.FromSeconds(1));
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);

        Assert.Equal(guest.SeatId, rejoined.Attached!.SeatId);
        Assert.Same(original, session.FindSeat(guest.SeatId));
        Assert.True(original.IsConnected);
        Assert.Equal(cards, original.Timeline.Cards);
        Assert.Equal(0, original.Tokens);
        Assert.Equal(2, session.Players.Count);
        Assert.Empty(_storedSessions.Abandoned);
        // A second disconnect gets a full new window; a stale socket closing cannot restart it.
        var current = rejoined.Attached;
        await _coordinator.DisconnectAsync(current);
        _time.Advance(TimeSpan.FromSeconds(119));
        Assert.Empty(await _coordinator.DisconnectAsync(guest));
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.NotNull(session.FindSeat(guest.SeatId));
        _time.Advance(TimeSpan.FromSeconds(1));
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.Null(session.FindSeat(guest.SeatId));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task GraceExpiry_RemovingLastActiveSeat_PreservesNextTurnOrder(bool awaitingPlacement, bool lastTrack)
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        var third = Seat(session, Guid.NewGuid());
        var thirdConnection = await AttachAsync(session, third);
        await _coordinator.SetReadyAsync(thirdConnection, true);
        await _coordinator.StartGameAsync(host);
        await _coordinator.BeginTurnAsync(session.RoomCode);
        await _coordinator.EndTurnAsync(session.RoomCode, false);
        var second = Assert.IsType<TurnStarted>(Assert.Single(await _coordinator.BeginTurnAsync(session.RoomCode)));
        Assert.Equal(guest.SeatId, second.ActivePlayerId);
        if (!awaitingPlacement)
        {
            await _coordinator.EndTurnAsync(session.RoomCode, false);
        }
        if (lastTrack)
        {
            session.DrawPile = new DrawPile([], new Random(0));
        }
        await _coordinator.DisconnectAsync(guest);
        _time.Advance(TimeSpan.FromMinutes(2));
        var removal = await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.Null(session.FindSeat(guest.SeatId));
        if (lastTrack)
        {
            Assert.Equal(GamePhase.Ended, session.Phase);
            Assert.Null(session.PhaseDeadline);
            var ended = Assert.IsType<GameEnded>(removal[^1]);
            Assert.Equal(new[] { host.SeatId, third.Id }, ended.FinalStandings.Select(standing => standing.PlayerId));
            _time.Advance(TimeSpan.FromSeconds(5));
            Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
            return;
        }
        Assert.Equal(GamePhase.BetweenTurns, session.Phase);
        _time.Advance(TimeSpan.FromSeconds(5));

        var events = await _coordinator.ProcessDeadlinesAsync(session.RoomCode);

        Assert.Equal(third.Id, Assert.IsType<TurnStarted>(Assert.Single(events)).ActivePlayerId);
    }

    [Fact]
    public async Task GraceExpiry_AbandonmentAuditFailureIsRetriedBeforeBroadcast()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        await _coordinator.StartGameAsync(host);
        await _coordinator.DisconnectAsync(guest);
        _publisher.Published.Clear();
        _storedSessions.OnAbandon = () => throw new InvalidOperationException("database down");
        _time.Advance(TimeSpan.FromMinutes(2));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        Assert.Empty(_publisher.Published);
        _storedSessions.OnAbandon = null;

        var events = await _coordinator.ProcessDeadlinesAsync(session.RoomCode);

        Assert.IsType<GameEnded>(events[^1]);
        Assert.Single(_storedSessions.Abandoned);
        Assert.Single(_publisher.Published);
        Assert.Null(session.PendingCompletion);
    }

    // ---------------------------------------------------------------- StartGame

    [Fact]
    public async Task StartGame_ByANonHost_IsNotHost()
    {
        var (_, _, guest) = await ReadyLobbyAsync();

        AssertError(await _coordinator.StartGameAsync(guest), GameErrorCodes.NotHost);
    }

    [Fact]
    public async Task StartGame_WithOneSeat_IsNotEnoughPlayers()
    {
        var session = AddRoom();
        var host = await AttachAsync(session, Seat(session, session.CreatorIdentityId));

        AssertError(await _coordinator.StartGameAsync(host), GameErrorCodes.NotEnoughPlayers);
    }

    [Fact]
    public async Task StartGame_WithASeatNotReady_IsPlayersNotReady()
    {
        var (_, host, _) = await ReadyLobbyAsync(guestReady: false);

        AssertError(await _coordinator.StartGameAsync(host), GameErrorCodes.PlayersNotReady);
    }

    [Fact]
    public async Task StartGame_WithAReadySeatThatNeverAttached_IsPlayersNotReady()
    {
        var (session, host, _) = await ReadyLobbyAsync();
        Seat(session, Guid.NewGuid()).IsReady = true;

        AssertError(await _coordinator.StartGameAsync(host), GameErrorCodes.PlayersNotReady);
    }

    [Fact]
    public async Task StartGame_WithFewerPlayableTracksThanPlayersPlusTen_IsDeckTooSmall()
    {
        var (session, host, _) = await ReadyLobbyAsync();
        _decks.Playable.RemoveRange(11, _decks.Playable.Count - 11); // two players need 12

        AssertError(await _coordinator.StartGameAsync(host), GameErrorCodes.DeckTooSmall);
        Assert.Equal(GamePhase.Lobby, session.Phase);
        Assert.Equal(0, _storedSessions.Starts);
    }

    [Fact]
    public async Task StartGame_WithExactlyPlayersPlusTenTracks_Starts()
    {
        var (session, host, _) = await ReadyLobbyAsync();
        _decks.Playable.RemoveRange(12, _decks.Playable.Count - 12);

        await _coordinator.StartGameAsync(host);

        Assert.Equal(GamePhase.BetweenTurns, session.Phase);
    }

    [Fact]
    public async Task StartGame_OnceStarted_IsGameAlreadyStarted()
    {
        var (_, host, _) = await ReadyLobbyAsync();
        await _coordinator.StartGameAsync(host);

        AssertError(await _coordinator.StartGameAsync(host), GameErrorCodes.GameAlreadyStarted);
    }

    [Fact]
    public async Task StartGame_DealsOneStartingCardEachAndPausesFiveSecondsBeforeTheFirstTurn()
    {
        var (session, host, guest) = await ReadyLobbyAsync();

        var events = await _coordinator.StartGameAsync(host);

        Assert.Equal(GamePhase.BetweenTurns, session.Phase);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromSeconds(5), session.PhaseDeadline);
        Assert.Equal(0, session.RoundNumber);
        Assert.All(session.Players, player => Assert.Single(player.Timeline.Cards));
        var dealt = session.Players.Select(player => player.Timeline.Cards[0].Id).ToList();
        Assert.Equal(dealt.Count, dealt.Distinct().Count());
        // The rest of the deck is the draw pile; the starting cards are no longer in it.
        Assert.Equal(_decks.Playable.Count - 2, session.DrawPile!.Count);

        var started = Assert.IsType<GameStarted>(Assert.Single(events));
        Assert.Equal(Audience.Room, started.Audience);
        Assert.Equal(host.SeatId, started.HostPlayerId);
        Assert.Equal([host.SeatId, guest.SeatId], started.TurnOrder);
        Assert.Equal([host.SeatId, guest.SeatId], started.Players.Select(player => player.PlayerId));
        Assert.All(started.Players, player => Assert.True(player.IsConnected && player.IsReady));
        Assert.Equal(
            session.Players.Select(player => (player.Id, player.Timeline.Cards[0].Title, player.Timeline.Cards[0].ReleaseYear)),
            started.StartingCards.Select(card => (card.PlayerId, card.Card.Title, card.Card.ReleaseYear)));
    }

    [Fact]
    public async Task StartGame_WritesTheAuditRowsBeforeChangingTheLiveSession()
    {
        var (session, host, _) = await ReadyLobbyAsync();
        _storedSessions.OnStart = (started, seats) =>
        {
            Assert.Same(session, started);
            Assert.Equal(session.Players.Select(player => player.Id), seats.Select(seat => seat.Id));
            Assert.Equal(GamePhase.Lobby, started.Phase);
            Assert.Null(started.DrawPile);
            Assert.All(seats, seat => Assert.Empty(seat.Timeline.Cards));
        };

        await _coordinator.StartGameAsync(host);

        Assert.Equal(1, _storedSessions.Starts);
        Assert.Equal(_time.GetUtcNow(), _storedSessions.StartedAt);
    }

    [Fact]
    public async Task StartGame_WhenTheAuditWriteFails_IsStartFailedAndTheRoomStaysInTheLobby()
    {
        var (session, host, _) = await ReadyLobbyAsync();
        _storedSessions.OnStart = (_, _) => throw new InvalidOperationException("database down");

        var events = await _coordinator.StartGameAsync(host);

        AssertError(events, GameErrorCodes.StartFailed);
        Assert.Equal(GamePhase.Lobby, session.Phase);
        Assert.Null(session.PhaseDeadline);
        Assert.Null(session.DrawPile);
        Assert.All(session.Players, player => Assert.Empty(player.Timeline.Cards));
        Assert.All(session.Players, player => Assert.True(player.IsReady));
    }

    [Fact]
    public async Task StartGame_WhenTheDeckCannotBeLoaded_IsStartFailed()
    {
        var (session, host, _) = await ReadyLobbyAsync();
        _decks.FailWith = new InvalidOperationException("database down");

        AssertError(await _coordinator.StartGameAsync(host), GameErrorCodes.StartFailed);
        Assert.Equal(GamePhase.Lobby, session.Phase);
    }

    // ---------------------------------------------------------------- turns

    private async Task<GameSession> StartedGameAsync(int targetCards = 10)
    {
        var (session, host, _) = await ReadyLobbyAsync(targetCards: targetCards);
        await _coordinator.StartGameAsync(host);
        _publisher.Published.Clear();
        return session;
    }

    [Fact]
    public async Task BeginTurn_StartsTheTurnAndPublishesTurnStartedToTheRoom()
    {
        var session = await StartedGameAsync();
        _time.Advance(RoundStateMachine.BetweenTurnsPause);

        var events = await _coordinator.BeginTurnAsync(session.RoomCode);

        var started = Assert.IsType<TurnStarted>(Assert.Single(events));
        Assert.Equal(GamePhase.AwaitingPlacement, session.Phase);
        Assert.Equal(session.ActivePlayerId, started.ActivePlayerId);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromSeconds(45), started.DeadlineUtc);
        // No client caused it, so there is no caller to address.
        var (roomCode, caller, published) = Assert.Single(_publisher.Published);
        Assert.Equal(session.RoomCode, roomCode);
        Assert.Null(caller);
        Assert.Same(events, published);
    }

    [Fact]
    public async Task BeginTurn_StartsTheTurnsClockOnceItsAudioIsReady()
    {
        var session = await StartedGameAsync();
        _audio.OnIssue = () => _time.Advance(TimeSpan.FromSeconds(4));

        var started = Assert.IsType<TurnStarted>(Assert.Single(await _coordinator.BeginTurnAsync(session.RoomCode)));

        Assert.Equal(_time.GetUtcNow() + session.TurnDuration, started.DeadlineUtc);
        Assert.Equal(started.DeadlineUtc, session.PhaseDeadline);
    }

    [Fact]
    public async Task BeginTurn_PrefetchesTheNextTrackAfterIssuingThisOne()
    {
        var session = await StartedGameAsync();

        await _coordinator.BeginTurnAsync(session.RoomCode);

        Assert.Equal([$"issue {session.CurrentTrack!.DeezerId}", $"prefetch {session.DrawPile!.Peek()!.DeezerId}"],
            _audio.Calls);
    }

    [Fact]
    public async Task Skip_PrefetchesTheTrackAfterTheReplacement()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        await _coordinator.StartGameAsync(host);
        await _coordinator.BeginTurnAsync(session.RoomCode);
        var active = new[] { host, guest }.Single(seat => seat.SeatId == session.ActivePlayerId);
        session.FindSeat(active.SeatId)!.AwardToken();
        _audio.Calls.Clear();

        await _coordinator.UseSkipTokenAsync(active);

        Assert.Equal([$"issue {session.CurrentTrack!.DeezerId}", $"prefetch {session.DrawPile!.Peek()!.DeezerId}"],
            _audio.Calls);
    }

    [Fact]
    public async Task EndTurn_WithoutAWinner_PublishesNothingAndPausesBeforeTheNextTurn()
    {
        var session = await StartedGameAsync();
        await _coordinator.BeginTurnAsync(session.RoomCode);
        _publisher.Published.Clear();

        var events = await _coordinator.EndTurnAsync(session.RoomCode, cardAwarded: false);

        Assert.Empty(events);
        Assert.Empty(_publisher.Published);
        Assert.Equal(GamePhase.BetweenTurns, session.Phase);
        Assert.Equal(_time.GetUtcNow() + RoundStateMachine.BetweenTurnsPause, session.PhaseDeadline);
    }

    [Fact]
    public async Task EndTurn_WithAWinner_PublishesGameEnded()
    {
        var session = await StartedGameAsync(targetCards: 2);
        var started = Assert.IsType<TurnStarted>(Assert.Single(await _coordinator.BeginTurnAsync(session.RoomCode)));

        var events = await _coordinator.EndTurnAsync(session.RoomCode, cardAwarded: true);

        var ended = Assert.IsType<GameEnded>(Assert.Single(events));
        Assert.Equal(started.ActivePlayerId, ended.WinnerId);
        Assert.Equal(GamePhase.Ended, session.Phase);
        Assert.Same(events, _publisher.Published[^1].Events);
    }

    [Fact]
    public async Task BeginTurn_InTheLobby_IsRejected()
    {
        var session = AddRoom();

        await Assert.ThrowsAsync<InvalidOperationException>(() => _coordinator.BeginTurnAsync(session.RoomCode));
        Assert.Equal(GamePhase.Lobby, session.Phase);
        Assert.Empty(_publisher.Published);

        // The throw released the room's lock.
        var seat = Seat(session, Guid.NewGuid());
        Assert.NotNull((await _coordinator.JoinRoomAsync(session.RoomCode, seat.IdentityId, "conn-1")).Attached);
    }

    [Fact]
    public async Task Turns_ForAnUnknownRoom_DoNothing()
    {
        var roomCode = RoomCode.Generate();

        Assert.Empty(await _coordinator.BeginTurnAsync(roomCode));
        Assert.Empty(await _coordinator.EndTurnAsync(roomCode, cardAwarded: false));
        Assert.Empty(_publisher.Published);
    }

    // ---------------------------------------------------------------- ReturnToLobby

    private async Task<(GameSession Session, SeatConnection Host)> EndedGameAsync()
    {
        var (session, host, _) = await ReadyLobbyAsync(targetCards: 2);
        await _coordinator.StartGameAsync(host);
        await _coordinator.BeginTurnAsync(session.RoomCode);
        await _coordinator.EndTurnAsync(session.RoomCode, cardAwarded: true);
        Assert.Equal(GamePhase.Ended, session.Phase);
        _publisher.Published.Clear();
        return (session, host);
    }

    [Fact]
    public async Task ReturnToLobby_WritesTheNextGamesRowBeforeChangingTheLiveSession()
    {
        var (session, host) = await EndedGameAsync();
        var finishedId = session.Id;
        _storedSessions.OnCreateNext = () => Assert.Equal(GamePhase.Ended, session.Phase);

        var events = await _coordinator.ReturnToLobbyAsync(host);

        Assert.IsType<ReturnedToLobby>(Assert.Single(events));
        Assert.Equal(Audience.Room, events[0].Audience);
        Assert.Equal([session.Id], _storedSessions.CreatedNext);
        Assert.NotEqual(finishedId, session.Id);
        Assert.Equal(GamePhase.Lobby, session.Phase);
        Assert.Null(session.PhaseDeadline);
        Assert.Null(session.DrawPile);
        Assert.Null(session.CurrentTrack);
        Assert.Null(session.ActivePlayerId);
        Assert.Equal(0, session.RoundNumber);
        Assert.False(session.ResultsSaved);
        Assert.All(session.Players, player =>
        {
            Assert.Empty(player.Timeline.Cards);
            Assert.Equal(0, player.Tokens);
            Assert.Equal(0, player.CardsPlaced);
            Assert.False(player.IsConnected);
        });
        // The old connection no longer acts for anyone: the client joins its new seat first.
        AssertError(await _coordinator.SetReadyAsync(host, ready: true), GameErrorCodes.NoSuchSeat);
    }

    [Fact]
    public async Task ReturnToLobby_WhenTheAuditWriteFails_IsReturnToLobbyFailedAndTheResultsStay()
    {
        var (session, host) = await EndedGameAsync();
        var finishedId = session.Id;
        var seats = session.Players;
        _storedSessions.OnCreateNext = () => throw new InvalidOperationException("database down");

        AssertError(await _coordinator.ReturnToLobbyAsync(host), GameErrorCodes.ReturnToLobbyFailed);

        Assert.Equal(GamePhase.Ended, session.Phase);
        Assert.Equal(finishedId, session.Id);
        Assert.Equal(seats, session.Players);
        // Nothing changed, so the host can simply try again.
        _storedSessions.OnCreateNext = null;
        Assert.IsType<ReturnedToLobby>(Assert.Single(await _coordinator.ReturnToLobbyAsync(host)));
    }

    [Fact]
    public async Task ReturnToLobby_WhileTheCompletionIsStillPending_IsGameNotOver()
    {
        var (session, host) = await EndedGameAsync();
        session.PendingCompletion = [new GameEnded(null, [])];

        AssertError(await _coordinator.ReturnToLobbyAsync(host), GameErrorCodes.GameNotOver);
        Assert.Empty(_storedSessions.CreatedNext);
    }

    // ---------------------------------------------------------------- fakes

    // Issues no audio, like a track without a preview, and records what it was asked for.
    private sealed class FakeAudio : IAudioTokenIssuer
    {
        public List<string> Calls { get; } = [];

        public Action? OnIssue { get; set; }

        // What IssueAsync hands out: no preview unless a test sets one.
        public Guid? Token { get; set; }

        public Task<Guid?> IssueAsync(long? deezerId, Guid roundId, Guid sessionId, CancellationToken cancellationToken = default)
        {
            Calls.Add($"issue {deezerId}");
            OnIssue?.Invoke();
            return Task.FromResult(Token);
        }

        public void Prefetch(long? deezerId) => Calls.Add($"prefetch {deezerId}");
    }

    private sealed class RecordingPublisher : IGameEventPublisher
    {
        public List<(RoomCode? RoomCode, string? CallerConnectionId, IReadOnlyList<GameEvent> Events)> Published { get; } = [];

        public Action? OnPublish { get; set; }

        public Task PublishAsync(RoomCode? roomCode, string? callerConnectionId, IReadOnlyList<GameEvent> events)
        {
            OnPublish?.Invoke();
            Published.Add((roomCode, callerConnectionId, events));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeDecks : IDeckRepository
    {
        public List<Track> Playable { get; } = [];

        public Exception? FailWith { get; set; }

        public Task<IReadOnlyList<Track>> GetPlayableTracksAsync(Guid deckId, CancellationToken cancellationToken = default) =>
            FailWith is null ? Task.FromResult<IReadOnlyList<Track>>([.. Playable]) : Task.FromException<IReadOnlyList<Track>>(FailWith);

        public Task<IReadOnlyList<Deck>> GetActiveDecksAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Deck?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, int>> CountPlayableTracksAsync(
            IReadOnlyCollection<Guid> deckIds, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Deck> UpsertAsync(Deck deck, IReadOnlyCollection<Guid> trackIds, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeStoredSessions : IGameSessionRepository
    {
        public List<Guid> Abandoned { get; } = [];

        public Action? OnAbandon { get; set; }

        public Task MarkAbandonedAsync(Guid sessionId, CancellationToken cancellationToken = default)
        {
            OnAbandon?.Invoke();
            Abandoned.Add(sessionId);
            return Task.CompletedTask;
        }

        public List<(Guid SessionId, DateTimeOffset FinishedAt)> FinishedWithoutResults { get; } = [];

        public Task MarkFinishedWithoutResultsAsync(
            Guid sessionId, DateTimeOffset finishedAt, CancellationToken cancellationToken = default)
        {
            FinishedWithoutResults.Add((sessionId, finishedAt));
            return Task.CompletedTask;
        }

        public Action<GameSession, IReadOnlyList<GamePlayer>>? OnStart { get; set; }

        public int Starts { get; private set; }

        public DateTimeOffset? StartedAt { get; private set; }

        public Task StartAsync(
            GameSession session, IReadOnlyList<GamePlayer> seats, DateTimeOffset startedAt,
            CancellationToken cancellationToken = default)
        {
            OnStart?.Invoke(session, seats);
            Starts++;
            StartedAt = startedAt;
            return Task.CompletedTask;
        }

        public Task<bool> RoomCodeExistsAsync(RoomCode roomCode, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task CreateAsync(GameSession session, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Action? OnCreateNext { get; set; }

        public List<Guid> CreatedNext { get; } = [];

        public Task CreateNextAsync(GameSession session, Guid nextSessionId, CancellationToken cancellationToken = default)
        {
            OnCreateNext?.Invoke();
            CreatedNext.Add(nextSessionId);
            return Task.CompletedTask;
        }
    }
    private sealed class RecordingResults : IGameResultRepository
    {
        public List<Guid> Saved { get; } = [];

        public Task SaveResultsAsync(Guid sessionId, IReadOnlyCollection<FinalStanding> standings,
            CancellationToken cancellationToken = default)
        {
            Saved.Add(sessionId);
            return Task.CompletedTask;
        }
    }

    // Random with the Bot's choices pinned: its wait at either end of its range, and the gap it places in.
    private sealed class PinnedRandom : Random
    {
        public bool WaitAtUpperEnd { get; set; }

        public int Gap { get; set; }

        public override int Next(int minValue, int maxValue) => WaitAtUpperEnd ? maxValue - 1 : minValue;

        public override int Next(int maxValue) => Gap;
    }
}
