using Cronotune.Domain.Entities;
using Cronotune.Application.Game;
using Cronotune.Domain.ValueObjects;

namespace Cronotune.Api.Tests.Game;

// A Solo game: one person against a Bot the server seats itself (CONTEXT.md "Solo game", "Bot"; ADR-0012).
public sealed partial class GameCoordinatorTests
{
    private GameSession AddSoloRoom()
    {
        var session = new GameSession
        {
            RoomCode = RoomCode.Generate(),
            DeckId = Guid.NewGuid(),
            TargetCards = 10,
            CreatorIdentityId = Guid.NewGuid(),
            IsSolo = true,
        };
        Assert.True(_registry.TryAdd(session));
        return session;
    }

    // The creator seated over REST, which seats the Bot after them, then attached over the hub.
    private async Task<(GameSession Session, SeatConnection Person)> SoloLobbyAsync()
    {
        var session = AddSoloRoom();
        var person = await AttachAsync(session, Seat(session, session.CreatorIdentityId, "Person"));
        _publisher.Published.Clear();
        return (session, person);
    }

    // Lets every Turn's deadline place for whoever holds it, until the game ends.
    private async Task PlayOutAsync(GameSession session)
    {
        for (var turn = 0; turn < 200 && session.IsInProgress; turn++)
        {
            _time.Advance(RoundStateMachine.BetweenTurnsPause);
            await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
            _time.Advance(session.TurnDuration);
            await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        }
        Assert.Equal(GamePhase.Ended, session.Phase);
    }

    [Fact]
    public async Task SoloRoom_SeatsTheBotAfterTheCreator_AndTheSnapshotShowsIt()
    {
        var session = AddSoloRoom();
        var seat = Seat(session, session.CreatorIdentityId, "Person");

        var joined = await _coordinator.JoinRoomAsync(session.RoomCode, seat.IdentityId, "conn-person");

        var state = joined.Events.OfType<GameState>().Single();
        Assert.True(state.IsSolo);
        Assert.Equal(2, state.Players.Count);
        var (person, bot) = (state.Players[0], state.Players[1]);
        Assert.Equal(seat.Id, person.PlayerId);
        Assert.False(person.IsBot);
        Assert.True(bot.IsBot);
        Assert.Equal(GameSession.BotDisplayName, bot.DisplayName);
        Assert.True(bot.TurnOrder > person.TurnOrder);
        // It counts as connected and ready for Start, and is never Host.
        Assert.True(bot.IsConnected);
        Assert.True(bot.IsReady);
        Assert.Equal(seat.Id, state.HostPlayerId);
    }

    [Fact]
    public void SoloRoom_RefusesAnyoneButItsCreator_WhoStillReclaimsTheirSeat()
    {
        var session = AddSoloRoom();
        var seat = Seat(session, session.CreatorIdentityId, "Person");

        Assert.False(session.TrySeat(Guid.NewGuid(), isGuest: true, "Stranger", out _));
        Assert.True(session.TrySeat(session.CreatorIdentityId, isGuest: true, "Person", out var again));
        Assert.Same(seat, again);
        Assert.Equal(2, session.Players.Count);
    }

    [Fact]
    public async Task OrdinaryRoom_SeatsNoBot()
    {
        var (session, _, _) = await ReadyLobbyAsync();

        Assert.DoesNotContain(session.Players, player => player.IsBot);
    }

    [Fact]
    public async Task Bot_StaysSeatedInTheLobby_PastTheUnattachedSeatTimeout()
    {
        var (session, _) = await SoloLobbyAsync();

        _time.Advance(DeadlineDecision.UnattachedSeatTimeout + DeadlineDecision.ReconnectGraceWindow);
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));

        Assert.Contains(session.Players, player => player.IsBot);
    }

    [Fact]
    public async Task Host_StartsWithOnlyTheBot_AndTakesTheFirstTurn()
    {
        var (session, person) = await SoloLobbyAsync();

        Assert.IsType<GameStarted>(Assert.Single(await _coordinator.StartGameAsync(person)));
        _time.Advance(RoundStateMachine.BetweenTurnsPause);
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);

        Assert.Equal(person.SeatId, session.ActivePlayerId);
    }

    [Fact]
    public async Task Bot_StaysSeatedInAGame_PastTheGraceWindow_AndPlaysItsTurns_ToTheEnd()
    {
        var (session, person) = await SoloLobbyAsync();
        var bot = session.Players.Single(player => player.IsBot);
        await _coordinator.StartGameAsync(person);

        var botPlacements = 0;
        for (var turn = 0; turn < 200 && session.IsInProgress; turn++)
        {
            _time.Advance(RoundStateMachine.BetweenTurnsPause);
            await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
            if (!session.IsInProgress)
            {
                break;
            }
            // The person never places: the deadline does, after a turn longer than the grace window.
            _time.Advance(session.TurnDuration + DeadlineDecision.ReconnectGraceWindow);
            var events = await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
            if (events.OfType<PlacementLocked>().Any(locked => locked.PlayerId == bot.Id))
            {
                botPlacements++;
            }
            Assert.Same(bot, session.FindSeat(bot.Id));
        }

        Assert.Equal(GamePhase.Ended, session.Phase);
        Assert.True(botPlacements > 0);
        Assert.Contains(_publisher.Published.SelectMany(published => published.Events), e => e is GameEnded);
    }

    // Starts a Solo game, lets the person place their first Turn, and stops as the Bot's Turn clock starts.
    private async Task<(GameSession Session, SeatConnection Person, GamePlayer Bot)> BotTurnAsync()
    {
        var (session, person) = await SoloLobbyAsync();
        var bot = session.Players.Single(player => player.IsBot);
        await _coordinator.StartGameAsync(person);
        _time.Advance(RoundStateMachine.BetweenTurnsPause);
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        var mine = session.FindSeat(person.SeatId)!.Timeline.PlacementIntervals()[0];
        await _coordinator.SubmitPlacementAsync(person, mine);
        _time.Advance(RoundStateMachine.BetweenTurnsPause);
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.Equal(bot.Id, session.ActivePlayerId);
        _publisher.Published.Clear();
        return (session, person, bot);
    }

    private async Task<PlacementLocked?> ScanAsync(GameSession session) =>
        (await _coordinator.ProcessDeadlinesAsync(session.RoomCode)).OfType<PlacementLocked>().SingleOrDefault();

    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 15)]
    public async Task Bot_PlacesBetweenTenAndFifteenSecondsAfterItsPreviewIsReady(bool longestWait, int seconds)
    {
        _random.WaitAtUpperEnd = longestWait;
        var (session, _, bot) = await BotTurnAsync();

        _time.Advance(TimeSpan.FromSeconds(seconds) - TimeSpan.FromMilliseconds(1));
        Assert.Null(await ScanAsync(session));
        _time.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Equal(bot.Id, (await ScanAsync(session))?.PlayerId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Bot_PlacesInALegalGap_AndCanChooseEveryOne(int gap)
    {
        var (session, _, bot) = await BotTurnAsync();
        // Three cards, so four gaps.
        bot.Timeline.AddCard(TrackFrom(1950));
        bot.Timeline.AddCard(TrackFrom(1960));
        var gaps = bot.Timeline.PlacementIntervals();
        Assert.Equal(4, gaps.Count);
        _random.Gap = gap;

        _time.Advance(TimeSpan.FromSeconds(15));
        var placed = await ScanAsync(session);

        Assert.NotNull(placed);
        Assert.Equal(gaps[gap], new YearInterval(placed.LowerBoundYear, placed.UpperBoundYear));
    }

    [Fact]
    public async Task Pause_StopsTheBotsMove_AndResumeGivesItAFreshWait()
    {
        var (session, person, bot) = await BotTurnAsync();

        _time.Advance(TimeSpan.FromSeconds(5));
        await _coordinator.PauseGameAsync(person);
        _time.Advance(TimeSpan.FromSeconds(20));
        Assert.Null(await ScanAsync(session));

        await _coordinator.ResumeGameAsync(person);
        _time.Advance(TimeSpan.FromSeconds(10) - TimeSpan.FromMilliseconds(1));
        Assert.Null(await ScanAsync(session));
        _time.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Equal(bot.Id, (await ScanAsync(session))?.PlayerId);
    }

    [Fact]
    public async Task Bot_PlaysAWholeGame_NeverEarningATokenOrSkipping()
    {
        var (session, person) = await SoloLobbyAsync();
        var bot = session.Players.Single(player => player.IsBot);
        await _coordinator.StartGameAsync(person);

        var botTurns = 0;
        for (var turn = 0; turn < 200 && session.IsInProgress; turn++)
        {
            _time.Advance(RoundStateMachine.BetweenTurnsPause);
            await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
            if (session.ActivePlayerId == bot.Id)
            {
                botTurns++;
                _time.Advance(TimeSpan.FromSeconds(15));
                Assert.Equal(bot.Id, (await ScanAsync(session))?.PlayerId);
                Assert.False(session.HasSkippedThisTurn);
            }
            else if (session.IsInProgress)
            {
                var mine = session.FindSeat(person.SeatId)!.Timeline.PlacementIntervals()[0];
                await _coordinator.SubmitPlacementAsync(person, mine);
            }
        }

        Assert.True(botTurns > 0);
        Assert.Equal(0, bot.Tokens);
        Assert.DoesNotContain(_publisher.Published.SelectMany(published => published.Events),
            e => e is TokensChanged changed && changed.PlayerId == bot.Id);
    }

    // ADR-0012: a Solo game doesn't count, so a win against a Bot that guesses cannot be farmed for stats.
    [Fact]
    public async Task SoloGame_ThatEnds_SavesNoResults_AndMarksItsRowFinished()
    {
        var (session, person) = await SoloLobbyAsync();
        await _coordinator.StartGameAsync(person);

        await PlayOutAsync(session);

        Assert.Empty(_results.Saved);
        Assert.Empty(_storedSessions.Abandoned);
        Assert.Equal((session.Id, _time.GetUtcNow()), Assert.Single(_storedSessions.FinishedWithoutResults));
    }

    [Fact]
    public async Task SoloGame_ThePersonLeaves_IsAbandonedAndSavesNoResults()
    {
        var (session, person) = await SoloLobbyAsync();
        await _coordinator.StartGameAsync(person);
        await _coordinator.PauseGameAsync(person);

        Assert.True((await _coordinator.LeaveRoomAsync(person)).Left);

        Assert.Equal(GamePhase.Abandoned, session.Phase);
        Assert.Empty(_results.Saved);
        Assert.Empty(_storedSessions.FinishedWithoutResults);
        Assert.Contains(session.Id, _storedSessions.Abandoned);
    }

    [Fact]
    public async Task OrdinaryGame_ThatEnds_SavesResults()
    {
        var (session, host, _) = await ReadyLobbyAsync();
        await _coordinator.StartGameAsync(host);

        await PlayOutAsync(session);

        Assert.Equal(session.Id, Assert.Single(_results.Saved));
        Assert.Empty(_storedSessions.FinishedWithoutResults);
    }
}
