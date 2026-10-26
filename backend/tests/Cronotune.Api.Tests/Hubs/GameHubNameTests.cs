using System.Net.Http.Json;
using System.Text.Json;

namespace Cronotune.Api.Tests.Hubs;

public sealed partial class GameHubTests
{
    [Fact]
    public async Task SetDisplayName_BroadcastsOnlyTheCallersNameAndRestReturnsIt()
    {
        var (code, _, host, guest) = await LobbyAsync();
        await guest.Hub.InvokeAsync("SetDisplayName", new { displayName = "  DJ Guest  ", playerId = host.PlayerId });
        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var changed = await hub.WaitForAsync("PlayerNameChanged", About(guest.PlayerId));
            Assert.Equal("DJ Guest", changed.GetProperty("displayName").GetString());
            Assert.Equal(["displayName", "playerId"], changed.EnumerateObject().Select(p => p.Name).Order());
        }
        var state = await host.Guest.Http.GetFromJsonAsync<JsonElement>($"/api/rooms/{code}");
        var players = state.GetProperty("players").EnumerateArray().ToDictionary(p => p.GetProperty("playerId").GetGuid());
        Assert.Equal("Host", players[host.PlayerId].GetProperty("displayName").GetString());
        Assert.Equal("DJ Guest", players[guest.PlayerId].GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task SetDisplayName_RejectsInvalidNamesAndUnattachedCallers()
    {
        var (_, _, _, guest) = await LobbyAsync();
        await guest.Hub.InvokeAsync("SetDisplayName", new { displayName = "  " });
        await guest.Hub.WaitForErrorAsync("InvalidDisplayName");
        var stranger = await ConnectAsync(NewGuest("Stranger"));
        await stranger.InvokeAsync("SetDisplayName", new { displayName = "Not seated" });
        await stranger.WaitForErrorAsync("NoSuchSeat");
    }
}
