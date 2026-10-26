using System.Net;
using System.Text.Json;
using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Hubs;

// Dev mode (DevModeSettings): play-testing aids that are off unless configured.
public sealed partial class GameHubTests
{
    [Theory]
    [InlineData(2, 2)]
    [InlineData(5, GamePlayer.MaxTokens)]
    public async Task StartGame_InDevMode_GivesEveryPlayerTheStartingTokens(int startingTokens, int expected)
    {
        UseDevMode(startingTokens);
        var (_, host, guest) = await StartedGameAsync();

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var changes = hub.Received.Where(e => e.Name == "TokensChanged").Select(e => e.Payload).ToList();
            Assert.Equal(
                new[] { (host.PlayerId, expected), (guest.PlayerId, expected) }.Order(),
                changes.Select(e => (e.GetProperty("playerId").GetGuid(), e.GetProperty("tokens").GetInt32())).Order());
        }
        // The allowance is spendable at once.
        await host.Hub.InvokeAsync("UseSkipToken");
        await host.Hub.WaitForAsync("AudioReady", nth: 2);
    }

    [Fact]
    public async Task DevInspector_WithDevModeOff_IsNotFound()
    {
        var (code, _, _) = await StartedGameAsync();
        Assert.False(_factory.Services.GetRequiredService<DevModeSettings>().Enabled);

        var response = await _factory.CreateClient().GetAsync($"/api/dev/rooms/{code}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DevInspector_AfterASkip_ShowsTheReplacementTheSkippedTrackAndTheCorrectGap()
    {
        UseDevMode(1);
        var (code, host, _) = await StartedGameAsync();
        await PreparePlacementAsync(code, host); // timeline [1980], current track 1990
        await SetSessionAsync(code, session => session.DrawPile = new DrawPile(
            [new Track
            {
                DeezerId = 987654321, SpotifyId = "replacement", Title = "Replacement", Artist = "New Artist",
                ReleaseYear = 1970, YearSource = YearSource.Deezer,
            }], new Random(0)));
        await host.Hub.InvokeAsync("SelectPlacement", new { lowerBoundYear = (int?)null, upperBoundYear = 1980 });
        await host.Hub.InvokeAsync("UseSkipToken");
        await host.Hub.WaitForAsync("AudioReady", nth: 2);

        var room = JsonDocument.Parse(await _factory.CreateClient().GetStringAsync($"/api/dev/rooms/{code}")).RootElement;

        Assert.Equal("AwaitingPlacement", room.GetProperty("phase").GetString());
        Assert.True(room.GetProperty("hasSkippedThisTurn").GetBoolean());
        Assert.Equal(host.PlayerId, room.GetProperty("activePlayerId").GetGuid());
        Assert.Equal("Replacement", room.GetProperty("currentTrack").GetProperty("title").GetString());
        Assert.Equal(1970, room.GetProperty("currentTrack").GetProperty("releaseYear").GetInt32());
        Assert.Equal("Secret Track Title", room.GetProperty("skippedTrack").GetProperty("title").GetString());
        Assert.Equal(
            new (int?, int?, bool)[] { (null, 1980, true), (1980, null, false) },
            room.GetProperty("gaps").EnumerateArray().Select(gap => (
                Year(gap.GetProperty("lowerBound")), Year(gap.GetProperty("upperBound")), gap.GetProperty("correct").GetBoolean())));
        Assert.Equal((null, 1980), (Year(room.GetProperty("pendingPlacement").GetProperty("lowerBound")),
            Year(room.GetProperty("pendingPlacement").GetProperty("upperBound"))));
        var hostRow = room.GetProperty("players").EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == host.PlayerId);
        Assert.Equal(0, hostRow.GetProperty("tokens").GetInt32());
        Assert.True(hostRow.GetProperty("isActive").GetBoolean());
    }

    private static int? Year(JsonElement bound) => bound.ValueKind == JsonValueKind.Null ? null : bound.GetInt32();
}
