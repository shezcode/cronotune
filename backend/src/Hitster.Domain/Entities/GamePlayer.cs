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

    public Guid? UserId { get; }

    public Guid? GuestId { get; }

    public Timeline Timeline { get; } = new();

    public int Tokens { get; private set; }
}
