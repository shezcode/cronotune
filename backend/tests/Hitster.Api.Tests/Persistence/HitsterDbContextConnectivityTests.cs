using Hitster.Api.Tests.TestInfrastructure;
using Hitster.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Hitster.Api.Tests.Persistence;

public class HitsterDbContextConnectivityTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task AddHitsterInfrastructure_RegistersADbContextThatReachesTheConfiguredDatabase()
    {
        await using var services = database.CreateServices();
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<HitsterDbContext>();

        Assert.True(await context.Database.CanConnectAsync());
    }
}
