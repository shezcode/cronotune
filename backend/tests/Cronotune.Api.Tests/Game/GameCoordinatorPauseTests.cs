using Cronotune.Application.Game;
using Cronotune.Domain.ValueObjects;

namespace Cronotune.Api.Tests.Game;

// The Host's Pause and Resume (CONTEXT.md "Pause", "Resume").
public sealed partial class GameCoordinatorTests
{
    // A started game with its first turn under way; Host is the active player (lowest turn order).
    private async Task<(GameSession Session, SeatConnection Host, SeatConnection Guest)> TurnInProgressAsync()
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        await _coordinator.StartGameAsync(host);
        await _coordinator.BeginTurnAsync(session.RoomCode);
        Assert.Equal(host.SeatId, session.ActivePlayerId);
        _publisher.Published.Clear();
        _audio.Calls.Clear();
        return (session, host, guest);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Pause_AtThirtyMinutes_AbandonsAndRemovesOnlyAnEmptyRoom(bool betweenTurns, bool disconnected)
    {
        var (session, host, guest) = await ReadyLobbyAsync();
        await _coordinator.StartGameAsync(host);
        if (!betweenTurns)
            await _coordinator.BeginTurnAsync(session.RoomCode);
        await _coordinator.PauseGameAsync(host);
        if (disconnected)
        {
            await _coordinator.DisconnectAsync(guest);
            await _coordinator.DisconnectAsync(host);
        }
        _publisher.Published.Clear();
        _time.Advance(TimeSpan.FromMinutes(30) - TimeSpan.FromTicks(1));
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        Assert.Empty(_storedSessions.Abandoned);

        _time.Advance(TimeSpan.FromTicks(1));
        var ended = Assert.IsType<GameEnded>(Assert.Single(await _coordinator.ProcessDeadlinesAsync(session.RoomCode)));

        Assert.Null(ended.WinnerId);
        Assert.Empty(ended.FinalStandings);
        Assert.Equal(GamePhase.Abandoned, session.Phase);
        Assert.Null(session.PhaseDeadline);
        Assert.Null(session.CurrentTrack);
        Assert.Equal(session.Id, Assert.Single(_storedSessions.Abandoned));
        Assert.Single(_publisher.Published);
        Assert.Equal(!disconnected, _registry.TryGet(session.RoomCode, out _));
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        Assert.Single(_storedSessions.Abandoned);
    }

    [Fact]
    public async Task Resume_BeforeThirtyMinutes_CancelsThePauseTimeout()
    {
        var (session, host, _) = await TurnInProgressAsync();
        await _coordinator.PauseGameAsync(host);
        _time.Advance(TimeSpan.FromMinutes(30) - TimeSpan.FromSeconds(1));
        await _coordinator.ResumeGameAsync(host);

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        Assert.Equal(GamePhase.AwaitingPlacement, session.Phase);
        Assert.Empty(_storedSessions.Abandoned);
    }

    [Fact]
    public async Task Pause_MidTurn_TellsTheRoomAndStopsTheTurnClock()
    {
        var (session, host, _) = await TurnInProgressAsync();
        _time.Advance(TimeSpan.FromSeconds(20));

        var events = await _coordinator.PauseGameAsync(host);

        var paused = Assert.IsType<GamePaused>(Assert.Single(events));
        Assert.Equal(_time.GetUtcNow(), paused.PausedAtUtc);
        Assert.Equal(Audience.Room, paused.Audience);
        _time.Advance(TimeSpan.FromMinutes(10));
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        Assert.Equal(GamePhase.AwaitingPlacement, session.Phase);
    }

    [Fact]
    public async Task Pause_BetweenTurns_StopsTheGapBeforeTheNextTurn()
    {
        var (session, host, _) = await ReadyLobbyAsync();
        await _coordinator.StartGameAsync(host);

        Assert.IsType<GamePaused>(Assert.Single(await _coordinator.PauseGameAsync(host)));

        _time.Advance(TimeSpan.FromMinutes(10));
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        Assert.Equal(GamePhase.BetweenTurns, session.Phase);
    }

    [Fact]
    public async Task Paused_RefusesEveryGameAction()
    {
        var (session, host, _) = await TurnInProgressAsync();
        session.FindSeat(host.SeatId)!.AwardToken();
        await _coordinator.PauseGameAsync(host);
        var gap = new YearInterval(null, null);

        AssertError(await _coordinator.SubmitPlacementAsync(host, gap), GameErrorCodes.GamePaused);
        AssertError(await _coordinator.SelectPlacementAsync(host, gap), GameErrorCodes.GamePaused);
        AssertError(await _coordinator.SubmitGuessAsync(host, "Song", "Artist"), GameErrorCodes.GamePaused);
        AssertError(await _coordinator.UseSkipTokenAsync(host), GameErrorCodes.GamePaused);
        Assert.Equal(1, session.FindSeat(host.SeatId)!.Tokens);
        Assert.False(session.HasGuessedCurrentTrack);
        Assert.Null(session.PendingPlacement);
    }

    [Fact]
    public async Task PauseAndResume_AreTheHostsAlone()
    {
        var (_, host, guest) = await TurnInProgressAsync();

        AssertError(await _coordinator.PauseGameAsync(guest), GameErrorCodes.NotHost);
        AssertError(await _coordinator.ResumeGameAsync(guest), GameErrorCodes.NotHost); // even when not paused
        await _coordinator.PauseGameAsync(host);
        AssertError(await _coordinator.ResumeGameAsync(guest), GameErrorCodes.NotHost);
    }

    [Fact]
    public async Task Resume_MidTurn_StartsTheClockOnceTheFreshAudioIsIssued()
    {
        var (session, host, _) = await TurnInProgressAsync();
        _time.Advance(TimeSpan.FromSeconds(40));
        await _coordinator.PauseGameAsync(host);
        _audio.OnIssue = () => _time.Advance(TimeSpan.FromSeconds(4));

        var changed = (await _coordinator.ResumeGameAsync(host)).OfType<DeadlineChanged>().Single();

        Assert.Equal(_time.GetUtcNow() + RoundStateMachine.ShortestTurnTimeLeft, changed.DeadlineUtc);
        Assert.Equal(changed.DeadlineUtc, session.PhaseDeadline);
    }

    [Fact]
    public async Task PauseAndResume_OutOfTurn_AreRefused()
    {
        var (session, host, _) = await ReadyLobbyAsync();
        AssertError(await _coordinator.PauseGameAsync(host), GameErrorCodes.PauseNotAllowed);
        AssertError(await _coordinator.ResumeGameAsync(host), GameErrorCodes.NotPaused);

        await _coordinator.StartGameAsync(host);
        AssertError(await _coordinator.ResumeGameAsync(host), GameErrorCodes.NotPaused);
        await _coordinator.PauseGameAsync(host);
        AssertError(await _coordinator.PauseGameAsync(host), GameErrorCodes.GamePaused);
        Assert.Single(await _coordinator.ResumeGameAsync(host));
        // No cooldown or cap.
        Assert.IsType<GamePaused>(Assert.Single(await _coordinator.PauseGameAsync(host)));
        Assert.Equal(GamePhase.BetweenTurns, session.Phase);
    }

    [Theory]
    [InlineData(40, 10)] // 5 s left: the floor
    [InlineData(20, 25)]
    public async Task Resume_MidTurn_GivesBackTheTimeLeftWithAFloorAndAFreshAudioToken(int elapsed, int expectedLeft)
    {
        var (session, host, _) = await TurnInProgressAsync();
        session.FindSeat(host.SeatId)!.AwardToken();
        await _coordinator.UseSkipTokenAsync(host);
        var pick = session.FindSeat(host.SeatId)!.Timeline.PlacementIntervals().First();
        Assert.Empty(await _coordinator.SelectPlacementAsync(host, pick));
        var track = session.CurrentTrack!;
        _time.Advance(TimeSpan.FromSeconds(elapsed));
        await _coordinator.PauseGameAsync(host);
        _time.Advance(TimeSpan.FromMinutes(3));
        var token = Guid.NewGuid();
        _audio.Token = token;
        _audio.Calls.Clear();

        var events = await _coordinator.ResumeGameAsync(host);

        var deadline = _time.GetUtcNow() + TimeSpan.FromSeconds(expectedLeft);
        Assert.Collection(events,
            item => Assert.IsType<GameResumed>(item),
            item => Assert.Equal(token, Assert.IsType<AudioReady>(item).AudioToken),
            item => Assert.Equal(deadline, Assert.IsType<DeadlineChanged>(item).DeadlineUtc));
        Assert.All(events, item => Assert.Equal(Audience.Room, item.Audience));
        Assert.Equal(deadline, session.PhaseDeadline);
        Assert.Equal(token, session.CurrentAudioToken);
        Assert.Contains($"issue {track.DeezerId}", _audio.Calls);
        // Same track, the skip stays used and the unconfirmed pick is kept.
        Assert.Same(track, session.CurrentTrack);
        Assert.True(session.HasSkippedThisTurn);
        Assert.Equal(pick, session.PendingPlacement);
    }

    [Fact]
    public async Task Resume_BetweenTurns_RestartsTheFullGap()
    {
        var (session, host, _) = await ReadyLobbyAsync();
        await _coordinator.StartGameAsync(host);
        _time.Advance(TimeSpan.FromSeconds(4));
        await _coordinator.PauseGameAsync(host);
        _time.Advance(TimeSpan.FromMinutes(1));

        var events = await _coordinator.ResumeGameAsync(host);

        Assert.IsType<GameResumed>(Assert.Single(events));
        Assert.Equal(_time.GetUtcNow() + RoundStateMachine.BetweenTurnsPause, session.PhaseDeadline);
        _time.Advance(RoundStateMachine.BetweenTurnsPause);
        Assert.IsType<TurnStarted>(Assert.Single(await _coordinator.ProcessDeadlinesAsync(session.RoomCode)));
    }

    [Fact]
    public async Task Resume_AfterTheHostRolePassedWhilePaused_IsTheNewHosts()
    {
        var (session, host, guest) = await TurnInProgressAsync();
        await _coordinator.PauseGameAsync(host);

        await _coordinator.DisconnectAsync(host);

        Assert.Equal(guest.SeatId, session.HostSeatId);
        Assert.IsType<GameResumed>((await _coordinator.ResumeGameAsync(guest))[0]);
    }

    [Fact]
    public async Task Snapshot_WhilePaused_SaysSoWithNoDeadlineOrAudio()
    {
        var (session, host, guest) = await TurnInProgressAsync();
        session.CurrentAudioToken = Guid.NewGuid();
        await _coordinator.PauseGameAsync(host);
        var pausedAt = _time.GetUtcNow();
        _time.Advance(TimeSpan.FromSeconds(30));
        _publisher.Published.Clear();

        var joined = await _coordinator.JoinRoomAsync(session.RoomCode,
            session.FindSeat(guest.SeatId)!.IdentityId, "conn-refreshed");

        var state = joined.Events.OfType<GameState>().Single();
        Assert.Equal(pausedAt, state.PausedAtUtc);
        var round = Assert.IsType<CurrentRoundSnapshot>(state.CurrentRound);
        Assert.Equal(host.SeatId, round.ActivePlayerId);
        Assert.Null(round.DeadlineUtc);
        Assert.Null(state.AudioToken);
    }

    [Fact]
    public async Task Snapshot_NotPaused_HasNoPausedAt()
    {
        var (session, _, guest) = await TurnInProgressAsync();

        var joined = await _coordinator.JoinRoomAsync(session.RoomCode,
            session.FindSeat(guest.SeatId)!.IdentityId, "conn-refreshed");

        var state = joined.Events.OfType<GameState>().Single();
        Assert.Null(state.PausedAtUtc);
        Assert.Equal(session.PhaseDeadline, state.CurrentRound!.DeadlineUtc);
    }
}
