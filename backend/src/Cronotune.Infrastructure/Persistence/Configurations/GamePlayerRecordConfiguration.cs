using Cronotune.Infrastructure.Identity;
using Cronotune.Infrastructure.Persistence.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cronotune.Infrastructure.Persistence.Configurations;

internal sealed class GamePlayerRecordConfiguration : IEntityTypeConfiguration<GamePlayerRecord>
{
    public void Configure(EntityTypeBuilder<GamePlayerRecord> builder)
    {
        builder.ToTable("game_players", table => table.HasCheckConstraint(
            "ck_game_players_exactly_one_identity", "(user_id IS NULL) <> (guest_id IS NULL)")); // spec.md §4.3

        builder.HasKey(player => player.Id);
        builder.Property(player => player.DisplayName).IsRequired();
        builder.Property(player => player.JoinedAt).HasDefaultValueSql("now()"); // fallback for rows inserted outside EF
        builder.HasIndex(player => new { player.SessionId, player.TurnOrder }).IsUnique(); // one player per seat

        builder.HasOne<GameSessionRecord>().WithMany().HasForeignKey(player => player.SessionId)
            .OnDelete(DeleteBehavior.Cascade);

        // Guests have no account row, so guest_id is a bare identifier. Restrict because SET NULL would break the
        // exactly-one-identity check: an account with seats on record can't be deleted until that is decided.
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(player => player.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
