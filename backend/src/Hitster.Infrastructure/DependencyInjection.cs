using Hitster.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hitster.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddHitsterInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // "Default" matches ConnectionStrings__Default in both the dev and production compose files.
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Connection string 'Default' is not configured.");

        services.AddDbContext<HitsterDbContext>(options => options
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention());

        return services;
    }
}
