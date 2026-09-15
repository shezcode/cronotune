using Microsoft.EntityFrameworkCore;

namespace Hitster.Infrastructure.Persistence;

public static class HitsterDatabaseOptions
{
    // The single place provider options are set, shared by the DI registration and the design-time factory
    // used by `dotnet ef`, so migrations are generated with exactly the conventions the app runs with.
    public static DbContextOptionsBuilder UseHitsterDatabase(this DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention();
}
