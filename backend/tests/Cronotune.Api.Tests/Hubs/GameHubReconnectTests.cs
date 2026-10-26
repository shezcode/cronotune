using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;
using Cronotune.Api.BackgroundServices;
using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Hubs;

public sealed partial class GameHubTests
{
    private async Task<Guest> RegisteredHostAsync()
    {
        var http = _factory.CreateClient();
        _disposables.Add(http);
        var email = $"{Guid.NewGuid():N}@example.com";
        var response = await http.PostAsJsonAsync("/api/auth/register", new
        {
            email, password = "Passw0rd-ok", displayName = "Host",
        });
        response.EnsureSuccessStatusCode();
        var login = await http.PostAsJsonAsync("/api/auth/login", new { email, password = "Passw0rd-ok" });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Guest(token, http, "Host");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reconnect_RestoresSameSeatAndSendsPrivateSnapshotWithoutTrackIdentity(bool registered)
    {
        var (code, host, guest) = await StartedGameAsync(session =>
            session.DrawPile = new DrawPile([MysteryTrack()], new Random(0)),
            hostIdentity: registered ? await RegisteredHostAsync() : null);
        var started = await host.Hub.WaitForAsync("GameStarted");
        var turn = await host.Hub.WaitForAsync("TurnStarted");
        var audio = await host.Hub.WaitForAsync("AudioReady");
        await SetSessionAsync(code, session => session.FindSeat(host.PlayerId)!.AwardToken());
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });
        await host.Hub.WaitForErrorAsync("GuessAlreadySubmitted");
        await host.Hub.DisposeAsync();
        await guest.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
            About(host.PlayerId)(payload) && !payload.GetProperty("isConnected").GetBoolean());
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(host.PlayerId, await SeatAsync(host.Guest, code));
        var returning = await ConnectAsync(host.Guest);

        await returning.InvokeAsync("JoinRoom", new { roomCode = code });

        var state = await returning.WaitForAsync("GameState");
        Assert.Equal(guest.PlayerId, state.GetProperty("hostPlayerId").GetGuid());
        Assert.Equal(new[] { host.PlayerId, guest.PlayerId },
            state.GetProperty("turnOrder").EnumerateArray().Select(id => id.GetGuid()));
        var players = state.GetProperty("players").EnumerateArray().ToList();
        Assert.Equal(2, players.Count);
        Assert.All(players, player => Assert.True(player.GetProperty("isConnected").GetBoolean()));
        Assert.Equal("Host", players.Single(About(host.PlayerId)).GetProperty("displayName").GetString());
        Assert.Equal(0, players.Single(About(host.PlayerId)).GetProperty("turnOrder").GetInt32());
        // The token held before the turn, not the one the correct guess earns only when the round resolves.
        Assert.Equal(1, state.GetProperty("tokens").GetProperty(host.PlayerId.ToString()).GetInt32());
        Assert.Equal(0, state.GetProperty("tokens").GetProperty(guest.PlayerId.ToString()).GetInt32());
        var timelines = state.GetProperty("timelines").EnumerateArray().ToList();
        Assert.Equal(2, timelines.Count);
        foreach (var dealt in started.GetProperty("startingCards").EnumerateArray())
        {
            var cards = timelines.Single(About(dealt.GetProperty("playerId").GetGuid())).GetProperty("cards");
            Assert.Equal(dealt.GetProperty("card").GetRawText(), Assert.Single(cards.EnumerateArray()).GetRawText());
        }
        var round = state.GetProperty("currentRound");
        Assert.Equal(host.PlayerId, round.GetProperty("activePlayerId").GetGuid());
        Assert.Equal(1, round.GetProperty("roundNumber").GetInt32());
        Assert.Equal(turn.GetProperty("deadlineUtc").GetString(), round.GetProperty("deadlineUtc").GetString());
        Assert.Equal(audio.GetProperty("audioToken").GetGuid(), state.GetProperty("audioToken").GetGuid());
        Assert.Equal(_time.GetUtcNow(), state.GetProperty("serverNowUtc").GetDateTimeOffset());
        string[] publicValues =
        [
            host.PlayerId.ToString(), guest.PlayerId.ToString(),
            turn.GetProperty("deadlineUtc").GetString()!, audio.GetProperty("audioToken").GetString()!,
            state.GetProperty("serverNowUtc").GetString()!,
        ];
        AssertNoTrackIdentity(state.GetRawText(), publicValues);
        ScanPayload(state, publicValues);
        await guest.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
            About(host.PlayerId)(payload) && payload.GetProperty("isConnected").GetBoolean());
        // Only the snapshot of its own lobby JoinRoom: the returning caller's is private.
        Assert.Single(guest.Hub.Received, received => received.Name == "GameState");
        Assert.DoesNotContain(guest.Hub.Received, received => received.Name == "PlayerJoined" && About(host.PlayerId)(received.Payload));

        // Repeating JoinRoom also reuses the Seat and returns the same state.
        await returning.InvokeAsync("JoinRoom", new { roomCode = code });
        Assert.Equal(state.GetRawText(), (await returning.WaitForAsync("GameState", nth: 2)).GetRawText());
        // Cross the original removal boundary using the real scanner and fake clock.
        _time.Advance(TimeSpan.FromSeconds(90));
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
        await returning.WaitForAsync("RoundResolved");
        var room = await host.Guest.Http.GetFromJsonAsync<JsonElement>($"/api/rooms/{code}");
        Assert.Equal(2, room.GetProperty("players").GetArrayLength());
        Assert.True(room.GetProperty("players").EnumerateArray().Single(About(host.PlayerId))
            .GetProperty("isConnected").GetBoolean());
        Assert.False(guest.Hub.HasReceived("PlayerLeft"));
        Assert.Single(guest.Hub.Received, received => received.Name == "GameState");
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reconnect_BetweenTurns_HasNoCurrentRoundOrStaleAudio(bool afterRound)
    {
        var (code, _, host, guest) = await LobbyAsync();
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.InvokeAsync("StartGame");
        await host.Hub.WaitForAsync("GameStarted");
        if (afterRound)
        {
            var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
            _time.Advance(TimeSpan.FromSeconds(5));
            await scanner.ScanOnceAsync();
            await guest.Hub.WaitForAsync("AudioReady");
            _time.Advance(TimeSpan.FromSeconds(45));
            await scanner.ScanOnceAsync();
            await guest.Hub.WaitForAsync("RoundResolved");
        }
        var returning = await ConnectAsync(guest.Guest);

        await returning.InvokeAsync("JoinRoom", new { roomCode = code });

        var state = await returning.WaitForAsync("GameState");
        Assert.Equal(JsonValueKind.Null, state.GetProperty("currentRound").ValueKind);
        Assert.Equal(JsonValueKind.Null, state.GetProperty("audioToken").ValueKind);
        await guest.Hub.WaitForErrorAsync("SeatTakenOver");
        await guest.Hub.DisposeAsync();
        await returning.InvokeAsync("JoinRoom", new { roomCode = code });
        Assert.All((await returning.WaitForAsync("GameState", nth: 2)).GetProperty("players").EnumerateArray(),
            player => Assert.True(player.GetProperty("isConnected").GetBoolean()));
        Assert.Single(host.Hub.Received, received => received.Name == "GameState");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reconnect_AfterSkip_UsesReplacementAudioOrNullWhenUnavailable_AndTheRestartedDeadline(bool available)
    {
        var (code, host, guest) = await StartedGameAsync();
        var original = (await host.Hub.WaitForAsync("AudioReady")).GetProperty("audioToken").GetGuid();
        await SetSessionAsync(code, session => session.FindSeat(host.PlayerId)!.AwardToken());
        if (!available)
        {
            _previewHttp.Preview = null;
            // A fresh Deezer id bypasses the preview URL cache.
            await SetSessionAsync(code, session => session.DrawPile = new DrawPile([MysteryTrack()], new Random(0)));
        }
        _time.Advance(TimeSpan.FromSeconds(20));
        await host.Hub.InvokeAsync("UseSkipToken");
        var restarted = await host.Hub.WaitForAsync("DeadlineChanged");
        var returning = await ConnectAsync(guest.Guest);

        await returning.InvokeAsync("JoinRoom", new { roomCode = code });

        var state = await returning.WaitForAsync("GameState");
        Assert.Equal(host.PlayerId, state.GetProperty("currentRound").GetProperty("activePlayerId").GetGuid());
        Assert.Equal(_time.GetUtcNow().AddSeconds(45), state.GetProperty("currentRound").GetProperty("deadlineUtc").GetDateTimeOffset());
        Assert.Equal(restarted.GetProperty("deadlineUtc").GetDateTimeOffset(),
            state.GetProperty("currentRound").GetProperty("deadlineUtc").GetDateTimeOffset());
        if (available)
        {
            var replacement = (await host.Hub.WaitForAsync("AudioReady", nth: 2)).GetProperty("audioToken").GetGuid();
            Assert.NotEqual(original, replacement);
            Assert.Equal(replacement, state.GetProperty("audioToken").GetGuid());
        }
        else
        {
            Assert.Equal(JsonValueKind.Null, state.GetProperty("audioToken").ValueKind);
        }
    }

    [Fact]
    public async Task Reconnect_AfterGraceRemoval_IsRejectedWithoutSnapshot()
    {
        var (code, host, guest) = await StartedGameAsync();
        await guest.Hub.DisposeAsync();
        await host.Hub.WaitForAsync("PlayerConnectionChanged", payload =>
            About(guest.PlayerId)(payload) && !payload.GetProperty("isConnected").GetBoolean());
        _time.Advance(TimeSpan.FromMinutes(2));
        await _factory.Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
        await host.Hub.WaitForAsync("PlayerLeft", About(guest.PlayerId));
        var returning = await ConnectAsync(guest.Guest);

        await returning.InvokeAsync("JoinRoom", new { roomCode = code });

        await returning.WaitForErrorAsync("NoSuchSeat");
        Assert.False(returning.HasReceived("GameState"));
    }
}
