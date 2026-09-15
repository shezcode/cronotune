using Hitster.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hitster.Infrastructure.Persistence.Configurations;

internal sealed class DeckConfiguration : IEntityTypeConfiguration<Deck>
{
    public void Configure(EntityTypeBuilder<Deck> builder)
    {
        builder.ToTable("decks");
        builder.HasKey(deck => deck.Id);

        builder.Property(deck => deck.Name).IsRequired();
        builder.Property(deck => deck.SourcePlaylistId).IsRequired();

        // Stored as text so adding a region later (spec.md §4.1 lists US as unused for now) can't renumber rows.
        builder.Property(deck => deck.Region).HasConversion<string>();
    }
}
