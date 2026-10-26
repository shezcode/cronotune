using Cronotune.Infrastructure.Persistence.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cronotune.Infrastructure.Persistence.Configurations;

internal sealed class GameResultConfiguration : IEntityTypeConfiguration<GameResult>
{
    public void Configure(EntityTypeBuilder<GameResult> builder)
    {
        builder.ToTable("game_results");
        builder.HasKey(result => result.Id);

        builder.HasIndex(result => new { result.SessionId, result.PlayerId }).IsUnique(); // written once per player

        builder.HasOne<GameSessionRecord>().WithMany().HasForeignKey(result => result.SessionId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<GamePlayerRecord>().WithMany().HasForeignKey(result => result.PlayerId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
