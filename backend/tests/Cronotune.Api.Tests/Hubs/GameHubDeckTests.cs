using System.Net.Http.Json;
using System.Text.Json;
using Cronotune.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Cronotune.Api.Tests.Hubs;

// The room's deck: the host picks it in the lobby, every client hears about it, and the game draws from it.
public sealed partial class GameHubTests
{
    [Fact]
    public async Task SetDeck_ByTheHost_TellsTheRoom()
    {
        var (code, _, host, guest) = await LobbyAsync();
        var other = await AddDeckAsync(20);

        await host.Hub.InvokeAsync("SetDeck", new { deckId = other });

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var changed = await hub.WaitForAsync("DeckChanged");
            Assert.Equal(["deckId"], changed.EnumerateObject().Select(property => property.Name));
            Assert.Equal(other, changed.GetProperty("deckId").GetGuid());
        }

        Assert.Equal(other, (await LobbyStateAsync(guest.Guest, code)).GetProperty("deck").GetProperty("id").GetGuid());
        var joined = await (await guest.Guest.Http.PostAsync($"/api/rooms/{code}/join", content: null))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(other, joined.GetProperty("deckId").GetGuid());
    }

    [Fact]
    public async Task SetDeck_ByAGuest_IsNotHost()
    {
        var (code, _, _, guest) = await LobbyAsync();
        var before = (await LobbyStateAsync(guest.Guest, code)).GetProperty("deck").GetProperty("id").GetGuid();

        await guest.Hub.InvokeAsync("SetDeck", new { deckId = await AddDeckAsync(20) });

        await guest.Hub.WaitForErrorAsync("NotHost");
        Assert.Equal(before, (await LobbyStateAsync(guest.Guest, code)).GetProperty("deck").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task SetDeck_WithAnUnknownOrInactiveDeck_IsInvalidDeck()
    {
        var (_, _, host, _) = await LobbyAsync();
        var inactive = new Deck { Name = "Draft deck", Region = Region.ES, SourcePlaylistId = Guid.NewGuid().ToString("N") };
        await using (var context = _database.CreateDbContext())
        {
            context.Decks.Add(inactive);
            await context.SaveChangesAsync();
        }

        await host.Hub.InvokeAsync("SetDeck", new { deckId = Guid.NewGuid() });
        await host.Hub.WaitForErrorAsync("InvalidDeck");
        await host.Hub.InvokeAsync("SetDeck", new { deckId = inactive.Id });
        await host.Hub.WaitForErrorAsync("InvalidDeck");
        await host.Hub.InvokeAsync("SetDeck", new { });
        await host.Hub.WaitForErrorAsync("InvalidDeck");
    }

    [Fact]
    public async Task SetDeck_AfterStartGame_IsGameAlreadyStarted()
    {
        var (_, host, _) = await StartedGameAsync();

        await host.Hub.InvokeAsync("SetDeck", new { deckId = await AddDeckAsync(20) });

        await host.Hub.WaitForErrorAsync("GameAlreadyStarted");
    }

    [Fact]
    public async Task StartGame_AfterSetDeck_DealsFromTheChosenDeckAndRecordsIt()
    {
        var (_, sessionId, host, guest) = await LobbyAsync(trackTitle: "Old deck song");
        var chosen = await AddDeckAsync(20, trackTitle: "Chosen deck song");
        await host.Hub.InvokeAsync("SetDeck", new { deckId = chosen });
        await guest.Hub.WaitForAsync("DeckChanged");
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.WaitForAsync("PlayerReadyChanged", About(guest.PlayerId));

        await host.Hub.InvokeAsync("StartGame");

        var started = await host.Hub.WaitForAsync("GameStarted");
        Assert.All(started.GetProperty("startingCards").EnumerateArray(), card =>
            Assert.Equal("Chosen deck song", card.GetProperty("card").GetProperty("title").GetString()));
        await using var context = _database.CreateDbContext();
        Assert.Equal(chosen, await context.GameSessions
            .Where(session => session.Id == sessionId).Select(session => session.DeckId).SingleAsync());
    }
}
