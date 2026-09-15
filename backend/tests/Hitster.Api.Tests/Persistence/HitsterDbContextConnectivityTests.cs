using Hitster.Api.Tests.TestInfrastructure;
using Hitster.Infrastructure;
using Hitster.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hitster.Api.Tests.Persistence;

public class HitsterDbContextConnectivityTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task AddHitsterInfrastructure_RegistersADbContextThatReachesTheConfiguredDatabase()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = database.ConnectionString,
            })
            .Build();

        await using var services = new ServiceCollection()
            .AddHitsterInfrastructure(configuration)
            .BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<HitsterDbContext>();

        Assert.True(await context.Database.CanConnectAsync());
    }
}
