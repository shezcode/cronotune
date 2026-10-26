using Cronotune.Domain.Entities;
using Cronotune.Infrastructure.Persistence.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cronotune.Infrastructure.Persistence.Configurations;

internal sealed class GameSessionRecordConfiguration : IEntityTypeConfiguration<GameSessionRecord>
{
    public void Configure(EntityTypeBuilder<GameSessionRecord> builder)
    {
        builder.ToTable("game_sessions", table => table.HasCheckConstraint(
            "ck_game_sessions_target_cards_positive", "target_cards > 0"));
        builder.HasKey(session => session.Id);

        builder.Property(session => session.RoomCode).HasColumnType("char(6)").IsRequired();
        // spec.md §4.3: one open game per room code. A room that returns to the lobby keeps its code, so its finished
        // or abandoned games share it with the next one.
        builder.HasIndex(session => session.RoomCode).IsUnique()
            .HasFilter("status IN ('Lobby', 'InProgress')");
        builder.Property(session => session.Status).HasConversion<string>();

        // spec.md §4.3 default 10. The sentinel is moved off 0 so an explicit 0 reaches the check constraint instead of
        // being treated as "unset" and silently stored as 10.
        builder.Property(session => session.TargetCards).HasDefaultValue(10).HasSentinel(-1);

        builder.Property(session => session.CreatedAt).HasDefaultValueSql("now()"); // fallback for rows inserted outside EF

        builder.HasOne<Deck>().WithMany().HasForeignKey(session => session.DeckId).OnDelete(DeleteBehavior.Restrict);

        // The host is one of the session's own seats; it is cleared rather than blocking if that seat is removed.
        builder.HasOne<GamePlayerRecord>().WithMany().HasForeignKey(session => session.HostPlayerId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
