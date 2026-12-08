using Cronotune.Application.Abstractions;
using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Domain.Rules;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Cronotune.Domain.ValueObjects;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Cronotune.Api.Controllers;

[ApiController]
[Route("api/rooms")]
public sealed class RoomsController(
    IDeckRepository decks,
    IGameSessionRepository storedSessions,
    GameSessionRegistry liveSessions,
    VisitorMetrics metrics) : ControllerBase
{
    public const int MinimumTargetCards = 2;
    public const int MaximumTargetCards = 20;
    public const int DefaultTargetCards = 10;

    public sealed record CreateRoomRequest
    {
        // Omitted, the room starts on the default deck; the host can change it in the lobby.
        public Guid? DeckId { get; init; }

        public int TargetCards { get; init; } = DefaultTargetCards;

        // A Solo game (CONTEXT.md): the Bot is seated once the creator joins, and nobody else can.
        public bool Solo { get; init; }
    }

    public sealed record CreateRoomResponse(string RoomCode, Guid SessionId);

    public sealed record PlayerDto(
        Guid PlayerId, string DisplayName, int TurnOrder, bool IsConnected, bool IsReady, bool IsBot)
    {
        // Like the hub's snapshots, the Bot shows as connected: it is always there to play.
        public static PlayerDto From(GamePlayer player) =>
            new(player.Id, player.DisplayName, player.TurnOrder, player.IsConnected || player.IsBot, player.IsReady,
                player.IsBot);
    }

    public sealed record JoinRoomResponse(
        Guid SessionId, Guid PlayerId, Guid? HostPlayerId, IReadOnlyList<PlayerDto> Players, string AudioMode, Guid DeckId,
        int TurnDurationSeconds, int TargetCards, bool IsSolo);

    public sealed record LobbyDeckDto(Guid Id, string Name, string Region);

    public sealed record LobbyStateResponse(
        string RoomCode,
        Guid SessionId,
        string Status,
        LobbyDeckDto Deck,
        int TargetCards,
        string AudioMode,
        Guid? HostPlayerId,
        IReadOnlyList<PlayerDto> Players,
        int TurnDurationSeconds,
        bool IsSolo);

    // Readable without a seat, so a client can show the lobby before (or instead of) joining.
    [HttpGet("{code}")]
    [EnableRateLimiting(RateLimitPolicies.RoomAccess)]
    public async Task<ActionResult<LobbyStateResponse>> Get(string code, CancellationToken cancellationToken)
    {
        if (!RoomCode.TryParse(code, out var roomCode))
        {
            return NotFound();
        }

        // Read under the room's lock so the roster, host and status are one moment; the deck lookup waits outside it.
        var read = await liveSessions.WithSessionAsync(roomCode, session => Task.FromResult(
            (session.Id, session.DeckId, session.TargetCards, session.AudioMode, session.Phase, session.HostSeatId,
                session.TurnDurationSeconds, session.IsSolo, Players: Roster(session))),
            cancellationToken);
        if (!read.Found)
        {
            return NotFound();
        }

        var lobby = read.Value;
        var deck = await decks.GetByIdAsync(lobby.DeckId, cancellationToken);
        if (deck is null)
        {
            return NotFound();
        }

        return new LobbyStateResponse(
            roomCode.Value,
            lobby.Id,
            StatusName(lobby.Phase),
            new LobbyDeckDto(deck.Id, deck.Name, deck.Region.ToString()),
            lobby.TargetCards,
            lobby.AudioMode.ToString(),
            lobby.HostSeatId,
            lobby.Players,
            lobby.TurnDurationSeconds,
            lobby.IsSolo);
    }

    // spec.md §4.1: the first English deck by name, or the first deck of any region when there is no English one.
    private static Deck? DefaultDeck(IReadOnlyList<Deck> activeByName) =>
        activeByName.FirstOrDefault(deck => deck.Region == Region.EN) ?? activeByName.FirstOrDefault();

    private static IReadOnlyList<PlayerDto> Roster(GameSession session) =>
        [.. session.Players.Select(PlayerDto.From)];

    // The names of the audit trail's game_sessions.status (spec.md §4.3), which clients see as the room's status.
    private static string StatusName(GamePhase phase) => phase switch
    {
        GamePhase.Lobby => "Lobby",
        GamePhase.Ended => "Finished",
        GamePhase.Abandoned => "Abandoned",
        _ => "InProgress",
    };

    public sealed record JoinRoomRequest(string? DisplayName);

    [HttpPost("{code}/join")]
    [EnableRateLimiting(RateLimitPolicies.RoomAccess)]
    public async Task<ActionResult<JoinRoomResponse>> Join(
        string code, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] JoinRoomRequest? request,
        CancellationToken cancellationToken)
    {
        // A malformed code and an unknown one are the same answer: there is no such room.
        if (!RoomCode.TryParse(code, out var roomCode))
        {
            return NotFound();
        }

        var identityId = User.IdentityId();
        var isGuest = User.IsGuest();
        var displayName = User.DisplayName();
        if (request?.DisplayName is { } preferred)
        {
            var normalized = PlayerDisplayName.Normalize(preferred);
            if (normalized is null)
            {
                ModelState.AddModelError(nameof(request.DisplayName), PlayerDisplayName.Requirement);
                return ValidationProblem(ModelState);
            }
            displayName = normalized;
        }

        // Seating and the response share one hold of the room's lock, so the roster is the one the seat joined.
        var joined = await liveSessions.WithSessionAsync(roomCode, session =>
            Task.FromResult(session.TrySeat(identityId, isGuest, displayName, out var seat)
                ? (Response: new JoinRoomResponse(session.Id, seat.Id, session.HostSeatId, Roster(session),
                    session.AudioMode.ToString(), session.DeckId, session.TurnDurationSeconds, session.TargetCards,
                    session.IsSolo), session.IsSolo)
                : (Response: null, session.IsSolo)), cancellationToken);
        if (!joined.Found)
        {
            return NotFound();
        }

        // A full or started room's 409 has no body; a Solo game's names itself so the client can say why.
        return joined.Value.Response is { } response ? response
            : joined.Value.IsSolo ? Conflict(new { Code = GameErrorCodes.SoloGame, Message = "This room is a Solo game." })
            : Conflict();
    }

    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.RoomCreation)]
    public async Task<ActionResult<CreateRoomResponse>> Create(
        CreateRoomRequest request, CancellationToken cancellationToken)
    {
        if (request.TargetCards is < MinimumTargetCards or > MaximumTargetCards)
        {
            ModelState.AddModelError(nameof(request.TargetCards),
                $"Target cards must be between {MinimumTargetCards} and {MaximumTargetCards}.");
            return ValidationProblem(ModelState);
        }

        var deck = request.DeckId is { } deckId
            ? await decks.GetByIdAsync(deckId, cancellationToken)
            : DefaultDeck(await decks.GetActiveDecksAsync(cancellationToken));
        if (deck is not { IsActive: true })
        {
            return NotFound();
        }

        GameSession session;
        while (true)
        {
            var roomCode = RoomCode.Generate();
            if (await storedSessions.RoomCodeExistsAsync(roomCode, cancellationToken))
            {
                continue;
            }

            session = new GameSession
            {
                RoomCode = roomCode,
                DeckId = deck.Id,
                TargetCards = request.TargetCards,
                CreatorIdentityId = User.IdentityId(),
                IsSolo = request.Solo,
            };
            if (liveSessions.TryAdd(session))
            {
                break;
            }
        }

        try
        {
            await storedSessions.CreateAsync(session, cancellationToken);
        }
        catch
        {
            liveSessions.Remove(session.RoomCode);
            throw;
        }

        metrics.RecordRoomCreated();

        return Created($"/api/rooms/{session.RoomCode}",
            new CreateRoomResponse(session.RoomCode.Value, session.Id));
    }
}
