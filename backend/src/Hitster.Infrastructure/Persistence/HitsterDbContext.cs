using Hitster.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Hitster.Infrastructure.Persistence;

// The audit trail and catalogue store (docs/adr/0001-in-memory-authority.md): live game state never lives here.
public class HitsterDbContext(DbContextOptions<HitsterDbContext> options) : DbContext(options)
{
    internal const string CreatedAt = nameof(CreatedAt);
    internal const string UpdatedAt = nameof(UpdatedAt);

    public DbSet<Track> Tracks => Set<Track>();

    public DbSet<Deck> Decks => Set<Deck>();

    public DbSet<DeckTrack> DeckTracks => Set<DeckTrack>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampTimestamps();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampTimestamps();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(HitsterDbContext).Assembly);

    // Stamps every tracked insert and update from the app's clock, so created_at/updated_at never mix clocks. This only
    // sees SaveChanges: ExecuteUpdate and raw SQL bypass it and must set updated_at themselves.
    private void StampTimestamps()
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Metadata.FindProperty(UpdatedAt) is null)
            {
                continue;
            }

            if (entry.State == EntityState.Added)
            {
                entry.Property(CreatedAt).CurrentValue = now;
                entry.Property(UpdatedAt).CurrentValue = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Property(UpdatedAt).CurrentValue = now;
            }
        }
    }
}
