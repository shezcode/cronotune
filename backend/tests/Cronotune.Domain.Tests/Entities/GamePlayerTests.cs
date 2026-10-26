using Cronotune.Domain.Entities;

namespace Cronotune.Domain.Tests.Entities;

public class GamePlayerTests
{
    private static readonly Guid SomeId = Guid.Parse("7f1c2a44-5b0e-4d7a-9c3e-2a8f6b1d0e55");

    [Fact]
    public void Constructor_WithBothUserIdAndGuestId_Throws()
    {
        Assert.Throws<ArgumentException>(() => new GamePlayer(userId: SomeId, guestId: SomeId) { DisplayName = "Name", TurnOrder = 0 });
    }

    [Fact]
    public void Constructor_WithNeitherUserIdNorGuestId_Throws()
    {
        Assert.Throws<ArgumentException>(() => new GamePlayer(userId: null, guestId: null) { DisplayName = "Name", TurnOrder = 0 });
    }

    [Fact]
    public void Constructor_WithOnlyAUserId_CreatesARegisteredPlayer()
    {
        var player = new GamePlayer(userId: SomeId, guestId: null) { DisplayName = "Name", TurnOrder = 0 };

        Assert.Equal(SomeId, player.UserId);
        Assert.Null(player.GuestId);
    }

    [Fact]
    public void Constructor_WithOnlyAGuestId_CreatesAGuestPlayer()
    {
        var player = new GamePlayer(userId: null, guestId: SomeId) { DisplayName = "Name", TurnOrder = 0 };

        Assert.Null(player.UserId);
        Assert.Equal(SomeId, player.GuestId);
    }

    [Fact]
    public void IdentityId_IsTheUserIdOfARegisteredPlayerAndTheGuestIdOfAGuest()
    {
        var registered = new GamePlayer(userId: SomeId, guestId: null) { DisplayName = "Name", TurnOrder = 0 };
        var guest = new GamePlayer(userId: null, guestId: SomeId) { DisplayName = "Name", TurnOrder = 0 };

        Assert.Equal(SomeId, registered.IdentityId);
        Assert.Equal(SomeId, guest.IdentityId);
    }

    [Fact]
    public void NewPlayer_IsNotReady()
    {
        Assert.False(new GamePlayer(userId: null, guestId: SomeId) { DisplayName = "Name", TurnOrder = 0 }.IsReady);
    }

    [Fact]
    public void NewPlayer_StartsConnectedWithNoTokensAndAnEmptyTimeline()
    {
        var player = new GamePlayer(userId: null, guestId: SomeId) { DisplayName = "Name", TurnOrder = 0 };

        Assert.True(player.IsConnected);
        Assert.Equal(0, player.Tokens);
        Assert.Empty(player.Timeline.Cards);
    }

    [Fact]
    public void NewPlayer_GetsAUniqueNonEmptyId()
    {
        // Same guest identity on purpose: the seat id is per seat, not per person.
        var first = new GamePlayer(userId: null, guestId: SomeId) { DisplayName = "Name", TurnOrder = 0 };
        var second = new GamePlayer(userId: null, guestId: SomeId) { DisplayName = "Name", TurnOrder = 1 };

        Assert.NotEqual(Guid.Empty, first.Id);
        Assert.NotEqual(first.Id, second.Id);
    }
}
