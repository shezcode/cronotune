using Cronotune.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cronotune.Infrastructure.Persistence.Configurations;

internal sealed class UserStatsConfiguration : IEntityTypeConfiguration<UserStats>
{
    public void Configure(EntityTypeBuilder<UserStats> builder)
    {
        builder.ToTable("user_stats");
        builder.HasKey(stats => stats.UserId);

        builder.HasOne<ApplicationUser>().WithOne().HasForeignKey<UserStats>(stats => stats.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
