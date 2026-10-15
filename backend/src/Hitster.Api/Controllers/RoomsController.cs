using System.Diagnostics.CodeAnalysis;
using Hitster.Application.Abstractions;
using Hitster.Application.Game;
using Hitster.Domain.Entities;
using Hitster.Domain.ValueObjects;
using Microsoft.AspNetCore.Mvc;

namespace Hitster.Api.Controllers;

[ApiController]
[Route("api/rooms")]
public sealed class RoomsController(
    IDeckRepository decks,
    IGameSessionRepository storedSessions,
    GameSessionRegistry liveSessions) : ControllerBase
{
    public const int MinimumTargetCards = 2;
    public const int MaximumTargetCards = 20;
    public const int DefaultTargetCards = 10;

    public sealed record CreateRoomRequest
    {
        public Guid DeckId { get; init; }

        public int TargetCards { get; init; } = DefaultTargetCards;
    }

    public sealed record CreateRoomResponse(string RoomCode, Guid SessionId);

    public sealed record PlayerDto(Guid PlayerId, string DisplayName, int TurnOrder, bool IsConnected, bool IsReady)
    {
        public static PlayerDto From(GamePlayer player) =>
            new(player.Id, player.DisplayName, player.TurnOrder, player.IsConnected, player.IsReady);
    }

    public sealed record JoinRoomResponse(
        Guid SessionId, Guid PlayerId, Guid? HostPlayerId, IReadOnlyList<PlayerDto> Players);

    public sealed record LobbyDeckDto(Guid Id, string Name, string Region);

    public sealed record LobbyStateResponse(
        string RoomCode,
        Guid SessionId,
        string Status,
        LobbyDeckDto Deck,
        int TargetCards,
        Guid? HostPlayerId,
        IReadOnlyList<PlayerDto> Players);

    // Readable without a seat, so a client can show the lobby before (or instead of) joining.
    [HttpGet("{code}")]
    public async Task<ActionResult<LobbyStateResponse>> Get(string code, CancellationToken cancellationToken)
    {
        if (!TryFindLive(code, out var session))
        {
            return NotFound();
        }

        var deck = await decks.GetByIdAsync(session.DeckId, cancellationToken);
        if (deck is null)
        {
            return NotFound();
        }

        return new LobbyStateResponse(
            session.RoomCode.Value,
            session.Id,
            StatusName(session.Phase),
            new LobbyDeckDto(deck.Id, deck.Name, deck.Region.ToString()),
            session.TargetCards,
            session.HostSeatId,
            Roster(session));
    }

    // A malformed code and an unknown one are the same answer: there is no such room.
    private bool TryFindLive(string code, [NotNullWhen(true)] out GameSession? session)
    {
        if (RoomCode.TryParse(code, out var roomCode))
        {
            return liveSessions.TryGet(roomCode, out session) && session is not null;
        }

        session = null;
        return false;
    }

    private static IReadOnlyList<PlayerDto> Roster(GameSession session) =>
        [.. session.Players.Select(PlayerDto.From)];

    // The names of the audit trail's game_sessions.status (spec.md §4.3), which clients see as the room's status.
    private static string StatusName(GamePhase phase) => phase switch
    {
        GamePhase.Lobby => "Lobby",
        GamePhase.Ended => "Finished",
        _ => "InProgress",
    };

    [HttpPost("{code}/join")]
    public ActionResult<JoinRoomResponse> Join(string code)
    {
        if (!TryFindLive(code, out var session))
        {
            return NotFound();
        }

        if (!session.TrySeat(User.IdentityId(), User.IsGuest(), User.DisplayName(), out var seat))
        {
            return Conflict();
        }

        return new JoinRoomResponse(session.Id, seat.Id, session.HostSeatId, Roster(session));
    }

    [HttpPost]
    public async Task<ActionResult<CreateRoomResponse>> Create(
        CreateRoomRequest request, CancellationToken cancellationToken)
    {
        if (request.TargetCards is < MinimumTargetCards or > MaximumTargetCards)
        {
            ModelState.AddModelError(nameof(request.TargetCards),
                $"Target cards must be between {MinimumTargetCards} and {MaximumTargetCards}.");
            return ValidationProblem(ModelState);
        }

        var deck = await decks.GetByIdAsync(request.DeckId, cancellationToken);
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

        return Created($"/api/rooms/{session.RoomCode}",
            new CreateRoomResponse(session.RoomCode.Value, session.Id));
    }
}
