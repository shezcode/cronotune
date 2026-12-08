using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using Cronotune.Api.BackgroundServices;
using Cronotune.Api.Controllers;
using Cronotune.Api.Tests.Auth;
using Cronotune.Api.Tests.Hubs;
using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;
using Cronotune.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit.Sdk;

namespace Cronotune.Api.Tests.Deployment;

// Hidden-state and token leak guard (#173): guards the logging (#169) and Prometheus metrics (#170, #171, #172)
// against regressions. Runs the real API in Production so appsettings.json's log filters apply.
public sealed class HiddenStateLeakGuardTests : IClassFixture<TestDatabase>, IAsyncLifetime
{
    private readonly TestDatabase _database;
    private readonly ManualTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly PreviewHttpHandler _previewHttp = new();
    private readonly CapturingLoggerProvider _logs = new();
    private readonly List<IDisposable> _disposables = [];
    private readonly List<HubClient> _hubClients = [];
    private AuthApiFactory? _baseFactory;
    private WebApplicationFactory<Program>? _factory;

    public HiddenStateLeakGuardTests(TestDatabase database)
    {
        _database = database;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var client in _hubClients)
        {
            await client.DisposeAsync();
        }

        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (_baseFactory is not null)
        {
            await _baseFactory.DisposeAsync();
        }
    }

    private WebApplicationFactory<Program> Api()
    {
        if (_factory is not null)
        {
            return _factory;
        }

        _baseFactory = new AuthApiFactory
        {
            ConnectionString = _database.ConnectionString,
            Time = _time,
            PreviewHandler = () => _previewHttp,
            DisableBackgroundServices = true,
        };
        _factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureLogging(logging => logging.AddProvider(_logs));
        });
        return _factory;
    }

    private HttpClient CreateApiClient(string? bearerToken = null)
    {
        var client = Api().CreateClient();
        if (bearerToken is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }

        _disposables.Add(client);
        return client;
    }

    private HttpClient CreateMetricsClient()
    {
        var client = Api().CreateClient();
        client.DefaultRequestHeaders.Add(AuthApiFactory.LocalPortHeader, LiveActivityMetrics.Port.ToString());
        _disposables.Add(client);
        return client;
    }

    private async Task<HubClient> ConnectHubAsync(string token)
    {
        var hub = await HubClient.ConnectAsync(Api().Server, token);
        _hubClients.Add(hub);
        return hub;
    }

    private async Task<Guid> SeedStarterDeckAsync()
    {
        var deck = new Deck
        {
            Name = "Leak Guard Deck",
            Region = Region.EN,
            SourcePlaylistId = Guid.NewGuid().ToString("N"),
            IsActive = true,
        };
        var tracks = Enumerable.Range(0, 20).Select(index => new Track
        {
            SpotifyId = $"starter-spotify-{index}-{Guid.NewGuid():N}",
            DeezerId = 100_000 + index,
            Title = $"Starter Track {index}",
            Artist = "Starter Artist",
            ReleaseYear = 1950 + index,
            YearSource = YearSource.Deezer,
        }).ToList();

        await using var context = _database.CreateDbContext();
        context.Decks.Add(deck);
        context.Tracks.AddRange(tracks);
        await context.SaveChangesAsync();
        context.DeckTracks.AddRange(tracks.Select(track => new DeckTrack { DeckId = deck.Id, TrackId = track.Id }));
        await context.SaveChangesAsync();
        return deck.Id;
    }

    private async Task SetSessionAsync(string roomCode, Action<GameSession> configure)
    {
        Assert.True(RoomCode.TryParse(roomCode, out var parsed));
        await Api().Services.GetRequiredService<GameSessionRegistry>().WithSessionAsync(parsed, session =>
        {
            configure(session);
            return Task.CompletedTask;
        });
    }

    private sealed record StartedRoom(
        string RoomCode,
        Guid SessionId,
        Guid HostPlayerId,
        Guid GuestPlayerId,
        HubClient HostHub,
        HubClient GuestHub);

    private async Task<StartedRoom> StartTwoPlayerGameAsync(string hostToken, string guestToken, int targetCards)
    {
        var hostHttp = CreateApiClient(hostToken);
        var guestHttp = CreateApiClient(guestToken);
        var deckId = await SeedStarterDeckAsync();

        var createRoomResponse = await hostHttp.PostAsJsonAsync("/api/rooms", new { deckId, targetCards });
        Assert.Equal(HttpStatusCode.Created, createRoomResponse.StatusCode);
        var room = (await createRoomResponse.Content.ReadFromJsonAsync<RoomsController.CreateRoomResponse>())!;

        var hostJoin = (await (await hostHttp.PostAsync($"/api/rooms/{room.RoomCode}/join", content: null))
            .Content.ReadFromJsonAsync<RoomsController.JoinRoomResponse>())!;
        var guestJoin = (await (await guestHttp.PostAsync($"/api/rooms/{room.RoomCode}/join", content: null))
            .Content.ReadFromJsonAsync<RoomsController.JoinRoomResponse>())!;

        var hostHub = await ConnectHubAsync(hostToken);
        await hostHub.InvokeAsync("JoinRoom", new { roomCode = room.RoomCode });
        await hostHub.WaitForAsync("PlayerJoined", payload => payload.GetProperty("playerId").GetGuid() == hostJoin.PlayerId);

        var guestHub = await ConnectHubAsync(guestToken);
        await guestHub.InvokeAsync("JoinRoom", new { roomCode = room.RoomCode });
        await guestHub.WaitForAsync("PlayerJoined", payload => payload.GetProperty("playerId").GetGuid() == guestJoin.PlayerId);

        await guestHub.InvokeAsync("SetReady", new { ready = true });
        await hostHub.WaitForAsync("PlayerReadyChanged");
        await hostHub.InvokeAsync("StartGame");
        await hostHub.WaitForAsync("GameStarted");

        return new StartedRoom(room.RoomCode, room.SessionId, hostJoin.PlayerId, guestJoin.PlayerId, hostHub, guestHub);
    }

    private async Task<Guid> BeginTurnAndFetchAudioAsync(
        HubClient hub, HttpClient anonymous, int turnNth, int audioNth)
    {
        _time.Advance(TimeSpan.FromSeconds(5));
        await Api().Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
        await hub.WaitForAsync("TurnStarted", nth: turnNth);
        var audioToken = (await hub.WaitForAsync("AudioReady", nth: audioNth)).GetProperty("audioToken").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync($"/api/audio/{audioToken}")).StatusCode);
        return audioToken;
    }

    // Plays through auth, guest creation, room creation, pause/resume, audio fetch, guess (earning a game token),
    // GameError, RoundResolved, deadline auto-placement, skip (spending the game token) and GameEnded, guarding
    // logs (#169) and /metrics (#170, #171, #172) at every checkpoint.
    [Fact]
    public async Task PlayingAGame_NeverLeaksHiddenStateOrTokens_ToLogsOrMetrics()
    {
        var anonymous = CreateApiClient();
        var metrics = CreateMetricsClient();

        // Console must not have a lower LogLevel override than the shared Logging:LogLevel our capture observes.
        var consoleOverrides = Api().Services.GetRequiredService<IConfiguration>()
            .GetSection("Logging:Console:LogLevel")
            .GetChildren();
        Assert.Empty(consoleOverrides);
        Assert.Contains(_logs.Snapshot(), entry =>
            entry.Message.Contains("Hosting environment: Production", StringComparison.Ordinal));

        // 1. Visitor & auth flows (#172): register, login, refresh, guest.
        var hostEmail = $"ada-{Guid.NewGuid():N}@example.com";
        var hostPassword = $"Guard1{Guid.NewGuid():N}";
        const string hostDisplayName = "Ada Lovelace";
        Assert.Equal(HttpStatusCode.Created,
            (await anonymous.PostAsJsonAsync("/api/auth/register",
                new { email = hostEmail, password = hostPassword, displayName = hostDisplayName })).StatusCode);

        var loginResponse = await anonymous.PostAsJsonAsync("/api/auth/login",
            new { email = hostEmail, password = hostPassword });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var login = (await loginResponse.Content.ReadFromJsonAsync<AuthController.LoginResponse>())!;

        var refreshResponse = await anonymous.PostAsJsonAsync("/api/auth/refresh",
            new { refreshToken = login.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, refreshResponse.StatusCode);
        var refreshed = (await refreshResponse.Content.ReadFromJsonAsync<AuthController.TokenPairResponse>())!;

        var guestResponse = await anonymous.PostAsync("/api/auth/guest", content: null);
        Assert.Equal(HttpStatusCode.OK, guestResponse.StatusCode);
        var guest = (await guestResponse.Content.ReadFromJsonAsync<AuthController.GuestResponse>())!;

        var authTokens = new[]
        {
            login.AccessToken,
            login.RefreshToken,
            refreshed.AccessToken,
            refreshed.RefreshToken,
            guest.Token,
        };

        // 2. Create room, join over REST, attach over SignalR (?access_token=) and start game.
        var room = await StartTwoPlayerGameAsync(refreshed.AccessToken, guest.Token, targetCards: 3);

        var forbiddenMetricIdentities = new[]
        {
            room.RoomCode,
            room.SessionId.ToString(),
            room.HostPlayerId.ToString(),
            room.GuestPlayerId.ToString(),
            login.User.Id.ToString(),
            guest.PlayerId.ToString(),
            hostDisplayName,
            guest.DisplayName,
            hostEmail,
            hostPassword,
        };

        var round1Track = MonitoringLeakGuard.DefaultSentinelTrack();
        var round2Track = MonitoringLeakGuard.SentinelTrack(
            "Cobalt Nebula Waltz", "Static Meridian Quartet", 1993, 928374651, "sentinel-spotify-track-beta");
        var skippedTrack = MonitoringLeakGuard.SentinelTrack(
            "Skipped Phantom Overture", "Hidden Clockwork Trio", 1974, 938475612, "sentinel-spotify-track-gamma");
        var replacementTrack = MonitoringLeakGuard.SentinelTrack(
            "Crimson Compass Anthem", "Midnight Signal Choir", 2004, 948576123, "sentinel-spotify-track-delta");

        await SetSessionAsync(room.RoomCode, session =>
        {
            foreach (var card in session.FindSeat(room.HostPlayerId)!.Timeline.Cards)
            {
                card.ReleaseYear = 1980;
            }

            var pile = new DrawPile([round1Track], new Random(0));
            pile.ReturnToBottom(round2Track);
            pile.ReturnToBottom(skippedTrack);
            pile.ReturnToBottom(replacementTrack);
            session.DrawPile = pile;
        });

        var audioTokens = new List<Guid>();
        var scanner = Api().Services.GetRequiredService<DeadlineScannerService>();

        // 3. Round 1 (Host): start turn, fetch audio, trigger GameError, pause/resume, submit correct guess & pick.
        audioTokens.Add(await BeginTurnAndFetchAudioAsync(room.HostHub, anonymous, turnNth: 1, audioNth: 1));

        // Trigger a GameError from the non-active player to exercise cronotune_game_errors_total.
        await room.GuestHub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = (int?)null, upperBoundYear = (int?)null });
        await room.GuestHub.WaitForErrorAsync(GameErrorCodes.NotYourTurn);

        // Pause and check /metrics while paused, then resume and fetch the fresh Audio token.
        await room.HostHub.InvokeAsync("PauseGame");
        await room.HostHub.WaitForAsync("GamePaused");
        var pausedMetrics = await metrics.GetStringAsync("/metrics");
        Assert.Contains("cronotune_rooms{phase=\"paused\"} 1\n", pausedMetrics);
        MonitoringLeakGuard.AssertMetricsUseOnlyFixedEnumLabels(pausedMetrics);

        await room.HostHub.InvokeAsync("ResumeGame");
        await room.HostHub.WaitForAsync("GameResumed");
        var resumedAudioToken = (await room.HostHub.WaitForAsync("AudioReady", nth: 2)).GetProperty("audioToken").GetGuid();
        audioTokens.Add(resumedAudioToken);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync($"/api/audio/{resumedAudioToken}")).StatusCode);

        // Correct guess creates a hidden pending game token award: before RoundResolved, it must produce zero diff
        // in both logs and /metrics (so nobody can tell a right guess from a wrong one, whatever wording is used).
        var logCountBeforeGuess = _logs.Snapshot().Count;
        var metricsBeforeGuess = await metrics.GetStringAsync("/metrics");
        await room.HostHub.InvokeAsync("SubmitGuess", new { title = round1Track.Title, artist = round1Track.Artist });
        await room.HostHub.InvokeAsync("SelectPlacement", new { lowerBoundYear = 1980, upperBoundYear = (int?)null });
        Assert.Equal(logCountBeforeGuess, _logs.Snapshot().Count);
        Assert.Equal(metricsBeforeGuess, await metrics.GetStringAsync("/metrics"));

        // Checkpoint before Round 1 resolves: neither logs nor /metrics may reveal Track identity, tokens or award.
        var beforeRound1ResolvedLogs = _logs.RenderAll();
        var beforeRound1ResolvedMetrics = await metrics.GetStringAsync("/metrics");
        var beforeRound1Secrets = new HiddenStateSnapshot(
            HiddenTracks: [round1Track, round2Track, skippedTrack, replacementTrack],
            AuthTokens: authTokens,
            AudioTokens: audioTokens);

        MonitoringLeakGuard.AssertNoHiddenState(beforeRound1ResolvedLogs, beforeRound1Secrets, source: "logs (before Round 1 resolved)");
        MonitoringLeakGuard.AssertNoHiddenState(beforeRound1ResolvedMetrics, beforeRound1Secrets, source: "/metrics (before Round 1 resolved)");
        MonitoringLeakGuard.AssertNoIdentityValues(beforeRound1ResolvedMetrics, forbiddenMetricIdentities, source: "/metrics (before Round 1 resolved)");
        MonitoringLeakGuard.AssertMetricsUseOnlyFixedEnumLabels(beforeRound1ResolvedMetrics);

        // Confirm the instrumentation itself is active before RoundResolved.
        Assert.Contains("cronotune_guests_created_total 1\n", beforeRound1ResolvedMetrics);
        Assert.Contains("cronotune_registrations_total 1\n", beforeRound1ResolvedMetrics);
        Assert.Contains("cronotune_logins_total 1\n", beforeRound1ResolvedMetrics);
        Assert.Contains("cronotune_rooms_created_total 1\n", beforeRound1ResolvedMetrics);
        Assert.Contains("cronotune_games_started_total 1\n", beforeRound1ResolvedMetrics);
        Assert.Contains("cronotune_rooms{phase=\"in_game\"} 1\n", beforeRound1ResolvedMetrics);
        Assert.Contains("cronotune_connected_seats 2\n", beforeRound1ResolvedMetrics);
        Assert.Contains("cronotune_game_errors_total{code=\"NotYourTurn\"} 1\n", beforeRound1ResolvedMetrics);

        // Resolve Round 1: Host earns the card (2 cards) and the game token (1 token).
        await room.HostHub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = 1980, upperBoundYear = (int?)null });
        var round1Resolved = await room.HostHub.WaitForAsync("RoundResolved");
        Assert.Equal("Correct", round1Resolved.GetProperty("outcome").GetString());
        Assert.True(round1Resolved.GetProperty("tokenAwarded").GetBoolean());
        await room.HostHub.WaitForAsync("TokensChanged");

        // 4. Round 2 (Guest): resolves by deadline, exercising cronotune_deadline_placements_total.
        audioTokens.Add(await BeginTurnAndFetchAudioAsync(room.GuestHub, anonymous, turnNth: 2, audioNth: 3));

        var beforeRound2Secrets = new HiddenStateSnapshot(
            HiddenTracks: [round2Track, skippedTrack, replacementTrack],
            AuthTokens: authTokens,
            AudioTokens: audioTokens);
        MonitoringLeakGuard.AssertNoHiddenState(_logs.RenderAll(), beforeRound2Secrets, source: "logs (before Round 2 resolved)");
        MonitoringLeakGuard.AssertNoHiddenState(await metrics.GetStringAsync("/metrics"), beforeRound2Secrets, source: "/metrics (before Round 2 resolved)");

        _time.Advance(TimeSpan.FromSeconds(45));
        await scanner.ScanOnceAsync();
        await room.GuestHub.WaitForAsync("RoundResolved", nth: 2);

        // 5. Round 3 (Host): spend the earned game token to skip, draw replacement, then place to win.
        audioTokens.Add(await BeginTurnAndFetchAudioAsync(room.HostHub, anonymous, turnNth: 3, audioNth: 4));

        await room.HostHub.InvokeAsync("UseSkipToken");
        var replacementAudioToken = (await room.HostHub.WaitForAsync("AudioReady", nth: 5)).GetProperty("audioToken").GetGuid();
        audioTokens.Add(replacementAudioToken);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync($"/api/audio/{replacementAudioToken}")).StatusCode);

        // Checkpoint before Round 3 resolves: neither the skipped track nor the replacement track may leak.
        var beforeRound3Secrets = new HiddenStateSnapshot(
            HiddenTracks: [skippedTrack, replacementTrack],
            AuthTokens: authTokens,
            AudioTokens: audioTokens);
        var beforeRound3Metrics = await metrics.GetStringAsync("/metrics");
        MonitoringLeakGuard.AssertNoHiddenState(_logs.RenderAll(), beforeRound3Secrets, source: "logs (before Round 3 resolved)");
        MonitoringLeakGuard.AssertNoHiddenState(beforeRound3Metrics, beforeRound3Secrets, source: "/metrics (before Round 3 resolved)");
        MonitoringLeakGuard.AssertMetricsUseOnlyFixedEnumLabels(beforeRound3Metrics);

        await room.HostHub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = 1987, upperBoundYear = (int?)null });
        await room.HostHub.WaitForAsync("RoundResolved", nth: 3);
        await room.HostHub.WaitForAsync("GameEnded");

        // 6. Final checkpoint after GameEnded: logs still carry no tokens or unresolved (skipped) track identity;
        //    /metrics carries no Track, token, player or room identity and only fixed-enum labels.
        var finalLogs = _logs.RenderAll();
        var finalMetrics = await metrics.GetStringAsync("/metrics");

        MonitoringLeakGuard.AssertNoHiddenState(
            finalLogs,
            new HiddenStateSnapshot([skippedTrack], authTokens, audioTokens),
            source: "logs (after GameEnded)");
        MonitoringLeakGuard.AssertNoHiddenState(
            finalMetrics,
            new HiddenStateSnapshot([round1Track, round2Track, skippedTrack, replacementTrack], authTokens, audioTokens),
            source: "/metrics (after GameEnded)");
        MonitoringLeakGuard.AssertNoIdentityValues(finalMetrics, forbiddenMetricIdentities, source: "/metrics (after GameEnded)");
        MonitoringLeakGuard.AssertMetricsUseOnlyFixedEnumLabels(finalMetrics);

        // Confirm every #171 counter path fired during the game.
        Assert.Contains("cronotune_games_ended_total{outcome=\"finished\"} 1\n", finalMetrics);
        Assert.Contains("cronotune_skips_total 1\n", finalMetrics);
        Assert.Contains("cronotune_deadline_placements_total 1\n", finalMetrics);
        Assert.Contains("cronotune_rounds_resolved_total{outcome=\"correct\"}", finalMetrics);
    }

    // A failing Deezer fetch logs at Warning in Production; it must still not leak the hidden Track (including its
    // Deezer id) or any token before RoundResolved.
    [Fact]
    public async Task FailedPreviewFetch_BeforeRoundResolved_DoesNotLeakTrackIdentityOrTokens()
    {
        _previewHttp.Status = HttpStatusCode.ServiceUnavailable;
        var anonymous = CreateApiClient();
        var metrics = CreateMetricsClient();

        var hostGuest = (await (await anonymous.PostAsync("/api/auth/guest", content: null))
            .Content.ReadFromJsonAsync<AuthController.GuestResponse>())!;
        var otherGuest = (await (await anonymous.PostAsync("/api/auth/guest", content: null))
            .Content.ReadFromJsonAsync<AuthController.GuestResponse>())!;

        var room = await StartTwoPlayerGameAsync(hostGuest.Token, otherGuest.Token, targetCards: 5);

        var hiddenTrack = MonitoringLeakGuard.DefaultSentinelTrack();
        await SetSessionAsync(room.RoomCode, session => session.DrawPile = new DrawPile([hiddenTrack], new Random(0)));

        _time.Advance(TimeSpan.FromSeconds(5));
        await Api().Services.GetRequiredService<DeadlineScannerService>().ScanOnceAsync();
        await room.HostHub.WaitForAsync("TurnStarted");

        // Confirm the warning path actually wrote to our Production log capture (so the assertion is not vacuous).
        Assert.Contains(_logs.Snapshot(), entry =>
            entry.Level == LogLevel.Warning && entry.Category.Contains("AudioTokenService", StringComparison.Ordinal));

        var secrets = new HiddenStateSnapshot([hiddenTrack], [hostGuest.Token, otherGuest.Token], []);
        var capturedLogs = _logs.RenderAll();
        var metricsBody = await metrics.GetStringAsync("/metrics");

        MonitoringLeakGuard.AssertNoHiddenState(capturedLogs, secrets, source: "logs (failed preview fetch before RoundResolved)");
        MonitoringLeakGuard.AssertNoHiddenState(metricsBody, secrets, source: "/metrics (failed preview fetch before RoundResolved)");
        MonitoringLeakGuard.AssertMetricsUseOnlyFixedEnumLabels(metricsBody);
    }
}

// Pure unit self-tests for the guard helpers (no Postgres fixture required): prove every leak category fails.
public sealed class HiddenStateLeakGuardSelfTests
{
    [Theory]
    [InlineData("Track title in message", "Now playing Whispered Quantum Melody")]
    [InlineData("Track artist in message", "Artist is Velvet Telemetry Orchestra")]
    [InlineData("Track year in message", "Track released in 1987")]
    [InlineData("Track year adjacent to hex letters", "card1987")]
    [InlineData("Track Deezer id in message", "GET https://api.deezer.com/track/918273645")]
    [InlineData("Track Spotify id in message", "spotify=sentinel-spotify-track-alpha")]
    [InlineData("Auth token in message", "ws /hubs/game?access_token=eyJ.user-access.sig")]
    [InlineData("Refresh token in message", "refresh=opaque-refresh-secret-value")]
    [InlineData("Audio token in message", "GET /api/audio/11111111-2222-3333-4444-555555555555")]
    [InlineData("Audio token without dashes", "token=11111111222233334444555555555555")]
    public void Guard_FailsWhenHiddenStateOrTokenAppearsInOutput(string _, string leakedLine)
    {
        var track = MonitoringLeakGuard.DefaultSentinelTrack();
        var audioToken = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var secrets = new HiddenStateSnapshot(
            HiddenTracks: [track],
            AuthTokens: ["eyJ.user-access.sig", "opaque-refresh-secret-value"],
            AudioTokens: [audioToken]);

        Assert.Throws<FailException>(() => MonitoringLeakGuard.AssertNoHiddenState(leakedLine, secrets, source: "logs"));
        Assert.Throws<FailException>(() => MonitoringLeakGuard.AssertNoHiddenState(leakedLine, secrets, source: "/metrics"));
    }

    [Theory]
    [InlineData("cronotune_rooms{phase=\"lobby\",room=\"ABCDEF\"} 1\n")]
    [InlineData("cronotune_connected_seats{player=\"Ada\"} 1\n")]
    [InlineData("cronotune_rounds_resolved_total{outcome=\"correct\",track=\"Whispered Quantum Melody\"} 1\n")]
    [InlineData("cronotune_games_ended_total{outcome=\"unexpected_dynamic_value\"} 1\n")]
    [InlineData("cronotune_games_ended_total{outcome=\"finished\\\\n\"} 1\n")]
    [InlineData("cronotune_custom_metric{room_code=\"ABCDEF\"} 1\n")]
    public void Guard_FailsWhenMetricsCarryNonEnumOrIdentityLabels(string poisonedMetrics)
    {
        Assert.Throws<FailException>(() => MonitoringLeakGuard.AssertMetricsUseOnlyFixedEnumLabels(poisonedMetrics));
    }

    [Fact]
    public void Guard_CatchesLeaksAcrossLogMessageStateScopeAndException_WithoutUuidYearFalsePositives()
    {
        var track = MonitoringLeakGuard.DefaultSentinelTrack();
        var audioToken = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var secrets = new HiddenStateSnapshot([track], ["eyJ.secret.jwt"], [audioToken]);

        // A random UUID whose middle segment happens to equal the release year is not a year leak.
        MonitoringLeakGuard.AssertNoHiddenState(
            "Could not fetch audio for round da4ba810-1987-42c3-8144-0b3ddbdc2f92.",
            secrets,
            source: "logs");

        // Leaks hidden in structured state, active scopes or exceptions are still caught by the logger capture.
        var channels = new Action<CapturingLoggerProvider>[]
        {
            capture => capture.CreateLogger("Test").LogInformation("Leaked {Title}", track.Title),
            capture => capture.CreateLogger("Test").Log(
                LogLevel.Information,
                eventId: default,
                state: new KeyValuePair<string, object?>[] { new("HiddenArtist", track.Artist) },
                exception: null,
                formatter: (_, _) => "opaque message"),
            capture =>
            {
                capture.SetScopeProvider(new LoggerExternalScopeProvider());
                var logger = capture.CreateLogger("Test");
                using (logger.BeginScope(new Dictionary<string, object?> { ["AudioToken"] = audioToken }))
                {
                    logger.LogInformation("opaque message");
                }
            },
            capture => capture.CreateLogger("Test").LogWarning(
                new InvalidOperationException($"Failed for {track.DeezerId}"), "opaque message"),
        };

        foreach (var emitLeak in channels)
        {
            var capture = new CapturingLoggerProvider();
            emitLeak(capture);
            Assert.Throws<FailException>(() =>
                MonitoringLeakGuard.AssertNoHiddenState(capture.RenderAll(), secrets, source: "logs"));
        }
    }
}

internal sealed record HiddenStateSnapshot(
    IReadOnlyList<Track> HiddenTracks,
    IReadOnlyList<string> AuthTokens,
    IReadOnlyList<Guid> AudioTokens);

internal sealed record MetricSchema(IReadOnlyDictionary<string, IReadOnlySet<string>> AllowedLabels)
{
    public static MetricSchema Unlabelled { get; } =
        new(new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal));

    public static MetricSchema WithEnumLabel(string labelName, IEnumerable<string> allowedValues) =>
        new(new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            [labelName] = allowedValues.ToHashSet(StringComparer.Ordinal),
        });
}

internal static partial class MonitoringLeakGuard
{
    private static readonly IReadOnlyDictionary<string, MetricSchema> AllowedMetrics =
        new Dictionary<string, MetricSchema>(StringComparer.Ordinal)
        {
            ["cronotune_rooms"] = MetricSchema.WithEnumLabel("phase", ["lobby", "in_game", "paused"]),
            ["cronotune_connected_seats"] = MetricSchema.Unlabelled,
            ["cronotune_games_started_total"] = MetricSchema.Unlabelled,
            ["cronotune_games_ended_total"] = MetricSchema.WithEnumLabel("outcome", ["finished", "abandoned"]),
            ["cronotune_rounds_resolved_total"] = MetricSchema.WithEnumLabel("outcome", ["correct", "incorrect"]),
            ["cronotune_skips_total"] = MetricSchema.Unlabelled,
            ["cronotune_deadline_placements_total"] = MetricSchema.Unlabelled,
            ["cronotune_game_errors_total"] = MetricSchema.WithEnumLabel(
                "code",
                typeof(GameErrorCodes).GetFields().Select(field => (string)field.GetRawConstantValue()!)),
            ["cronotune_guests_created_total"] = MetricSchema.Unlabelled,
            ["cronotune_logins_total"] = MetricSchema.Unlabelled,
            ["cronotune_registrations_total"] = MetricSchema.Unlabelled,
            ["cronotune_rooms_created_total"] = MetricSchema.Unlabelled,
        };

    public static Track DefaultSentinelTrack() => SentinelTrack(
        "Whispered Quantum Melody", "Velvet Telemetry Orchestra", 1987, 918273645, "sentinel-spotify-track-alpha");

    public static Track SentinelTrack(string title, string artist, int year, long deezerId, string spotifyId) => new()
    {
        Title = title,
        Artist = artist,
        ReleaseYear = year,
        DeezerId = deezerId,
        SpotifyId = spotifyId,
        YearSource = YearSource.Deezer,
    };

    public static void AssertNoHiddenState(string output, HiddenStateSnapshot secrets, string source)
    {
        foreach (var track in secrets.HiddenTracks)
        {
            AssertDoesNotContain(output, track.Title, $"track title in {source}");
            AssertDoesNotContain(output, track.Artist, $"track artist in {source}");
            AssertDoesNotContainStandaloneNumber(output, track.ReleaseYear, $"track release year in {source}");
            if (track.DeezerId is { } deezerId)
            {
                AssertDoesNotContain(output, deezerId.ToString(), $"track Deezer id in {source}");
            }

            AssertDoesNotContain(output, track.SpotifyId, $"track Spotify id in {source}");
        }

        foreach (var token in secrets.AuthTokens)
        {
            AssertDoesNotContain(output, token, $"auth token in {source}");
        }

        foreach (var audioToken in secrets.AudioTokens)
        {
            AssertDoesNotContain(output, audioToken.ToString("D"), $"Audio token in {source}");
            AssertDoesNotContain(output, audioToken.ToString("N"), $"Audio token (compact) in {source}");
        }
    }

    public static void AssertNoIdentityValues(string output, IReadOnlyList<string> identityValues, string source)
    {
        foreach (var value in identityValues)
        {
            AssertDoesNotContain(output, value, $"player or room identity value in {source}");
        }
    }

    public static void AssertMetricsUseOnlyFixedEnumLabels(string metricsBody)
    {
        var parsedSamples = 0;
        foreach (var rawLine in metricsBody.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            parsedSamples++;
            var match = SampleLineRegex().Match(line);
            if (!match.Success)
            {
                Assert.Fail($"Could not parse Prometheus sample line: '{line}'.");
            }

            var metricName = match.Groups["name"].Value;
            if (!AllowedMetrics.TryGetValue(metricName, out var schema))
            {
                Assert.Fail($"Unexpected metric '{metricName}' on /metrics (register its fixed-enum label schema in {nameof(MonitoringLeakGuard)}).");
            }

            var actualLabels = ParseLabels(match.Groups["labels"].Value, line);
            if (actualLabels.Count != schema.AllowedLabels.Count)
            {
                Assert.Fail($"Metric '{metricName}' has labels [{string.Join(", ", actualLabels.Keys)}] but only [{string.Join(", ", schema.AllowedLabels.Keys)}] are allowed.");
            }

            foreach (var (labelName, labelValue) in actualLabels)
            {
                if (!schema.AllowedLabels.TryGetValue(labelName, out var allowedValues))
                {
                    Assert.Fail($"Metric '{metricName}' carries disallowed label '{labelName}' (value '{labelValue}').");
                }

                if (!allowedValues.Contains(labelValue))
                {
                    Assert.Fail($"Metric '{metricName}' label '{labelName}' has value '{labelValue}', which is outside the fixed enum [{string.Join(", ", allowedValues)}].");
                }
            }
        }

        if (parsedSamples == 0)
        {
            Assert.Fail("/metrics returned no samples.");
        }
    }

    private static void AssertDoesNotContain(string output, string forbidden, string description)
    {
        if (string.IsNullOrEmpty(forbidden))
        {
            return;
        }

        if (output.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
        {
            Assert.Fail($"Leaked {description}: found '{forbidden}'.");
        }
    }

    private static void AssertDoesNotContainStandaloneNumber(string output, int number, string description)
    {
        // Strip canonical UUIDs before checking 4-digit release years so a random RoundId segment like -1987- cannot flake.
        var withoutUuids = CanonicalUuidRegex().Replace(output, string.Empty);
        var pattern = $@"(?<![0-9]){Regex.Escape(number.ToString())}(?![0-9])";
        if (Regex.IsMatch(withoutUuids, pattern))
        {
            Assert.Fail($"Leaked {description}: found standalone '{number}'.");
        }
    }

    private static Dictionary<string, string> ParseLabels(string labelsText, string fullLine)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(labelsText))
        {
            return result;
        }

        var index = 0;
        while (index < labelsText.Length)
        {
            var match = LabelPairRegex().Match(labelsText, index);
            if (!match.Success || match.Index != index)
            {
                Assert.Fail($"Could not parse labels '{labelsText}' in sample line '{fullLine}'.");
            }

            var name = match.Groups["name"].Value;
            var value = UnescapePrometheusLabel(match.Groups["value"].Value);
            result[name] = value;
            index = match.Index + match.Length;
            if (index < labelsText.Length)
            {
                if (labelsText[index] != ',')
                {
                    Assert.Fail($"Expected ',' between labels in sample line '{fullLine}'.");
                }

                index++;
            }
        }

        return result;
    }

    private static string UnescapePrometheusLabel(string escaped)
    {
        var sb = new StringBuilder(escaped.Length);
        for (var i = 0; i < escaped.Length; i++)
        {
            if (escaped[i] == '\\' && i + 1 < escaped.Length)
            {
                i++;
                sb.Append(escaped[i] switch
                {
                    'n' => '\n',
                    '"' => '"',
                    '\\' => '\\',
                    var other => other,
                });
            }
            else
            {
                sb.Append(escaped[i]);
            }
        }

        return sb.ToString();
    }

    [GeneratedRegex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex CanonicalUuidRegex();

    [GeneratedRegex(@"^(?<name>[a-zA-Z_:][a-zA-Z0-9_:]*)(?:\{(?<labels>.*)\})?\s+\S+(?:\s+\S+)?$")]
    private static partial Regex SampleLineRegex();

    [GeneratedRegex(@"(?<name>[a-zA-Z_][a-zA-Z0-9_]*)=""(?<value>(?:\\.|[^""\\])*)""")]
    private static partial Regex LabelPairRegex();
}

// Captures every log record passing the host's configured Logging:LogLevel filters, including structured state,
// active scopes and exceptions, without touching Console.Out.
internal sealed class CapturingLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private readonly ConcurrentQueue<CapturedLog> _entries = new();
    private IExternalScopeProvider? _scopes;

    public IReadOnlyList<CapturedLog> Snapshot() => [.. _entries];

    public string RenderAll() => string.Join('\n', _entries.Select(entry => entry.Rendered));

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, this);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public void Dispose() { }

    private void Record(string category, LogLevel level, string message, object? state, Exception? exception)
    {
        var sb = new StringBuilder();
        sb.Append('[').Append(level).Append("] ").Append(category).Append(": ").Append(message);
        AppendStructuredObject(sb, state, prefix: string.Empty, fallbackKey: "state");
        _scopes?.ForEachScope((scope, builder) =>
            AppendStructuredObject(builder, scope, prefix: "scope.", fallbackKey: "scope"), sb);

        if (exception is not null)
        {
            sb.Append(" exception=").Append(exception);
        }

        _entries.Enqueue(new CapturedLog(category, level, message, sb.ToString()));
    }

    private static void AppendStructuredObject(StringBuilder sb, object? value, string prefix, string fallbackKey)
    {
        if (value is IEnumerable<KeyValuePair<string, object?>> properties)
        {
            foreach (var (key, propValue) in properties)
            {
                if (key == "{OriginalFormat}")
                {
                    continue;
                }

                sb.Append(' ').Append(prefix).Append(key).Append('=').Append(propValue);
            }
        }
        else if (value is not null)
        {
            sb.Append(' ').Append(fallbackKey).Append('=').Append(value);
        }
    }

    private sealed class CapturingLogger(string category, CapturingLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull =>
            provider._scopes?.Push(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            provider.Record(category, logLevel, formatter(state, exception), state, exception);
        }
    }
}

internal sealed record CapturedLog(string Category, LogLevel Level, string Message, string Rendered);
