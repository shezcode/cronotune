using Cronotune.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cronotune.Infrastructure.Persistence.Configurations;

internal sealed class DeckConfiguration : IEntityTypeConfiguration<Deck>
{
    public void Configure(EntityTypeBuilder<Deck> builder)
    {
        builder.ToTable("decks");
        builder.HasKey(deck => deck.Id);

        builder.Property(deck => deck.Name).IsRequired();
        builder.Property(deck => deck.SourcePlaylistId).IsRequired();
        builder.HasIndex(deck => deck.SourcePlaylistId).IsUnique(); // the seeder refreshes a deck by its playlist (§8.1)

        // Stored as text so adding a region later (spec.md §4.1 lists US as unused for now) can't renumber rows.
        builder.Property(deck => deck.Region).HasConversion<string>();
    }
}
