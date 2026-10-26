using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;

namespace Cronotune.Api.Tests.Game;

// The turn loop's structure (spec.md §7.3): BetweenTurns → TurnStarted → AwaitingPlacement → BetweenTurns or Ended.
// Guessing, placement and skips are chunk 7's.
public sealed class RoundStateMachineTests
{
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero));
    private readonly RoundStateMachine _rounds;

    public RoundStateMachineTests()
    {
        _rounds = new RoundStateMachine(_time);
    }

    private static Track TrackFrom(int year) => new()
    {
        Id = Guid.NewGuid(),
        SpotifyId = Guid.NewGuid().ToString("N"),
        DeezerId = year,
        Title = $"Song of {year}",
        Artist = "Artist",
        ReleaseYear = year,
        YearSource = YearSource.Deezer,
    };

    // A started game as StartGame leaves it: BetweenTurns, round 0, one starting card each.
    private GameSession StartedGame(int seats = 3, int targetCards = 10)
    {
        var session = new GameSession
        {
            RoomCode = RoomCode.Generate(),
            DeckId = Guid.NewGuid(),
            TargetCards = targetCards,
            CreatorIdentityId = Guid.NewGuid(),
        };
        for (var i = 0; i < seats; i++)
        {
            Assert.True(session.TrySeat(i == 0 ? session.CreatorIdentityId : Guid.NewGuid(), isGuest: true, $"P{i}", out _));
        }

        session.DrawPile = new DrawPile(Enumerable.Range(1950, 40).Select(TrackFrom), new Random(1));
        foreach (var player in session.Players)
        {
            player.Timeline.AddCard(session.DrawPile.Draw());
        }

        session.Phase = GamePhase.BetweenTurns;
        session.PhaseDeadline = _time.GetUtcNow() + RoundStateMachine.BetweenTurnsPause;
        return session;
    }

    private static List<GamePlayer> InTurnOrder(GameSession session) =>
        [.. session.Players.OrderBy(player => player.TurnOrder)];

    // ---------------------------------------------------------------- BeginTurn

    [Fact]
    public void BeginTurn_First_GivesTheTurnToTheLowestTurnOrder()
    {
        var session = StartedGame();
        var pileBefore = session.DrawPile!.Count;
        _time.Advance(RoundStateMachine.BetweenTurnsPause);

        var started = _rounds.BeginTurn(session);

        var first = InTurnOrder(session)[0];
        Assert.Equal(GamePhase.AwaitingPlacement, session.Phase);
        Assert.Equal(first.Id, session.ActivePlayerId);
        Assert.Equal(1, session.RoundNumber);
        Assert.NotNull(session.RoundId);
        Assert.NotNull(session.CurrentTrack);
        Assert.Equal(pileBefore - 1, session.DrawPile.Count);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromSeconds(45), session.PhaseDeadline);
        Assert.Equal(new TurnStarted(session.RoundId!.Value, first.Id, 1, _time.GetUtcNow() + TimeSpan.FromSeconds(45)), started);
        Assert.Equal(Audience.Room, started.Audience);
    }

    [Fact]
    public void BeginTurn_GivesEachTurnAFreshRoundIdAndTrack()
    {
        var session = StartedGame();
        var first = _rounds.BeginTurn(session);
        var firstTrack = session.CurrentTrack;
        _rounds.EndTurn(session, cardAwarded: false);

        var second = _rounds.BeginTurn(session);

        Assert.NotEqual(first.RoundId, second.RoundId);
        Assert.Equal(2, second.RoundNumber);
        Assert.NotSame(firstTrack, session.CurrentTrack);
    }

    [Fact]
    public void TurnStarted_CarriesNothingAboutTheTrack()
    {
        // spec.md §7.2: RoundResolved is the first moment the track's identity reaches a client.
        var parameters = typeof(TurnStarted).GetConstructors().Single().GetParameters().Select(parameter => parameter.Name);

        Assert.Equal(["RoundId", "ActivePlayerId", "RoundNumber", "DeadlineUtc"], parameters);
    }

    [Fact]
    public void BeginTurn_WhenTheLastActivePlayerHasNoSeat_IsRejected()
    {
        // Only the first turn goes to the lowest turn order; later ones never silently restart there.
        var session = StartedGame();
        session.ActivePlayerId = Guid.NewGuid();

        Assert.Throws<InvalidOperationException>(() => _rounds.BeginTurn(session));
        Assert.Equal(GamePhase.BetweenTurns, session.Phase);
    }

    [Theory]
    [InlineData(GamePhase.Lobby)]
    [InlineData(GamePhase.AwaitingPlacement)]
    [InlineData(GamePhase.Ended)]
    public void BeginTurn_OutsideBetweenTurns_IsRejected(GamePhase phase)
    {
        var session = StartedGame();
        session.Phase = phase;

        Assert.Throws<InvalidOperationException>(() => _rounds.BeginTurn(session));
        Assert.Equal(phase, session.Phase);
        Assert.Equal(0, session.RoundNumber);
        Assert.Null(session.CurrentTrack);
    }

    // ---------------------------------------------------------------- EndTurn

    [Fact]
    public void EndTurn_WithoutAWinner_PausesFiveSecondsAndTheNextTurnGoesToTheNextPlayer()
    {
        var session = StartedGame();
        var players = InTurnOrder(session);
        _rounds.BeginTurn(session);
        _time.Advance(TimeSpan.FromSeconds(20));

        var events = _rounds.EndTurn(session, cardAwarded: false);

        Assert.Empty(events);
        Assert.Equal(GamePhase.BetweenTurns, session.Phase);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromSeconds(5), session.PhaseDeadline);
        Assert.Null(session.CurrentTrack);

        _time.Advance(RoundStateMachine.BetweenTurnsPause);
        Assert.Equal(players[1].Id, _rounds.BeginTurn(session).ActivePlayerId);
    }

    [Fact]
    public void Turns_PassInTurnOrderAndWrapAround()
    {
        var session = StartedGame(seats: 3);
        var players = InTurnOrder(session);

        var active = new List<Guid>();
        for (var turn = 0; turn < 7; turn++)
        {
            active.Add(_rounds.BeginTurn(session).ActivePlayerId);
            _rounds.EndTurn(session, cardAwarded: false);
        }

        Assert.Equal(
            [players[0].Id, players[1].Id, players[2].Id, players[0].Id, players[1].Id, players[2].Id, players[0].Id],
            active);
        Assert.Equal(7, session.RoundNumber);
    }

    [Fact]
    public void EndTurn_WithTheCardAwarded_PutsTheTrackOnTheActivePlayersTimeline()
    {
        var session = StartedGame();
        _rounds.BeginTurn(session);
        var active = session.FindSeat(session.ActivePlayerId!.Value)!;
        var track = session.CurrentTrack!;

        _rounds.EndTurn(session, cardAwarded: true);

        Assert.Equal(2, active.Timeline.Cards.Count);
        Assert.Contains(track, active.Timeline.Cards);
        Assert.All(session.Players.Where(player => player != active), player => Assert.Single(player.Timeline.Cards));
    }

    [Fact]
    public void EndTurn_WithoutTheCard_DiscardsIt()
    {
        var session = StartedGame();
        _rounds.BeginTurn(session);
        var active = session.FindSeat(session.ActivePlayerId!.Value)!;
        var pile = session.DrawPile!.Count;

        _rounds.EndTurn(session, cardAwarded: false);

        Assert.Single(active.Timeline.Cards);
        // A wrong card is discarded, not returned to the pile (spec.md §2.1).
        Assert.Equal(pile, session.DrawPile.Count);
    }

    [Fact]
    public void EndTurn_WhenTheActivePlayerReachesTheTarget_EndsTheGame()
    {
        var session = StartedGame(targetCards: 2);
        _rounds.BeginTurn(session);
        var winner = session.ActivePlayerId!.Value;

        var events = _rounds.EndTurn(session, cardAwarded: true);

        Assert.Equal(GamePhase.Ended, session.Phase);
        Assert.Null(session.PhaseDeadline);
        var ended = Assert.IsType<GameEnded>(Assert.Single(events));
        Assert.Equal(Audience.Room, ended.Audience);
        Assert.Equal(winner, ended.WinnerId);
        Assert.Equal(session.Players.Count, ended.FinalStandings.Count);
        Assert.Equal(winner, ended.FinalStandings[0].PlayerId);
        Assert.Equal(2, ended.FinalStandings[0].Cards);

        // An ended game never starts another turn.
        Assert.Throws<InvalidOperationException>(() => _rounds.BeginTurn(session));
    }

    [Fact]
    public void EndTurn_ChecksOnlyTheActivePlayer()
    {
        // Only the active player can gain a card (spec.md §2.1, challenges deferred), so a non-active player already
        // at the target is not a winner found by EndTurn.
        var session = StartedGame(targetCards: 2);
        _rounds.BeginTurn(session);
        var other = session.Players.First(player => player.Id != session.ActivePlayerId);
        other.Timeline.AddCard(TrackFrom(2001));

        var events = _rounds.EndTurn(session, cardAwarded: false);

        Assert.Empty(events);
        Assert.Equal(GamePhase.BetweenTurns, session.Phase);
    }

    // Drains the pile so the turn in progress has drawn its last track.
    private static void DrainPile(GameSession session)
    {
        while (session.DrawPile!.Count > 0)
        {
            session.DrawPile.Draw();
        }
    }

    [Fact]
    public void EndTurn_WhenTheDrawPileIsEmpty_EndsTheGameWithTheMostCardsWinning()
    {
        // Deck exhaustion (step 7.4's default): wrong cards are discarded, so a long game can drain the pile.
        var session = StartedGame(seats: 3);
        var players = InTurnOrder(session);
        players[2].Timeline.AddCard(TrackFrom(2001));
        _rounds.BeginTurn(session);
        DrainPile(session);

        var events = _rounds.EndTurn(session, cardAwarded: false);

        Assert.Equal(GamePhase.Ended, session.Phase);
        Assert.Null(session.PhaseDeadline);
        var ended = Assert.IsType<GameEnded>(Assert.Single(events));
        Assert.Equal(players[2].Id, ended.WinnerId);
        Assert.Equal(players[2].Id, ended.FinalStandings[0].PlayerId);
    }

    [Fact]
    public void EndTurn_WhenTheDrawPileIsEmptyAndTheMostCardsAreTied_EndsTheGameWithNoWinner()
    {
        var session = StartedGame(seats: 3);
        var players = InTurnOrder(session);
        players[1].Timeline.AddCard(TrackFrom(2001));
        players[2].Timeline.AddCard(TrackFrom(2002));
        _rounds.BeginTurn(session);
        DrainPile(session);

        var ended = Assert.IsType<GameEnded>(Assert.Single(_rounds.EndTurn(session, cardAwarded: false)));

        Assert.Null(ended.WinnerId);
        Assert.Equal(GamePhase.Ended, session.Phase);
    }

    [Fact]
    public void EndTurn_WhenTheLastTrackWinsTheGame_NamesTheActivePlayer()
    {
        // Reaching the target wins outright, even on the last track and against a tie on cards.
        var session = StartedGame(seats: 2, targetCards: 2);
        _rounds.BeginTurn(session);
        var active = session.ActivePlayerId!.Value;
        session.Players.First(player => player.Id != active).Timeline.AddCard(TrackFrom(2001));
        DrainPile(session);

        var ended = Assert.IsType<GameEnded>(Assert.Single(_rounds.EndTurn(session, cardAwarded: true)));

        Assert.Equal(active, ended.WinnerId);
    }

    [Theory]
    [InlineData(GamePhase.Lobby)]
    [InlineData(GamePhase.BetweenTurns)]
    [InlineData(GamePhase.Ended)]
    public void EndTurn_OutsideAwaitingPlacement_IsRejected(GamePhase phase)
    {
        var session = StartedGame();
        session.Phase = phase;
        var deadline = session.PhaseDeadline;

        Assert.Throws<InvalidOperationException>(() => _rounds.EndTurn(session, cardAwarded: true));
        Assert.Equal(phase, session.Phase);
        Assert.Equal(deadline, session.PhaseDeadline);
        Assert.All(session.Players, player => Assert.Single(player.Timeline.Cards));
    }
}
