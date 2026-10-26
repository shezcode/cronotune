using Microsoft.EntityFrameworkCore;

namespace Cronotune.Infrastructure.Persistence;

public static class CronotuneDatabaseOptions
{
    // The single place provider options are set, shared by the DI registration and the design-time factory
    // used by `dotnet ef`, so migrations are generated with exactly the conventions the app runs with.
    public static DbContextOptionsBuilder UseCronotuneDatabase(this DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention();
}
