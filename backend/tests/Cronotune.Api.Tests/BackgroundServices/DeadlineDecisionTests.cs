using Cronotune.Application.Game;

namespace Cronotune.Api.Tests.BackgroundServices;

public sealed class DeadlineDecisionTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(-1, DeadlineAction.BeginTurn)]
    [InlineData(0, DeadlineAction.BeginTurn)]
    [InlineData(1, DeadlineAction.None)]
    public void BetweenTurns_BeginsOnlyWhenDeadlineIsReached(int secondsUntilDeadline, DeadlineAction expected)
    {
        Assert.Equal(expected, DeadlineDecision.Evaluate(
            GamePhase.BetweenTurns, Now.AddSeconds(secondsUntilDeadline), Now, Now));
    }
    [Theory]
    [InlineData(-1, DeadlineAction.AutoSubmit)]
    [InlineData(0, DeadlineAction.AutoSubmit)]
    [InlineData(1, DeadlineAction.None)]
    public void AwaitingPlacement_SubmitsOnlyWhenDeadlineIsReached(int secondsUntilDeadline, DeadlineAction expected)
    {
        Assert.Equal(expected, DeadlineDecision.Evaluate(
            GamePhase.AwaitingPlacement, Now.AddSeconds(secondsUntilDeadline), Now, Now));
    }
    [Theory]
    [InlineData(1799, DeadlineAction.None)]
    [InlineData(1800, DeadlineAction.RemoveLobby)]
    [InlineData(1801, DeadlineAction.RemoveLobby)]
    public void Lobby_ExpiresAfterThirtyIdleMinutes(int idleSeconds, DeadlineAction expected)
    {
        Assert.Equal(expected, DeadlineDecision.Evaluate(GamePhase.Lobby, null, Now.AddSeconds(-idleSeconds), Now));
    }

    [Theory]
    [InlineData(GamePhase.BetweenTurns)]
    [InlineData(GamePhase.AwaitingPlacement)]
    public void MissingDeadline_DoesNothing(GamePhase phase)
    {
        Assert.Equal(DeadlineAction.None, DeadlineDecision.Evaluate(phase, null, Now.AddHours(-1), Now));
    }

    [Theory]
    [InlineData(GamePhase.Ended, 1799, DeadlineAction.None)]
    [InlineData(GamePhase.Ended, 1800, DeadlineAction.EvictOver)]
    [InlineData(GamePhase.Abandoned, 1799, DeadlineAction.None)]
    [InlineData(GamePhase.Abandoned, 1800, DeadlineAction.EvictOver)]
    public void EndedOrAbandonedRoom_IsEvictedAfterThirtyIdleMinutes(GamePhase phase, int idleSeconds, DeadlineAction expected)
    {
        Assert.Equal(expected, DeadlineDecision.Evaluate(phase, null, Now.AddSeconds(-idleSeconds), Now));
    }
    [Theory]
    [InlineData(59, false)]
    [InlineData(60, false)]
    [InlineData(61, true)]
    public void UnattachedSeat_ExpiresOnlyAfterSixtySeconds(int ageSeconds, bool expected)
    {
        Assert.Equal(expected, DeadlineDecision.UnattachedSeatExpired(Now.AddSeconds(-ageSeconds), Now));
    }
}
