namespace Cronotune.Domain.Entities;

public class GamePlayer
{
    public const int MaxTokens = 3;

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

    // The durable identity this seat belongs to: the user id or the guest id (CONTEXT.md "Identity id").
    public Guid IdentityId => UserId ?? GuestId!.Value;

    public required string DisplayName { get; set; }

    public required int TurnOrder { get; init; }

    public bool IsConnected { get; set; } = true;

    // A Seat the server plays itself (CONTEXT.md "Bot"). It never holds a connection, so IsConnected stays false and
    // the rules that count connected Seats (Empty game, Host passing) never count it.
    public bool IsBot { get; init; }

    // Lobby only (spec.md §7.1 SetReady); meaningless once the game starts.
    public bool IsReady { get; set; }

    public Timeline Timeline { get; } = new();

    // Per-game aggregates; starting cards and skipped tracks are not placements.
    public int CardsPlaced { get; private set; }

    public int CardsCorrect { get; private set; }

    public int TokensEarned { get; private set; }

    public void RecordPlacement(bool correct)
    {
        CardsPlaced++;
        if (correct)
        {
            CardsCorrect++;
        }
    }

    // Token rules live on the player rather than in a separate rules class so the private setter can guard
    // the 0..MaxTokens range.
    public int Tokens { get; private set; }

    // spec.md §2.3: earned by naming title and artist. Holding is capped, so an award at the cap adds nothing;
    // the result tells the caller whether a token was actually added.
    public bool AwardToken()
    {
        if (Tokens >= MaxTokens)
        {
            return false;
        }

        Tokens++;
        TokensEarned++;
        return true;
    }

    // spec.md §2.3: a skip costs one token, at most once per TURN. A skip draws a fresh track within the same
    // turn, so the flag must be scoped to the turn, not to the track or round, or a player holding several
    // tokens could skip repeatedly. The caller owns that flag; a refusal is a normal outcome, not an error.
    public bool TrySpendTokenToSkip(bool alreadySkippedThisTurn)
    {
        if (alreadySkippedThisTurn || Tokens == 0)
        {
            return false;
        }

        Tokens--;
        return true;
    }
}
