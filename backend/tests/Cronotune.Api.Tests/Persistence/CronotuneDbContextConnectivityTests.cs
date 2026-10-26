using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Persistence;

public class CronotuneDbContextConnectivityTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task AddCronotuneInfrastructure_RegistersADbContextThatReachesTheConfiguredDatabase()
    {
        await using var services = database.CreateServices();
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<CronotuneDbContext>();

        Assert.True(await context.Database.CanConnectAsync());
    }
}
