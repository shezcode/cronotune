using Hitster.Domain.Entities;

namespace Hitster.Domain.Tests.TestData;

internal static class Players
{
    public static GamePlayer Seated(int turnOrder, bool isConnected = true) =>
        new(userId: null, guestId: Guid.NewGuid()) { TurnOrder = turnOrder, IsConnected = isConnected };
}
