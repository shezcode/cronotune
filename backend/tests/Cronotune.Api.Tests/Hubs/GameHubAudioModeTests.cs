using System.Net.Http.Json;
using System.Text.Json;

namespace Cronotune.Api.Tests.Hubs;

// The room's audio mode (CONTEXT.md "Audio mode"): the host picks it in the lobby, every client hears about it.
public sealed partial class GameHubTests
{
    [Fact]
    public async Task SetAudioMode_ByTheHost_TellsTheRoom()
    {
        var (_, _, host, guest) = await LobbyAsync();

        await host.Hub.InvokeAsync("SetAudioMode", new { mode = "ActivePlayerOnly" });

        foreach (var hub in new[] { host.Hub, guest.Hub })
        {
            var changed = await hub.WaitForAsync("AudioModeChanged");
            Assert.Equal(["mode"], changed.EnumerateObject().Select(property => property.Name));
            Assert.Equal("ActivePlayerOnly", changed.GetProperty("mode").GetString());
        }
    }

    [Fact]
    public async Task SetAudioMode_ByAGuest_IsNotHost()
    {
        var (code, _, _, guest) = await LobbyAsync();

        await guest.Hub.InvokeAsync("SetAudioMode", new { mode = "ActivePlayerOnly" });

        await guest.Hub.WaitForErrorAsync("NotHost");
        Assert.Equal("AllDevices", (await LobbyStateAsync(guest.Guest, code)).GetProperty("audioMode").GetString());
    }

    [Fact]
    public async Task SetAudioMode_WithAnUnknownMode_IsInvalidAudioMode()
    {
        var (_, _, host, _) = await LobbyAsync();

        await host.Hub.InvokeAsync("SetAudioMode", new { mode = "Loud" });

        await host.Hub.WaitForErrorAsync("InvalidAudioMode");
    }

    [Fact]
    public async Task SetAudioMode_AfterStartGame_IsGameAlreadyStarted()
    {
        var (code, host, _) = await StartedGameAsync();

        await host.Hub.InvokeAsync("SetAudioMode", new { mode = "ActivePlayerOnly" });

        await host.Hub.WaitForErrorAsync("GameAlreadyStarted");
        Assert.Equal("AllDevices", (await LobbyStateAsync(host.Guest, code)).GetProperty("audioMode").GetString());
    }

    [Fact]
    public async Task TheAudioMode_ReachesRestCallersAndAReconnectingClient()
    {
        var (code, _, host, guest) = await LobbyAsync();
        Assert.Equal("AllDevices", (await LobbyStateAsync(guest.Guest, code)).GetProperty("audioMode").GetString());
        await host.Hub.InvokeAsync("SetAudioMode", new { mode = "ActivePlayerOnly" });
        await guest.Hub.WaitForAsync("AudioModeChanged");

        Assert.Equal("ActivePlayerOnly", (await LobbyStateAsync(guest.Guest, code)).GetProperty("audioMode").GetString());
        var joined = await (await guest.Guest.Http.PostAsync($"/api/rooms/{code}/join", content: null))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ActivePlayerOnly", joined.GetProperty("audioMode").GetString());

        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.InvokeAsync("StartGame");
        await guest.Hub.WaitForAsync("GameStarted");
        await guest.Hub.DisposeAsync();
        var returning = await ConnectAsync(guest.Guest);
        await returning.InvokeAsync("JoinRoom", new { roomCode = code });

        var state = await returning.WaitForAsync("GameState");
        Assert.Equal("ActivePlayerOnly", state.GetProperty("audioMode").GetString());
    }

    private static async Task<JsonElement> LobbyStateAsync(Guest guest, string code) =>
        await guest.Http.GetFromJsonAsync<JsonElement>($"/api/rooms/{code}");
}
