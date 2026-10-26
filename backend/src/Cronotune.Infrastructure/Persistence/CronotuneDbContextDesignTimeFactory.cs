using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Cronotune.Infrastructure.Persistence;

// Lets `dotnet ef` build the context without starting Cronotune.Api. Generating a migration never connects, so the
// fallback only matters for `dotnet ef database update`, which should be pointed at a server explicitly.
internal sealed class CronotuneDbContextDesignTimeFactory : IDesignTimeDbContextFactory<CronotuneDbContext>
{
    public CronotuneDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Database=cronotune_design_time";

        var options = new DbContextOptionsBuilder<CronotuneDbContext>();
        options.UseCronotuneDatabase(connectionString);

        return new CronotuneDbContext(options.Options);
    }
}
