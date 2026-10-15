using System.Net.Http.Json;
using System.Text.Json;
using Hitster.Api.BackgroundServices;
using Hitster.Application.Game;
using Hitster.Domain.ValueObjects;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Hitster.Infrastructure.Persistence.Audit;

namespace Hitster.Api.Tests.Hubs;

public sealed partial class GameHubTests
{
    [Fact]
    public async Task Disconnect_DuringGame_BroadcastsDisconnectedAndPreservesSeat()
    {
        var (code, host, guest) = await StartedGameAsync();
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "dont stop me now", artist = "Artist" });
        await guest.Hub.WaitForAsync("TokensChanged");
        var before = await SeatStateAsync(code, host.PlayerId);
        Assert.Equal(1, before.Tokens);
        Assert.NotEmpty(before.Cards);

        await host.Hub.DisposeAsync();

        var changed = await guest.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
            About(host.PlayerId)(payload) && !payload.GetProperty("isConnected").GetBoolean());
        Assert.Equal(["isConnected", "playerId"], changed.EnumerateObject().Select(property => property.Name).Order());
        Assert.Equal(before, await SeatStateAsync(code, host.PlayerId));
        var lobby = await guest.Guest.Http.GetFromJsonAsync<JsonElement>($"/api/rooms/{code}");
        var players = lobby.GetProperty("players").EnumerateArray().ToList();
        Assert.Equal(2, players.Count);
        Assert.False(players.Single(player => About(host.PlayerId)(player)).GetProperty("isConnected").GetBoolean());
        Assert.False(guest.Hub.HasReceived("PlayerLeft"));
        Assert.False(guest.Hub.HasReceived("RoundResolved"));
    }

    [Theory]
    [InlineData(false, 1990, "Correct")]
    [InlineData(true, 1990, "Correct")]
    [InlineData(false, 1970, "Incorrect")]
    [InlineData(true, 1970, "Incorrect")]
    public async Task Disconnect_ActivePlayer_UsesNormalDeadlineAndKeepsTurnOrder(
        bool disconnect, int year, string outcome)
    {
        var (code, host, guest) = await StartedGameAsync();
        await PreparePlacementAsync(code, host, year);
        var turn = await guest.Hub.WaitForAsync("TurnStarted");
        if (disconnect)
        {
            await host.Hub.DisposeAsync();
            await guest.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
                About(host.PlayerId)(payload) && !payload.GetProperty("isConnected").GetBoolean());
        }

        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        _time.Advance(TimeSpan.FromSeconds(44));
        await scanner.ScanOnceAsync();
        Assert.False(guest.Hub.HasReceived("PlacementLocked"));
        Assert.False(guest.Hub.HasReceived("RoundResolved"));
        Assert.Single(guest.Hub.Received, received => received.Name == "TurnStarted");

        _time.Advance(TimeSpan.FromSeconds(1));
        await scanner.ScanOnceAsync();
        await scanner.ScanOnceAsync();
        var resolved = await guest.Hub.WaitForAsync("RoundResolved");
        var locked = await guest.Hub.WaitForAsync("PlacementLocked");
        Assert.Equal(host.PlayerId, locked.GetProperty("playerId").GetGuid());
        Assert.Equal(1980, locked.GetProperty("lowerBoundYear").GetInt32());
        Assert.Equal(JsonValueKind.Null, locked.GetProperty("upperBoundYear").ValueKind);
        Assert.Equal(turn.GetProperty("roundId").GetGuid(), resolved.GetProperty("roundId").GetGuid());
        Assert.Equal(outcome, resolved.GetProperty("outcome").GetString());
        Assert.Single(guest.Hub.Received, received => received.Name == "RoundResolved");
        if (outcome == "Correct")
        {
            Assert.Equal(host.PlayerId, resolved.GetProperty("awardedToPlayerId").GetGuid());
            var timeline = await guest.Hub.WaitForAsync("TimelineChanged");
            Assert.Equal(host.PlayerId, timeline.GetProperty("playerId").GetGuid());
            Assert.Equal(new[] { 1980, 1990 }, timeline.GetProperty("cards").EnumerateArray()
                .Select(card => card.GetProperty("releaseYear").GetInt32()));
        }
        else
        {
            Assert.Equal(JsonValueKind.Null, resolved.GetProperty("awardedToPlayerId").ValueKind);
            Assert.False(guest.Hub.HasReceived("TimelineChanged"));
        }

        // A disconnected seat still gets its next turn; it is not removed or skipped by the sequencer.
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        Assert.Equal(guest.PlayerId, (await guest.Hub.WaitForAsync("TurnStarted", nth: 2))
            .GetProperty("activePlayerId").GetGuid());
        _time.Advance(TimeSpan.FromSeconds(45));
        await scanner.ScanOnceAsync();
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        Assert.Equal(host.PlayerId, (await guest.Hub.WaitForAsync("TurnStarted", nth: 3))
            .GetProperty("activePlayerId").GetGuid());
    }

    [Fact]
    public async Task GraceExpiry_ScannerBroadcastsAbandonmentAndExposesAbandonedStatus()
    {
        var (code, sessionId, host, guest) = await LobbyAsync();
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.InvokeAsync("StartGame");
        await guest.Hub.WaitForAsync("GameStarted");
        await host.Hub.DisposeAsync();
        await guest.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
            About(host.PlayerId)(payload) && !payload.GetProperty("isConnected").GetBoolean());
        // No phase deadline is due: this scan must still service the seat's grace clock.
        await SetSessionAsync(code, session => session.PhaseDeadline = _time.GetUtcNow().AddMinutes(3));
        _time.Advance(TimeSpan.FromMinutes(2));
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        await scanner.ScanOnceAsync();

        Assert.Equal(host.PlayerId, (await guest.Hub.WaitForAsync("PlayerLeft")).GetProperty("playerId").GetGuid());
        var ended = await guest.Hub.WaitForAsync("GameEnded");
        Assert.Equal(JsonValueKind.Null, ended.GetProperty("winnerId").ValueKind);
        Assert.Empty(ended.GetProperty("finalStandings").EnumerateArray());
        var room = await guest.Guest.Http.GetFromJsonAsync<JsonElement>($"/api/rooms/{code}");
        Assert.Equal("Abandoned", room.GetProperty("status").GetString());
        Assert.Equal(guest.PlayerId, Assert.Single(room.GetProperty("players").EnumerateArray()).GetProperty("playerId").GetGuid());
        await using var context = _database.CreateDbContext();
        Assert.Equal(GameStatus.Abandoned,
            (await context.GameSessions.SingleAsync(session => session.Id == sessionId)).Status);
        Assert.False(await context.GameResults.AnyAsync(result => result.SessionId == sessionId));
        _time.Advance(TimeSpan.FromMinutes(1));
        await scanner.ScanOnceAsync();
        Assert.Single(guest.Hub.Received, received => received.Name == "GameEnded");
        Assert.False(guest.Hub.HasReceived("TurnStarted"));
    }

    // Live truth is a public application boundary: the reconnect snapshot arrives in step 9.3.
    // Capture values under the registry lock so a disconnect mutation cannot hide behind shared references.
    private async Task<(Guid Id, Guid IdentityId, int TurnOrder, int Tokens, string Cards)> SeatStateAsync(
        string code, Guid playerId)
    {
        Assert.True(RoomCode.TryParse(code, out var roomCode));
        var state = await _factory.Services.GetRequiredService<GameSessionRegistry>().WithSessionAsync(roomCode, session =>
        {
            var seat = session.FindSeat(playerId)!;
            return Task.FromResult((seat.Id, seat.IdentityId, seat.TurnOrder, seat.Tokens,
                JsonSerializer.Serialize(seat.Timeline.Cards.Select(card =>
                    new { card.Id, card.Title, card.Artist, card.ReleaseYear }))));
        }, recordActivity: false);
        Assert.True(state.Found);
        return state.Value;
    }
}
