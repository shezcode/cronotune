using Cronotune.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cronotune.Infrastructure.Persistence.Configurations;

internal sealed class DeckTrackConfiguration : IEntityTypeConfiguration<DeckTrack>
{
    public void Configure(EntityTypeBuilder<DeckTrack> builder)
    {
        builder.ToTable("deck_tracks");
        builder.HasKey(deckTrack => new { deckTrack.DeckId, deckTrack.TrackId });

        builder.HasOne<Deck>().WithMany().HasForeignKey(deckTrack => deckTrack.DeckId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Track>().WithMany().HasForeignKey(deckTrack => deckTrack.TrackId).OnDelete(DeleteBehavior.Cascade);
    }
}
