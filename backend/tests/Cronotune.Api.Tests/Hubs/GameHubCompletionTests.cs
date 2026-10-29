using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Cronotune.Api.BackgroundServices;
using Cronotune.Application.Abstractions;
using Cronotune.Application.Game;
using Cronotune.Domain.Entities;
using Cronotune.Infrastructure.Persistence.Audit;
using Cronotune.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Hubs;

public sealed partial class GameHubTests
{
    [Fact]
    public async Task WinningPlacement_EndsForBothClients_AndPersistsCompetitionRanksOnce()
    {
        var (code, sessionId, host, guest) = await LobbyAsync();
        var tied = await JoinAsync(code, "Tied");
        var last = await JoinAsync(code, "Last");
        foreach (var player in new[] { guest, tied, last })
        {
            await player.Hub.InvokeAsync("SetReady", new { ready = true });
        }
        await host.Hub.InvokeAsync("StartGame");
        await host.Hub.WaitForAsync("GameStarted");
        await SetSessionAsync(code, session =>
        {
            AddCards(session.FindSeat(host.PlayerId)!, 9);
            AddCards(session.FindSeat(guest.PlayerId)!, 6);
            AddCards(session.FindSeat(tied.PlayerId)!, 6);
        });
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        await PreparePlacementAsync(code, host);
        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = 1980, upperBoundYear = (int?)null });
        foreach (var player in new[] { host, guest, tied, last })
        {
            var ended = await player.Hub.WaitForAsync("GameEnded");
            Assert.Equal(host.PlayerId, ended.GetProperty("winnerId").GetGuid());
            Assert.Equal(new[] { 1, 2, 2, 4 }, ended.GetProperty("finalStandings").EnumerateArray()
                .Select(s => s.GetProperty("finalRank").GetInt32()));
        }
        // Neither repeated submissions nor later scanner passes may write or start another turn.
        await host.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = 1980, upperBoundYear = (int?)null });
        await host.Hub.WaitForErrorAsync("PlacementNotAllowed");
        _time.Advance(TimeSpan.FromMinutes(1));
        await scanner.ScanOnceAsync();
        Assert.Single(host.Hub.Received, e => e.Name == "TurnStarted");
        Assert.Single(host.Hub.Received, e => e.Name == "GameEnded");
        await using var context = _database.CreateDbContext();
        var rows = await context.GameResults.Where(r => r.SessionId == sessionId).OrderBy(r => r.FinalRank).ToListAsync();
        Assert.Equal(new[] { (1, 10, true), (2, 6, false), (2, 6, false), (4, 1, false) },
            rows.Select(r => (r.FinalRank, r.CardsAtEnd, r.Won)));
        Assert.Equal(new[] { host.PlayerId, guest.PlayerId, tied.PlayerId, last.PlayerId }.Order(), rows.Select(r => r.PlayerId).Order());
        var stored = await context.GameSessions.SingleAsync(s => s.Id == sessionId);
        Assert.Equal(GameStatus.Finished, stored.Status);
        Assert.NotNull(stored.FinishedAt);
        await AssertNoGuestStatsAsync(sessionId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeckExhaustion_PersistsStatsForRegisteredPlayersOnly_IncludingSpentTokens(bool firstPlacementWrong)
    {
        var (registered, userId) = await RegisteredPlayerAsync();
        var (code, sessionId) = await CreateRoomAsync(registered, await AddDeckAsync(20));
        var hostId = await SeatAsync(registered, code);
        var hub = await ConnectAsync(registered);
        await hub.InvokeAsync("JoinRoom", new { roomCode = code });
        var host = new Player(registered, hostId, hub);
        var guest = await JoinAsync(code, "Guest");
        if (firstPlacementWrong)
        {
            await using var seed = _database.CreateDbContext();
            seed.UserStats.Add(new UserStats { UserId = userId, GamesPlayed = 2, GamesWon = 1,
                CardsPlaced = 8, CardsCorrect = 6, TokensEarned = 5 });
            await seed.SaveChangesAsync();
        }
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.InvokeAsync("StartGame");
        await host.Hub.WaitForAsync("GameStarted");
        await SetSessionAsync(code, session =>
        {
            foreach (var player in session.Players)
            {
                foreach (var card in player.Timeline.Cards) { card.ReleaseYear = 1980; }
            }
            session.DrawPile = new DrawPile(Enumerable.Range(0, 7).Select(_ => MysteryTrack(2000)), new Random(0));
        });
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        for (var turn = 1; turn <= 7; turn++)
        {
            _time.Advance(TimeSpan.FromSeconds(5));
            await scanner.ScanOnceAsync();
            if (turn % 2 == 1)
            {
                await host.Hub.WaitForAsync("TurnStarted", nth: turn);
                await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });
                // Spends the token turn 1's guess earned when that round resolved.
                if (turn == 3)
                {
                    await host.Hub.InvokeAsync("UseSkipToken");
                    await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });
                }
                var wrong = turn == 1 && firstPlacementWrong;
                await host.Hub.InvokeAsync("SubmitPlacement", new
                {
                    lowerBoundYear = wrong ? (int?)null : turn == 1 || (turn == 3 && firstPlacementWrong) ? 1980 : 2000,
                    upperBoundYear = wrong ? 1980 : (int?)null,
                });
            }
            else
            {
                // Timeout placements count too.
                _time.Advance(TimeSpan.FromSeconds(45));
                await scanner.ScanOnceAsync();
            }
            await host.Hub.WaitForAsync("RoundResolved", nth: turn);
        }
        var ended = await host.Hub.WaitForAsync("GameEnded");
        Assert.Equal(firstPlacementWrong ? (Guid?)null : host.PlayerId,
            ended.GetProperty("winnerId").ValueKind == JsonValueKind.Null ? null : ended.GetProperty("winnerId").GetGuid());
        await guest.Hub.WaitForAsync("GameEnded");
        await using var context = _database.CreateDbContext();
        var stats = await context.UserStats.SingleAsync(s => s.UserId == userId);
        Assert.Equal(firstPlacementWrong ? (3, 1, 12, 9, 9) : (1, 1, 4, 4, 4),
            (stats.GamesPlayed, stats.GamesWon, stats.CardsPlaced, stats.CardsCorrect, stats.TokensEarned));
        var rows = await context.GameResults.Where(r => r.SessionId == sessionId).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal(firstPlacementWrong ? new[] { 1, 1 } : new[] { 1, 2 }, rows.Select(r => r.FinalRank).Order());
        Assert.Equal(firstPlacementWrong ? 0 : 1, rows.Count(r => r.Won));
        await AssertNoGuestStatsAsync(sessionId);
    }

    [Fact]
    public async Task FailedCompletion_RollsBackAllAuditWrites_AndScannerRetriesWithoutDoubleCounting()
    {
        var (registered, userId) = await RegisteredPlayerAsync();
        var (code, sessionId) = await CreateRoomAsync(registered, await AddDeckAsync(20));
        var hostId = await SeatAsync(registered, code);
        var hub = await ConnectAsync(registered);
        await hub.InvokeAsync("JoinRoom", new { roomCode = code });
        var guest = await JoinAsync(code, "Guest");
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await hub.InvokeAsync("StartGame");
        await hub.WaitForAsync("GameStarted");
        await SetSessionAsync(code, session => AddCards(session.FindSeat(hostId)!, 9));
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        await PreparePlacementAsync(code, new Player(registered, hostId, hub));
        await hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });
        await using (var context = _database.CreateDbContext())
        {
            // Fail the stats write, after results and session completion have been issued in the transaction.
            await context.Database.ExecuteSqlRawAsync("ALTER TABLE user_stats ADD CONSTRAINT reject_completion CHECK (false) NOT VALID");
        }
        try
        {
            await Assert.ThrowsAsync<Microsoft.AspNetCore.SignalR.HubException>(() => hub.InvokeAsync("SubmitPlacement",
                new { lowerBoundYear = 1980, upperBoundYear = (int?)null }));
            await scanner.ScanOnceAsync(); // A second failed attempt must still leave no partial audit.
            Assert.False(hub.HasReceived("GameEnded"));
            await using var context = _database.CreateDbContext();
            Assert.Empty(await context.GameResults.Where(r => r.SessionId == sessionId).ToListAsync());
            Assert.False(await context.UserStats.AnyAsync(s => s.UserId == userId));
            var stored = await context.GameSessions.SingleAsync(s => s.Id == sessionId);
            Assert.Equal(GameStatus.InProgress, stored.Status);
            Assert.Null(stored.FinishedAt);
        }
        finally
        {
            await using var context = _database.CreateDbContext();
            await context.Database.ExecuteSqlRawAsync("ALTER TABLE user_stats DROP CONSTRAINT reject_completion");
        }
        await scanner.ScanOnceAsync();
        await hub.WaitForAsync("GameEnded");
        await guest.Hub.WaitForAsync("GameEnded");
        await scanner.ScanOnceAsync();
        Assert.Single(hub.Received, e => e.Name == "RoundResolved");
        Assert.Single(hub.Received, e => e.Name == "GameEnded");
        await using var saved = _database.CreateDbContext();
        Assert.Equal(2, await saved.GameResults.CountAsync(r => r.SessionId == sessionId));
        var stats = await saved.UserStats.SingleAsync(s => s.UserId == userId);
        Assert.Equal((1, 1, 1, 1, 1), (stats.GamesPlayed, stats.GamesWon, stats.CardsPlaced, stats.CardsCorrect, stats.TokensEarned));
    }

    [Fact]
    public async Task CompletionCommittedBeforeFailure_IsRetriedAndReturnsToLobbyWithoutDoubleCounting()
    {
        var saveAttempts = 0;
        WrapGameResults(repository => new CommitThenFailOnceResults(repository, () => saveAttempts++));
        var (registered, userId) = await RegisteredPlayerAsync();
        var (code, sessionId, host, guest) = await LobbyAsync(hostIdentity: registered);
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.InvokeAsync("StartGame");
        await host.Hub.WaitForAsync("GameStarted");
        await SetSessionAsync(code, session => AddCards(session.FindSeat(host.PlayerId)!, 9));
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        _time.Advance(TimeSpan.FromSeconds(5));
        await scanner.ScanOnceAsync();
        await PreparePlacementAsync(code, host);
        await host.Hub.InvokeAsync("SubmitGuess", new { title = "Secret Track Title", artist = "Secret Artist Name" });

        await Assert.ThrowsAsync<Microsoft.AspNetCore.SignalR.HubException>(() => host.Hub.InvokeAsync("SubmitPlacement",
            new { lowerBoundYear = 1980, upperBoundYear = (int?)null }));
        await using (var committed = _database.CreateDbContext())
        {
            Assert.Equal(2, await committed.GameResults.CountAsync(result => result.SessionId == sessionId));
            var stats = await committed.UserStats.SingleAsync(row => row.UserId == userId);
            Assert.Equal((1, 1, 1, 1, 1),
                (stats.GamesPlayed, stats.GamesWon, stats.CardsPlaced, stats.CardsCorrect, stats.TokensEarned));
        }

        await scanner.ScanOnceAsync();
        await host.Hub.WaitForAsync("GameEnded");
        await guest.Hub.WaitForAsync("GameEnded");
        await scanner.ScanOnceAsync();
        Assert.Equal(2, saveAttempts);
        await host.Hub.InvokeAsync("ReturnToLobby");
        await host.Hub.WaitForAsync("ReturnedToLobby");
        await guest.Hub.WaitForAsync("ReturnedToLobby");
        _time.Advance(TimeSpan.FromMinutes(1));
        await scanner.ScanOnceAsync();
        await scanner.ScanOnceAsync();
        Assert.Equal(2, saveAttempts);

        Assert.Single(host.Hub.Received, received => received.Name == "GameEnded");
        Assert.Single(guest.Hub.Received, received => received.Name == "GameEnded");
        await using var recovered = _database.CreateDbContext();
        Assert.Equal(2, await recovered.GameResults.CountAsync(result => result.SessionId == sessionId));
        var recoveredStats = await recovered.UserStats.SingleAsync(row => row.UserId == userId);
        Assert.Equal((1, 1, 1, 1, 1),
            (recoveredStats.GamesPlayed, recoveredStats.GamesWon, recoveredStats.CardsPlaced,
                recoveredStats.CardsCorrect, recoveredStats.TokensEarned));
    }

    [Fact]
    public async Task FullGame_TwoHubConnections_PlayFromLobbyToTenCards()
    {
        var (code, sessionId, host, guest) = await LobbyAsync(playableTracks: 40);
        // A catalogue with tied years makes every legal edge placement correct, regardless of shuffle.
        await using (var context = _database.CreateDbContext())
        {
            var deckId = (await context.GameSessions.SingleAsync(s => s.Id == sessionId)).DeckId;
            var trackIds = context.DeckTracks.Where(dt => dt.DeckId == deckId).Select(dt => dt.TrackId);
            await context.Tracks.Where(t => trackIds.Contains(t.Id))
                .ExecuteUpdateAsync(update => update.SetProperty(t => t.ReleaseYear, 1980));
        }
        await guest.Hub.InvokeAsync("SetReady", new { ready = true });
        await host.Hub.InvokeAsync("StartGame");
        await host.Hub.WaitForAsync("GameStarted");
        var scanner = _factory.Services.GetRequiredService<DeadlineScannerService>();
        for (var turn = 1; turn <= 17; turn++)
        {
            _time.Advance(TimeSpan.FromSeconds(5));
            await scanner.ScanOnceAsync();
            var player = turn % 2 == 1 ? host : guest;
            var started = await player.Hub.WaitForAsync("TurnStarted", nth: turn);
            Assert.Equal(player.PlayerId, started.GetProperty("activePlayerId").GetGuid());
            await player.Hub.InvokeAsync("SubmitPlacement", new { lowerBoundYear = 1980, upperBoundYear = (int?)null });
            await host.Hub.WaitForAsync("RoundResolved", nth: turn);
            await guest.Hub.WaitForAsync("RoundResolved", nth: turn);
        }
        foreach (var player in new[] { host, guest })
        {
            var ended = await player.Hub.WaitForAsync("GameEnded");
            Assert.Equal(host.PlayerId, ended.GetProperty("winnerId").GetGuid());
            Assert.Equal(new[] { 10, 9 }, ended.GetProperty("finalStandings").EnumerateArray()
                .Select(s => s.GetProperty("cards").GetInt32()));
        }
        await using var saved = _database.CreateDbContext();
        Assert.Equal(2, await saved.GameResults.CountAsync(r => r.SessionId == sessionId));
    }

    private async Task<(Guest Player, Guid UserId)> RegisteredPlayerAsync()
    {
        var http = _factory.CreateClient();
        _disposables.Add(http);
        var email = $"{Guid.NewGuid():N}@example.test";
        var registration = await http.PostAsJsonAsync("/api/auth/register",
            new { email, password = "StrongPassword123!", displayName = "Registered" });
        registration.EnsureSuccessStatusCode();
        var login = await (await http.PostAsJsonAsync("/api/auth/login",
            new { email, password = "StrongPassword123!" })).Content.ReadFromJsonAsync<JsonElement>();
        var token = login.GetProperty("accessToken").GetString()!;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (new Guest(token, http, "Registered"), login.GetProperty("user").GetProperty("id").GetGuid());
    }

    private async Task AssertNoGuestStatsAsync(Guid sessionId)
    {
        await using var context = _database.CreateDbContext();
        var guestIds = await context.GamePlayers.Where(p => p.SessionId == sessionId && p.GuestId != null)
            .Select(p => p.GuestId!.Value).ToListAsync();
        Assert.False(await context.UserStats.AnyAsync(s => guestIds.Contains(s.UserId)));
    }

    private static void AddCards(GamePlayer player, int total)
    {
        while (player.Timeline.Cards.Count < total)
        {
            player.Timeline.AddCard(MysteryTrack(1980));
        }
    }

    private sealed class CommitThenFailOnceResults(IGameResultRepository inner, Action recordAttempt) : IGameResultRepository
    {
        private int _shouldFail = 1;

        public async Task SaveResultsAsync(
            Guid sessionId, IReadOnlyCollection<FinalStanding> standings, CancellationToken cancellationToken = default)
        {
            recordAttempt();
            await inner.SaveResultsAsync(sessionId, standings, cancellationToken);
            if (Interlocked.Exchange(ref _shouldFail, 0) == 1)
            {
                throw new InvalidOperationException("The commit acknowledgement was lost.");
            }
        }
    }
}
