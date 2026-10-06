using Hitster.Application.Abstractions;
using Hitster.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Hitster.Infrastructure.Persistence.Repositories;

internal sealed class DeckRepository(HitsterDbContext context) : IDeckRepository
{
    public async Task<IReadOnlyList<Deck>> GetActiveDecksAsync(CancellationToken cancellationToken = default) =>
        await context.Decks.AsNoTracking()
            .Where(deck => deck.IsActive)
            .OrderBy(deck => deck.Name)
            .ThenBy(deck => deck.Id)
            .ToListAsync(cancellationToken);

    public Task<Deck?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.Decks.AsNoTracking().SingleOrDefaultAsync(deck => deck.Id == id, cancellationToken);
}
