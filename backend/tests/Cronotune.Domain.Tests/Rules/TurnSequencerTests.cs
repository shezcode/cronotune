using Cronotune.Domain.Rules;
using Cronotune.Domain.Tests.TestData;

namespace Cronotune.Domain.Tests.Rules;

public class TurnSequencerTests
{
    [Fact]
    public void Next_ReturnsThePlayerWithTheFollowingTurnOrder()
    {
        var players = new[] { Players.Seated(0), Players.Seated(1), Players.Seated(2) };

        var next = TurnSequencer.Next(currentTurnOrder: 0, players);

        Assert.Same(players[1], next);
    }

    [Fact]
    public void Next_AfterTheLastTurnOrder_WrapsAroundToTheFirst()
    {
        var players = new[] { Players.Seated(0), Players.Seated(1), Players.Seated(2) };

        var next = TurnSequencer.Next(currentTurnOrder: 2, players);

        Assert.Same(players[0], next);
    }

    [Theory]
    [InlineData(1, 3)] // the seat at turn order 2 was removed
    [InlineData(2, 3)] // the current player is the one who was removed
    [InlineData(3, 0)] // wraps across the gap
    public void Next_SkipsGapsLeftByRemovedPlayers(int currentTurnOrder, int expectedTurnOrder)
    {
        // Deliberately unsorted: turn order, not list position, decides who is next.
        var players = new[] { Players.Seated(3), Players.Seated(0), Players.Seated(1) };

        var next = TurnSequencer.Next(currentTurnOrder, players);

        Assert.Equal(expectedTurnOrder, next.TurnOrder);
    }

    [Theory]
    [InlineData(0, 1)] // the next seat is disconnected
    [InlineData(2, 0)] // wrapping around onto a disconnected seat
    public void Next_DoesNotSkipADisconnectedPlayer(int currentTurnOrder, int disconnectedTurnOrder)
    {
        // spec.md §7.6: a disconnected player keeps their seat; their turn resolves via the placement timeout.
        var players = new[] { 0, 1, 2 }
            .Select(order => Players.Seated(order, isConnected: order != disconnectedTurnOrder))
            .ToArray();

        var next = TurnSequencer.Next(currentTurnOrder, players);

        Assert.Equal(disconnectedTurnOrder, next.TurnOrder);
    }

    [Fact]
    public void NextHost_IsTheConnectedPlayerWithTheLowestTurnOrder()
    {
        var players = new[] { Players.Seated(2), Players.Seated(0, isConnected: false), Players.Seated(1) };

        var host = TurnSequencer.NextHost(players);

        Assert.Equal(1, host?.TurnOrder);
    }

    [Fact]
    public void NextHost_WhenNobodyIsConnected_IsNull()
    {
        var players = new[] { Players.Seated(0, isConnected: false), Players.Seated(1, isConnected: false) };

        Assert.Null(TurnSequencer.NextHost(players));
    }
}
