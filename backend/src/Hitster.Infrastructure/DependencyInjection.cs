using Hitster.Infrastructure.Identity;
using Hitster.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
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

        services.AddDbContext<HitsterDbContext>(options => options.UseHitsterDatabase(connectionString));

        // Stores only: sign-in, tokens and password policy are the API's concern (spec.md §3.2, step 4.2).
        // UserManager needs logging; AddLogging is idempotent, so hosts that already registered it are unaffected.
        services.AddLogging();
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<HitsterDbContext>();

        return services;
    }
}
