using Hitster.Api.Tests.TestInfrastructure;
using Hitster.Application.Abstractions;
using Hitster.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace Hitster.Api.Tests.Persistence;

public class DeckRepositoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task GetActiveDecks_ReturnsOnlyActiveDecks_ByName()
    {
        var spanish = await AddDeckAsync("HITSTER Español", isActive: true);
        var draft = await AddDeckAsync("A draft deck below the threshold", isActive: false);
        var english = await AddDeckAsync("HITSTER Original", isActive: true);

        var active = await UsingRepositoryAsync(decks => decks.GetActiveDecksAsync());

        Assert.All(active, deck => Assert.True(deck.IsActive));
        Assert.DoesNotContain(active, deck => deck.Id == draft.Id);
        Assert.Equal([spanish.Id, english.Id], active.Select(deck => deck.Id).Where(id => id == spanish.Id || id == english.Id));
    }

    [Fact]
    public async Task GetById_ReturnsTheDeckEvenWhenInactive()
    {
        var inactive = await AddDeckAsync("Not playable yet", isActive: false);

        var found = await UsingRepositoryAsync(decks => decks.GetByIdAsync(inactive.Id));

        Assert.NotNull(found);
        Assert.Equal(("Not playable yet", Region.ES, false), (found.Name, found.Region, found.IsActive));
    }

    [Fact]
    public async Task GetById_OfAnUnknownDeck_ReturnsNull()
    {
        var found = await UsingRepositoryAsync(decks => decks.GetByIdAsync(Guid.NewGuid()));

        Assert.Null(found);
    }

    private async Task<Deck> AddDeckAsync(string name, bool isActive)
    {
        var deck = new Deck { Name = name, Region = Region.ES, SourcePlaylistId = Guid.NewGuid().ToString("N"), IsActive = isActive };
        await using var context = database.CreateDbContext();
        context.Decks.Add(deck);
        await context.SaveChangesAsync();
        return deck;
    }

    private async Task<T> UsingRepositoryAsync<T>(Func<IDeckRepository, Task<T>> action)
    {
        await using var services = database.CreateServices();
        await using var scope = services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IDeckRepository>());
    }
}
