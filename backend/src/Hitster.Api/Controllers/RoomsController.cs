using Hitster.Application.Abstractions;
using Hitster.Application.Game;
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
