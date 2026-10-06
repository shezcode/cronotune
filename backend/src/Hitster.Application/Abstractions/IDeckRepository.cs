using Hitster.Domain.Entities;

namespace Hitster.Application.Abstractions;

// The catalogue's decks (spec.md §4.1). Never hands out a deck's track listing (§6 Decks).
public interface IDeckRepository
{
    // Decks whose is_active flag is set, by name. The flag records the activation threshold (Deck.MeetsActivationThreshold);
    // the seeder and the admin rebuild set it, so readers never recompute it.
    Task<IReadOnlyList<Deck>> GetActiveDecksAsync(CancellationToken cancellationToken = default);

    // Any deck, active or not, so callers can tell "no such deck" from "not playable yet".
    Task<Deck?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
}
