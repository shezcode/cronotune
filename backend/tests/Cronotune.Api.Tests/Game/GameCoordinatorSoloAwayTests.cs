using Cronotune.Application.Game;
using Cronotune.Domain.Entities;

namespace Cronotune.Api.Tests.Game;

// A Solo game follows the person, not the Bot: their being away, leaving or playing again (CONTEXT.md "Solo game",
// "Empty game"; ADR-0012).
public sealed partial class GameCoordinatorTests
{
    // A started Solo game whose first Turn, the person's, was placed at its deadline, stopped as the Bot's Turn starts.
    private async Task<(GameSession Session, SeatConnection Person, GamePlayer Bot)> SoloBotTurnAsync()
    {
        var (session, person) = await SoloLobbyAsync();
        var bot = session.Players.Single(player => player.IsBot);
        await _coordinator.StartGameAsync(person);
        _time.Advance(RoundStateMachine.BetweenTurnsPause);
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        _time.Advance(session.TurnDuration);
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        _time.Advance(RoundStateMachine.BetweenTurnsPause);
        await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        Assert.Equal(bot.Id, session.ActivePlayerId);
        _publisher.Published.Clear();
        return (session, person, bot);
    }

    // Nobody places: every Turn is placed at its deadline until a Seat reaches the target.
    private async Task PlaySoloToTheEndAsync(GameSession session, SeatConnection person)
    {
        await _coordinator.StartGameAsync(person);
        for (var turn = 0; turn < 200 && session.IsInProgress; turn++)
        {
            _time.Advance(session.TurnDuration);
            await _coordinator.ProcessDeadlinesAsync(session.RoomCode);
        }
        Assert.Equal(GamePhase.Ended, session.Phase);
    }

    [Fact]
    public async Task SoloGame_WhenThePersonLeavesTheLobby_TheRoomIsRemoved()
    {
        var (session, person) = await SoloLobbyAsync();

        Assert.True((await _coordinator.LeaveRoomAsync(person)).Left);

        Assert.Contains(session.Id, _storedSessions.Abandoned);
        Assert.False(_registry.TryGet(session.RoomCode, out _));
    }

    [Fact]
    public async Task SoloGame_WhileThePersonIsAway_NoTurnStarts()
    {
        var (session, person) = await SoloLobbyAsync();
        await _coordinator.StartGameAsync(person);

        await _coordinator.DisconnectAsync(person);
        _time.Advance(DeadlineDecision.ReconnectGraceWindow - TimeSpan.FromSeconds(1));

        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        Assert.Equal(GamePhase.BetweenTurns, session.Phase);
    }

    [Fact]
    public async Task SoloGame_WhileThePersonIsAway_TheBotDoesNotPlace_AndPlacesOnceTheyReturn()
    {
        var (session, person, bot) = await SoloBotTurnAsync();

        await _coordinator.DisconnectAsync(person);
        _time.Advance(DeadlineDecision.ReconnectGraceWindow - TimeSpan.FromSeconds(1));
        Assert.Empty(await _coordinator.ProcessDeadlinesAsync(session.RoomCode));
        Assert.Equal(GamePhase.AwaitingPlacement, session.Phase);

        await AttachAsync(session, session.FindSeat(person.SeatId)!, "conn-back");
        _time.Advance(session.TurnDuration);

        var placed = (await _coordinator.ProcessDeadlinesAsync(session.RoomCode)).OfType<PlacementLocked>().Single();
        Assert.Equal(bot.Id, placed.PlayerId);
    }

    [Fact]
    public async Task SoloGame_WhenThePersonsGraceWindowExpires_IsAbandonedAndTheRoomRemoved()
    {
        var (session, person, _) = await SoloBotTurnAsync();

        await _coordinator.DisconnectAsync(person);
        _time.Advance(DeadlineDecision.ReconnectGraceWindow);
        var events = await _coordinator.ProcessDeadlinesAsync(session.RoomCode);

        Assert.Contains(events, e => e is GameEnded { WinnerId: null });
        Assert.Equal(GamePhase.Abandoned, session.Phase);
        Assert.Contains(session.Id, _storedSessions.Abandoned);
        Assert.False(_registry.TryGet(session.RoomCode, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SoloGame_WhenThePersonLeaves_EndsAndTheRoomIsRemoved(bool paused)
    {
        var (session, person, _) = await SoloBotTurnAsync();
        if (paused)
        {
            await _coordinator.PauseGameAsync(person);
        }

        var result = await _coordinator.LeaveRoomAsync(person);

        Assert.True(result.Left);
        Assert.Contains(result.Events, e => e is GameEnded { WinnerId: null });
        Assert.Equal(GamePhase.Abandoned, session.Phase);
        Assert.Contains(session.Id, _storedSessions.Abandoned);
        Assert.False(_registry.TryGet(session.RoomCode, out _));
    }

    [Fact]
    public async Task SoloGame_WhenThePersonLeavesTheResults_TheRoomIsRemoved()
    {
        var (session, person) = await SoloLobbyAsync();
        await PlaySoloToTheEndAsync(session, person);

        Assert.True((await _coordinator.LeaveRoomAsync(person)).Left);

        Assert.False(_registry.TryGet(session.RoomCode, out _));
    }

    [Fact]
    public async Task SoloGame_TheBotNeverBecomesHost_EvenWithThePersonAway()
    {
        var (session, person, bot) = await SoloBotTurnAsync();

        var events = await _coordinator.DisconnectAsync(person);

        Assert.DoesNotContain(events, e => e is HostChanged changed && changed.PlayerId == bot.Id);
        Assert.NotEqual(bot.Id, session.HostSeatId);
    }

    [Fact]
    public async Task SoloGame_ReturnToLobby_KeepsTheBotWithAFreshSeat_SoItCanPlayAgain()
    {
        var (session, person) = await SoloLobbyAsync();
        var oldBot = session.Players.Single(player => player.IsBot);
        await PlaySoloToTheEndAsync(session, person);

        Assert.IsType<ReturnedToLobby>(Assert.Single(await _coordinator.ReturnToLobbyAsync(person)));

        Assert.True(session.IsSolo);
        Assert.Equal(2, session.Players.Count);
        var bot = session.Players.Single(player => player.IsBot);
        Assert.NotEqual(oldBot.Id, bot.Id);
        Assert.Empty(bot.Timeline.Cards);
        var personSeat = session.Players.Single(player => !player.IsBot);
        Assert.True(bot.TurnOrder > personSeat.TurnOrder);
        Assert.Equal(personSeat.Id, session.HostSeatId);

        var again = await AttachAsync(session, personSeat, "conn-again");
        Assert.IsType<GameStarted>(Assert.Single(await _coordinator.StartGameAsync(again)));
    }
}
