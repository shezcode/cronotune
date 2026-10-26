using Cronotune.Application.Game;

namespace Cronotune.Api.Tests.Game;

// A Pause holds every Seat and overrides the Empty game (CONTEXT.md "Pause", "Seat", "Empty game").
public sealed partial class GameCoordinatorTests
{
    private static readonly TimeSpan LongerThanAnyGraceWindow = TimeSpan.FromMinutes(29);

    // A started game with three seats and its first turn under way; Host is the active player.
    private async Task<(GameSession Session, SeatConnection Host, SeatConnection Second, SeatConnection Third)>
        ThreeSeatTurnInProgressAsync()
    {
        var session = AddRoom();
        var host = await AttachAsync(session, Seat(session, session.CreatorIdentityId, "Host"));
        var second = await AttachAsync(session, Seat(session, Guid.NewGuid(), "Second"));
        var third = await AttachAsync(session, Seat(session, Guid.NewGuid(), "Third"));
        await _coordinator.SetReadyAsync(second, ready: true);
        await _coordinator.SetReadyAsync(third, ready: true);
        await _coordinator.StartGameAsync(host);
        await _coordinator.BeginTurnAsync(session.RoomCode);
        Assert.Equal(host.SeatId, session.ActivePlayerId);
        _publisher.Published.Clear();
        _audio.Calls.Clear();
        return (session, host, second, third);
    }

    private Task<JoinRoomResult> RejoinAsync(GameSession session, SeatConnection seat, string connectionId) =>
        _coordinator.JoinRoomAsync(session.RoomCode, session.FindSeat(seat.SeatId)!.IdentityId, connectionId);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisconnectedSeat_IsHeldWhilePaused_UntilThePauseLimit(bool disconnectedBeforePause)
    {
        var (session, host, guest) = await TurnInProgressAsync();
        var seat = session.FindSeat(guest.SeatId)!;
        var timeline = seat.Timeline.Cards.ToList();
        seat.AwardToken();
        if (disconnectedBeforePause)
        {
            await _coordinator.DisconnectAsync(guest);
            _time.Advance(TimeSpan.FromMinutes(1));
        }
        await _coordinator.PauseGameAsync(host);
        if (!disconnectedBeforePause)
        {
            await _coordinator.DisconnectAsync(guest);
        }

        _time.Advance(LongerThanAnyGraceWindow);
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));

        Assert.True(session.IsPaused);
        Assert.Equal(GamePhase.AwaitingPlacement, session.Phase);
        var joined = await RejoinAsync(session, guest, "conn-back");
        Assert.Equal(guest.SeatId, joined.Attached!.SeatId);
        Assert.Equal(timeline, seat.Timeline.Cards);
        Assert.Equal(1, seat.TurnOrder);
        Assert.Equal(1, joined.Events.OfType<GameState>().Single().Tokens[guest.SeatId]);
    }

    [Fact]
    public async Task PausedGameWithNobodyConnected_BeforeThePauseLimit_IsNotAbandonedOrRemoved()
    {
        var (session, host, guest) = await TurnInProgressAsync();
        await _coordinator.PauseGameAsync(host);
        await _coordinator.DisconnectAsync(guest);
        await _coordinator.DisconnectAsync(host);

        _time.Advance(LongerThanAnyGraceWindow);
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));

        Assert.Equal(GamePhase.AwaitingPlacement, session.Phase);
        Assert.Equal(2, session.Players.Count);
        Assert.False(session.IsRemoved);
        Assert.True(_registry.TryGet(session.RoomCode, out _));
    }

    [Fact]
    public async Task PausedGameWithNobodyConnected_StaysPausedWhenANonHostReturns()
    {
        var (session, host, guest) = await TurnInProgressAsync();
        await _coordinator.PauseGameAsync(host);
        await _coordinator.DisconnectAsync(guest);
        await _coordinator.DisconnectAsync(host);
        _time.Advance(TimeSpan.FromMinutes(5));
        _audio.Calls.Clear();

        var joined = await RejoinAsync(session, guest, "conn-back");

        Assert.True(session.IsPaused);
        Assert.Null(session.PhaseDeadline);
        Assert.Empty(_audio.Calls);
        var state = joined.Events.OfType<GameState>().Single();
        Assert.NotNull(state.PausedAtUtc);
        Assert.Null(state.CurrentRound!.DeadlineUtc);
        Assert.Null(state.AudioToken);
        // Only a Resume sets the clock going again, and the returning player now holds the role to give it.
        Assert.Equal(guest.SeatId, session.HostSeatId);
        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        Assert.IsType<GameResumed>((await _coordinator.ResumeGameAsync(joined.Attached!))[0]);
        Assert.Equal(_time.GetUtcNow() + session.TurnDuration, session.PhaseDeadline);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Resume_RestartsTheFullGraceWindowOfEverySeatStillDisconnected(bool disconnectedBeforePause)
    {
        var (session, host, _, third) = await ThreeSeatTurnInProgressAsync();
        if (disconnectedBeforePause)
        {
            await _coordinator.DisconnectAsync(third);
            _time.Advance(TimeSpan.FromMinutes(1));
        }
        await _coordinator.PauseGameAsync(host);
        if (!disconnectedBeforePause)
        {
            await _coordinator.DisconnectAsync(third);
        }
        _time.Advance(TimeSpan.FromMinutes(10));

        await _coordinator.ResumeGameAsync(host);

        _time.Advance(DeadlineDecision.ReconnectGraceWindow - TimeSpan.FromSeconds(1));
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.NotNull(session.FindSeat(third.SeatId));
        _time.Advance(TimeSpan.FromSeconds(1));
        var events = await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.Contains(new PlayerLeft(third.SeatId), events);
        Assert.Null(session.FindSeat(third.SeatId));
    }

    [Fact]
    public async Task LeaveRoom_WhilePaused_GivesUpTheSeatAtOnce()
    {
        var (session, host, _, third) = await ThreeSeatTurnInProgressAsync();
        await _coordinator.PauseGameAsync(host);

        var result = await _coordinator.LeaveRoomAsync(third);

        Assert.True(result.Left);
        Assert.Equal([new PlayerLeft(third.SeatId)], result.Events);
        Assert.Null(session.FindSeat(third.SeatId));
        Assert.True(session.IsPaused);
        Assert.Equal(GamePhase.AwaitingPlacement, session.Phase);
    }

    [Fact]
    public async Task LeaveRoom_WhilePaused_ByTheActivePlayer_DiscardsTheirTurnAndStaysPaused()
    {
        var (session, host, second, _) = await ThreeSeatTurnInProgressAsync();
        await _coordinator.PauseGameAsync(host);

        var result = await _coordinator.LeaveRoomAsync(host);

        Assert.True(result.Left);
        Assert.Equal([new PlayerLeft(host.SeatId), new HostChanged(second.SeatId)], result.Events);
        Assert.Equal(GamePhase.BetweenTurns, session.Phase);
        Assert.Null(session.CurrentTrack);
        Assert.True(session.IsPaused);
        Assert.Null(session.PhaseDeadline);
        Assert.IsType<GameResumed>(Assert.Single(await _coordinator.ResumeGameAsync(second)));
        Assert.Equal(_time.GetUtcNow() + RoundStateMachine.BetweenTurnsPause, session.PhaseDeadline);
    }

    [Fact]
    public async Task LeaveRoom_WhilePaused_CountsHeldSeatsTowardsTheGame()
    {
        var (session, host, second, third) = await ThreeSeatTurnInProgressAsync();
        await _coordinator.PauseGameAsync(host);
        await _coordinator.DisconnectAsync(second);
        await _coordinator.DisconnectAsync(third);

        var result = await _coordinator.LeaveRoomAsync(host);

        // Two seats are still held, so the game goes on, but there is nobody connected to take the role yet.
        Assert.Equal([new PlayerLeft(host.SeatId), new HostChanged(null)], result.Events);
        Assert.True(session.IsPaused);
        Assert.True(_registry.TryGet(session.RoomCode, out _));
        var joined = await RejoinAsync(session, third, "conn-back");
        Assert.Contains(new HostChanged(third.SeatId), joined.Events);
        Assert.IsType<GameResumed>((await _coordinator.ResumeGameAsync(joined.Attached!))[0]);
    }

    [Fact]
    public async Task LeaveRoom_WhilePaused_LeavingOneSeat_AbandonsTheGame()
    {
        var (session, host, guest) = await TurnInProgressAsync();
        await _coordinator.PauseGameAsync(host);

        var result = await _coordinator.LeaveRoomAsync(guest);

        Assert.True(result.Left);
        Assert.Equal(new PlayerLeft(guest.SeatId), result.Events[0]);
        Assert.Null(result.Events.OfType<GameEnded>().Single().WinnerId);
        Assert.Equal(GamePhase.Abandoned, session.Phase);
        Assert.Contains(session.Id, _storedSessions.Abandoned);
    }

    [Fact]
    public async Task LeaveRoom_WhilePaused_LeavingOneSeatThatIsDisconnected_RemovesTheRoom()
    {
        var (session, host, guest) = await TurnInProgressAsync();
        await _coordinator.PauseGameAsync(host);
        await _coordinator.DisconnectAsync(guest);

        await _coordinator.LeaveRoomAsync(host);

        Assert.Equal(GamePhase.Abandoned, session.Phase);
        Assert.False(_registry.TryGet(session.RoomCode, out _));
    }
}
