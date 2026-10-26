using Cronotune.Application.Game;
using Cronotune.Domain.ValueObjects;
using Cronotune.Domain.Rules;
using Microsoft.AspNetCore.SignalR;

namespace Cronotune.Api.Hubs;

// spec.md §7.1. Thin: the coordinator decides and publishes; the hub only keeps SignalR groups in step with it. The
// only state kept here is which seat this connection attached to at JoinRoom, so every later call acts for that seat
// and never for an id the client sent. The fallback authorization policy (Program.cs) already requires a token.
public sealed class GameHub(GameCoordinator coordinator, IGameEventPublisher publisher) : Hub
{
    public const string Path = "/hubs/game";

    private static readonly object SeatKey = new();

    public sealed record JoinRoomRequest(string RoomCode);

    public sealed record SetDisplayNameRequest(string? DisplayName);

    public sealed record SetReadyRequest(bool Ready);

    public sealed record SetAudioModeRequest(string? Mode);

    public sealed record SetDeckRequest(Guid? DeckId);

    public sealed record SetTurnDurationRequest(int? Seconds);

    public sealed record SetTargetCardsRequest(int? TargetCards);

    public sealed record SubmitGuessRequest(string? Title, string? Artist);

    public sealed record SubmitPlacementRequest(int? LowerBoundYear, int? UpperBoundYear);

    public static string GroupName(RoomCode roomCode) => roomCode.Value;

    // The seat this connection attached to, or null before JoinRoom.
    private SeatConnection? AttachedSeat =>
        Context.Items.TryGetValue(SeatKey, out var seat) ? (SeatConnection?)seat : null;

    public async Task JoinRoom(JoinRoomRequest request)
    {
        if (!RoomCode.TryParse(request.RoomCode, out var roomCode))
        {
            await TellCallerAsync(new GameError(GameErrorCodes.NoSuchSeat, "There is no such room."));
            return;
        }

        // A connection holds one seat: moving to another room lets go of the one it had.
        if (AttachedSeat is { } previous && previous.RoomCode != roomCode)
        {
            await coordinator.DisconnectAsync(previous);
            await DetachAsync(previous);
        }

        // In the group before attaching, so no room event published after the attach can miss this connection.
        var group = GroupName(roomCode);
        await Groups.AddToGroupAsync(Context.ConnectionId, group);
        var result = await coordinator.JoinRoomAsync(roomCode, Context.User!.IdentityId(), Context.ConnectionId);
        if (result.Attached is { } attached)
        {
            Context.Items[SeatKey] = attached;
            if (result.ReplacedConnectionId is { } replaced)
            {
                await Groups.RemoveFromGroupAsync(replaced, group);
            }
        }
        else if (AttachedSeat is null)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, group);
        }
    }

    public Task SetDisplayName(SetDisplayNameRequest? request) =>
        AsAttachedSeatAsync(seat => coordinator.SetDisplayNameAsync(seat, request?.DisplayName));

    public Task SetReady(SetReadyRequest request) =>
        AsAttachedSeatAsync(seat => coordinator.SetReadyAsync(seat, request.Ready));

    // The mode travels as its name, like every enum on the wire; a number or an unknown name is refused.
    public Task SetAudioMode(SetAudioModeRequest? request) =>
        Enum.TryParse<AudioMode>(request?.Mode, out var mode) && Enum.GetName(mode) == request!.Mode
            ? AsAttachedSeatAsync(seat => coordinator.SetAudioModeAsync(seat, mode))
            : TellCallerAsync(new GameError(GameErrorCodes.InvalidAudioMode, "Choose AllDevices or ActivePlayerOnly."));

    public Task SetDeck(SetDeckRequest? request) =>
        request?.DeckId is { } deckId
            ? AsAttachedSeatAsync(seat => coordinator.SetDeckAsync(seat, deckId))
            : TellCallerAsync(new GameError(GameErrorCodes.InvalidDeck, "Choose one of the decks on offer."));

    public Task SetTurnDuration(SetTurnDurationRequest? request) =>
        request?.Seconds is { } seconds && GameSession.TurnDurationPresets.Contains(seconds)
            ? AsAttachedSeatAsync(seat => coordinator.SetTurnDurationAsync(seat, seconds))
            : TellCallerAsync(new GameError(GameErrorCodes.InvalidTurnDuration, "Choose 30, 45, 60 or 90 seconds."));

    public Task SetTargetCards(SetTargetCardsRequest? request) =>
        request?.TargetCards is { } targetCards && GameSession.TargetCardsPresets.Contains(targetCards)
            ? AsAttachedSeatAsync(seat => coordinator.SetTargetCardsAsync(seat, targetCards))
            : TellCallerAsync(new GameError(GameErrorCodes.InvalidTargetCards, "Choose 5, 10, 15 or 20 cards."));

    public Task SubmitGuess(SubmitGuessRequest? request)
    {
        // Validate before entering the game rules or normalising untrusted free text.
        if (request is null || string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Artist)
            || request.Title.Length > GuessMatcher.MaxGuessLength || request.Artist.Length > GuessMatcher.MaxGuessLength)
        {
            return TellCallerAsync(new GameError(GameErrorCodes.InvalidGuess,
                $"Title and artist must each contain 1–{GuessMatcher.MaxGuessLength} characters."));
        }

        return AsAttachedSeatAsync(seat => coordinator.SubmitGuessAsync(seat, request.Title, request.Artist));
    }

    public Task SubmitPlacement(SubmitPlacementRequest? request)
    {
        if (request is null || request.LowerBoundYear > request.UpperBoundYear)
        {
            return TellCallerAsync(new GameError(GameErrorCodes.InvalidPlacement, "Submit a valid year interval."));
        }

        return AsAttachedSeatAsync(seat => coordinator.SubmitPlacementAsync(seat,
            new YearInterval(request.LowerBoundYear, request.UpperBoundYear)));
    }

    // An unconfirmed pick: the deadline places the card there unless SubmitPlacement locks another first.
    public Task SelectPlacement(SubmitPlacementRequest? request)
    {
        if (request is null || request.LowerBoundYear > request.UpperBoundYear)
        {
            return TellCallerAsync(new GameError(GameErrorCodes.InvalidPlacement, "Submit a valid year interval."));
        }

        return AsAttachedSeatAsync(seat => coordinator.SelectPlacementAsync(seat,
            new YearInterval(request.LowerBoundYear, request.UpperBoundYear)));
    }

    public Task UseSkipToken() => AsAttachedSeatAsync(seat => coordinator.UseSkipTokenAsync(seat));

    public Task PauseGame() => AsAttachedSeatAsync(seat => coordinator.PauseGameAsync(seat));

    public Task ResumeGame() => AsAttachedSeatAsync(seat => coordinator.ResumeGameAsync(seat));

    public Task StartGame() => AsAttachedSeatAsync(seat => coordinator.StartGameAsync(seat));

    // Every connection stays in the room's group; each attaches to its new seat with its next JoinRoom.
    public Task ReturnToLobby() => AsAttachedSeatAsync(seat => coordinator.ReturnToLobbyAsync(seat));

    public Task LeaveRoom() => AsAttachedSeatAsync(async seat =>
    {
        // The room, this connection included, has heard PlayerLeft by now.
        if ((await coordinator.LeaveRoomAsync(seat)).Left)
        {
            await DetachAsync(seat);
        }
    });

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (AttachedSeat is { } seat)
        {
            await coordinator.DisconnectAsync(seat);
        }

        await base.OnDisconnectedAsync(exception);
    }

    private async Task AsAttachedSeatAsync(Func<SeatConnection, Task> action)
    {
        if (AttachedSeat is { } seat)
        {
            await action(seat);
        }
        else
        {
            await TellCallerAsync(new GameError(GameErrorCodes.NoSuchSeat, "Join a room first."));
        }
    }

    private Task TellCallerAsync(GameError error) => publisher.PublishAsync(null, Context.ConnectionId, [error]);

    private async Task DetachAsync(SeatConnection seat)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(seat.RoomCode));
        Context.Items.Remove(SeatKey);
    }
}
