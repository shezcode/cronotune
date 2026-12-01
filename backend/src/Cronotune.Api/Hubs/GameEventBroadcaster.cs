using Cronotune.Application.Game;
using Cronotune.Domain.ValueObjects;
using Microsoft.AspNetCore.SignalR;

namespace Cronotune.Api.Hubs;

// Sends GameCoordinator's events over SignalR (spec.md §7.2), in order. Each payload is projected field by field, so
// nothing reaches a client unless it is named here; check §7.2's RoundResolved rule before adding a field. Every
// payload with an absolute instant also carries ServerNowUtc, stamped as it is projected, so a client whose own
// clock is off can still count down to it.
public sealed class GameEventBroadcaster(IHubContext<GameHub> hub, TimeProvider time) : IGameEventPublisher
{
    // roomCode may be null only when every event is for a single connection.
    public async Task PublishAsync(RoomCode? roomCode, string? callerConnectionId, IReadOnlyList<GameEvent> events)
    {
        foreach (var gameEvent in events)
        {
            var clients = gameEvent.Audience.Kind switch
            {
                AudienceKind.Room => hub.Clients.Group(GameHub.GroupName(
                    roomCode ?? throw new InvalidOperationException($"{gameEvent.GetType().Name} needs a room."))),
                AudienceKind.Caller => hub.Clients.Client(
                    callerConnectionId ?? throw new InvalidOperationException($"{gameEvent.GetType().Name} needs a caller.")),
                AudienceKind.Connection => hub.Clients.Client(gameEvent.Audience.ConnectionId!),
                _ => throw new InvalidOperationException($"Unknown audience {gameEvent.Audience.Kind}."),
            };
            await clients.SendAsync(gameEvent.GetType().Name, Payload(gameEvent));
        }
    }

    private object Payload(GameEvent gameEvent) => gameEvent switch
    {
        PlayerJoined joined => new { joined.PlayerId, joined.DisplayName, joined.TurnOrder },
        PlayerLeft left => new { left.PlayerId },
        RoomClosed => new { },
        PlayerConnectionChanged changed => new { changed.PlayerId, changed.IsConnected },
        PlayerNameChanged changed => new { changed.PlayerId, changed.DisplayName },
        PlayerReadyChanged changed => new { changed.PlayerId, changed.Ready },
        HostChanged changed => new { changed.PlayerId },
        AudioModeChanged changed => new { Mode = changed.Mode.ToString() },
        DeckChanged changed => new { changed.DeckId },
        TurnDurationChanged changed => new { changed.Seconds },
        TargetCardsChanged changed => new { changed.TargetCards },
        GameStarted started => new
        {
            Players = started.Players.Select(player => new
            {
                player.PlayerId, player.DisplayName, player.TurnOrder, player.IsConnected, player.IsReady, player.IsBot,
            }),
            started.TurnOrder,
            started.HostPlayerId,
            StartingCards = started.StartingCards.Select(dealt => new
            {
                dealt.PlayerId,
                Card = new { dealt.Card.Title, dealt.Card.Artist, dealt.Card.ReleaseYear },
            }),
        },
        TurnStarted started => new
        {
            started.RoundId, started.ActivePlayerId, started.RoundNumber, started.DeadlineUtc, ServerNowUtc = time.GetUtcNow(),
        },
        GameEnded ended => new
        {
            ended.WinnerId,
            FinalStandings = ended.FinalStandings.Select(standing => new { standing.PlayerId, standing.Cards, standing.FinalRank }),
        },
        AudioReady audio => new { audio.AudioToken },
        DeadlineChanged changed => new { changed.DeadlineUtc, ServerNowUtc = time.GetUtcNow() },
        GamePaused paused => new { paused.PausedAtUtc, ServerNowUtc = time.GetUtcNow() },
        GameResumed => new { },
        PlacementLocked locked => new { locked.PlayerId, locked.LowerBoundYear, locked.UpperBoundYear },
        RoundResolved resolved => new
        {
            resolved.RoundId,
            Track = new { resolved.Track.Title, resolved.Track.Artist, resolved.Track.ReleaseYear },
            Outcome = resolved.Outcome.ToString(),
            resolved.AwardedToPlayerId,
            resolved.TokenAwarded,
        },
        TimelineChanged changed => new
        {
            changed.PlayerId,
            Cards = changed.Cards.Select(card => new { card.Title, card.Artist, card.ReleaseYear }),
        },
        TokensChanged changed => new { changed.PlayerId, changed.Tokens },
        GameState state => new
        {
            Players = state.Players.Select(player => new
            {
                player.PlayerId, player.DisplayName, player.TurnOrder, player.IsConnected, player.IsReady, player.IsBot,
            }),
            state.TurnOrder,
            state.HostPlayerId,
            state.Tokens,
            Timelines = state.Timelines.Select(timeline => new
            {
                timeline.PlayerId,
                Cards = timeline.Cards.Select(card => new { card.Title, card.Artist, card.ReleaseYear }),
            }),
            CurrentRound = state.CurrentRound is { } round
                ? new { round.ActivePlayerId, round.RoundNumber, round.DeadlineUtc }
                : null,
            state.AudioToken,
            AudioMode = state.AudioMode.ToString(),
            state.DeckId,
            state.TurnDurationSeconds,
            state.TargetCards,
            state.PausedAtUtc,
            state.IsSolo,
            ServerNowUtc = time.GetUtcNow(),
        },
        ReturnedToLobby => new { },
        GameError error => new { error.Code, error.Message },
        _ => throw new InvalidOperationException($"No wire shape for {gameEvent.GetType().Name}."),
    };
}
