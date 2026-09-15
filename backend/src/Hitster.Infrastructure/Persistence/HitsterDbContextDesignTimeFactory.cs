using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Hitster.Infrastructure.Persistence;

// Lets `dotnet ef` build the context without starting Hitster.Api. Generating a migration never connects, so the
// fallback only matters for `dotnet ef database update`, which should be pointed at a server explicitly.
internal sealed class HitsterDbContextDesignTimeFactory : IDesignTimeDbContextFactory<HitsterDbContext>
{
    public HitsterDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Database=hitster_design_time";

        var options = new DbContextOptionsBuilder<HitsterDbContext>();
        options.UseHitsterDatabase(connectionString);

        return new HitsterDbContext(options.Options);
    }
}
