using Hitster.Domain.Entities;

namespace Hitster.Domain.Tests.Entities;

public class GamePlayerTests
{
    private static readonly Guid SomeId = Guid.Parse("7f1c2a44-5b0e-4d7a-9c3e-2a8f6b1d0e55");

    [Fact]
    public void Constructor_WithBothUserIdAndGuestId_Throws()
    {
        Assert.Throws<ArgumentException>(() => new GamePlayer(userId: SomeId, guestId: SomeId));
    }

    [Fact]
    public void Constructor_WithNeitherUserIdNorGuestId_Throws()
    {
        Assert.Throws<ArgumentException>(() => new GamePlayer(userId: null, guestId: null));
    }

    [Fact]
    public void NewPlayer_StartsWithNoTokensAndAnEmptyTimeline()
    {
        var player = new GamePlayer(userId: null, guestId: SomeId);

        Assert.Equal(0, player.Tokens);
        Assert.Empty(player.Timeline.Cards);
    }

    [Fact]
    public void Constructor_WithOnlyAUserId_CreatesARegisteredPlayer()
    {
        var player = new GamePlayer(userId: SomeId, guestId: null);

        Assert.Equal(SomeId, player.UserId);
        Assert.Null(player.GuestId);
    }

    [Fact]
    public void Constructor_WithOnlyAGuestId_CreatesAGuestPlayer()
    {
        var player = new GamePlayer(userId: null, guestId: SomeId);

        Assert.Null(player.UserId);
        Assert.Equal(SomeId, player.GuestId);
    }
}
