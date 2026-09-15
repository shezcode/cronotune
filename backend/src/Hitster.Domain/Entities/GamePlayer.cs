namespace Hitster.Domain.Entities;

public class GamePlayer
{
    public GamePlayer(Guid? userId, Guid? guestId)
    {
        // spec.md §4.3: a seat belongs to exactly one identity, a registered user or a guest.
        if ((userId is null) == (guestId is null))
        {
            throw new ArgumentException("A player must have exactly one of userId or guestId.");
        }

        UserId = userId;
        GuestId = guestId;
    }

    // The seat's own id, distinct from the durable user/guest identity: the same guest can hold seats in
    // different rooms, and events such as PlacementLocked refer to the seat (spec.md §7.2).
    public Guid Id { get; } = Guid.NewGuid();

    public Guid? UserId { get; }

    public Guid? GuestId { get; }

    public required int TurnOrder { get; init; }

    public bool IsConnected { get; set; } = true;

    public Timeline Timeline { get; } = new();

    public int Tokens { get; private set; }
}
