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
    public async Task Bot_StaysSeatedInAGame_PastTheGraceWindow_AndItsTurnsArePlacedAtTheDeadline_ToTheEnd()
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
            // Nobody places for either seat: the deadline does, after a turn longer than the grace window.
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
}
