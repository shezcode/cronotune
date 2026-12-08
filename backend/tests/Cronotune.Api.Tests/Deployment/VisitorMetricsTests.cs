using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Cronotune.Api.Controllers;
using Cronotune.Api.Tests.Auth;
using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;

namespace Cronotune.Api.Tests.Deployment;

// Visitor counters (#172): Guests created, logins, registrations and rooms created on /metrics.
public sealed class VisitorMetricsTests : IClassFixture<TestDatabase>, IDisposable
{
    private readonly TestDatabase _database;
    private readonly AuthApiFactory _factory;
    private readonly HttpClient _client;
    private readonly HttpClient _metricsClient;

    public VisitorMetricsTests(TestDatabase database)
    {
        _database = database;
        _factory = new AuthApiFactory
        {
            ConnectionString = database.ConnectionString,
            DisableBackgroundServices = true,
        };
        _client = _factory.CreateClient();
        _metricsClient = _factory.CreateClient();
        _metricsClient.DefaultRequestHeaders.Add(AuthApiFactory.LocalPortHeader, LiveActivityMetrics.Port.ToString());
    }

    public void Dispose()
    {
        _metricsClient.Dispose();
        _client.Dispose();
        _factory.Dispose();
    }

    private static string NewEmail() => $"{Guid.NewGuid():N}@example.com";

    private static string NewPassword() => $"Ab1{Guid.NewGuid():N}";

    private Task<string> ScrapeMetricsAsync() => _metricsClient.GetStringAsync("/metrics");

    private Task<HttpResponseMessage> RegisterAsync(string email, string password, string displayName = "Ada") =>
        _client.PostAsJsonAsync("/api/auth/register", new { email, password, displayName });

    private Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        _client.PostAsJsonAsync("/api/auth/login", new { email, password });

    private Task<HttpResponseMessage> CreateRoomAsync(Guid deckId, int targetCards = 10, bool solo = false) =>
        _client.PostAsJsonAsync("/api/rooms", new { deckId, targetCards, solo });

    [Fact]
    public async Task GuestCreation_IncrementsGuestsCreatedCounterOnce_WithNoPlayerValues()
    {
        var response = await _client.PostAsync("/api/auth/guest", content: null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var guest = (await response.Content.ReadFromJsonAsync<AuthController.GuestResponse>())!;

        var body = await ScrapeMetricsAsync();

        Assert.Contains("cronotune_guests_created_total 1\n", body);
        Assert.DoesNotContain("cronotune_guests_created_total{", body);
        Assert.DoesNotContain(guest.PlayerId.ToString(), body);
        Assert.DoesNotContain(guest.DisplayName, body);
    }

    [Fact]
    public async Task Registration_CountsOnlySucceededRegistrations_WithNoPlayerValues()
    {
        var email = NewEmail();
        var password = NewPassword();
        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAsync("not-an-email", password)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAsync(email, password, displayName: "\u200B\u200B")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await RegisterAsync(email, password, displayName: "Ada Lovelace")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await RegisterAsync(email, password, displayName: "Ada Lovelace")).StatusCode);

        var body = await ScrapeMetricsAsync();

        Assert.Contains("cronotune_registrations_total 1\n", body);
        Assert.DoesNotContain("cronotune_registrations_total{", body);
        Assert.DoesNotContain(email, body);
        Assert.DoesNotContain("Ada Lovelace", body);
    }

    [Fact]
    public async Task Login_CountsOnlySucceededLogins_AndIgnoresFailuresAndRefreshes()
    {
        var email = NewEmail();
        var password = NewPassword();
        var wrongPassword = NewPassword();
        Assert.Equal(HttpStatusCode.Created, (await RegisterAsync(email, password, displayName: "Grace")).StatusCode);

        // Unknown email and wrong password never count.
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(NewEmail(), password)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, wrongPassword)).StatusCode);

        // One successful login counts once; refreshing its token does not count as a login.
        var loginResponse = await LoginAsync(email, password);
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var login = (await loginResponse.Content.ReadFromJsonAsync<AuthController.LoginResponse>())!;
        Assert.Equal(HttpStatusCode.OK,
            (await _client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = login.RefreshToken })).StatusCode);

        // Five wrong passwords lock the account; even the right password while locked does not count.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, wrongPassword)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, password)).StatusCode);

        var body = await ScrapeMetricsAsync();

        Assert.Contains("cronotune_logins_total 1\n", body);
        Assert.DoesNotContain("cronotune_logins_total{", body);
        Assert.DoesNotContain(email, body);
        Assert.DoesNotContain("Grace", body);
        Assert.DoesNotContain(login.User.Id.ToString(), body);
    }

    [Fact]
    public async Task RoomCreation_CountsOnlyCreatedRooms_WithNoRoomValues()
    {
        var deck = new Deck
        {
            Name = "Visitor metrics deck",
            Region = Region.EN,
            SourcePlaylistId = Guid.NewGuid().ToString("N"),
            IsActive = true,
        };
        await using (var context = _database.CreateDbContext())
        {
            context.Decks.Add(deck);
            await context.SaveChangesAsync();
        }

        // Unauthenticated attempt does not count.
        Assert.Equal(HttpStatusCode.Unauthorized, (await CreateRoomAsync(deck.Id)).StatusCode);

        var guest = (await (await _client.PostAsync("/api/auth/guest", content: null))
            .Content.ReadFromJsonAsync<AuthController.GuestResponse>())!;
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", guest.Token);

        // Validation and missing-deck failures do not count.
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateRoomAsync(deck.Id, targetCards: 1)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CreateRoomAsync(Guid.NewGuid())).StatusCode);

        // Both standard and Solo room creation count once each.
        var standardResponse = await CreateRoomAsync(deck.Id);
        Assert.Equal(HttpStatusCode.Created, standardResponse.StatusCode);
        var standardRoom = (await standardResponse.Content.ReadFromJsonAsync<RoomsController.CreateRoomResponse>())!;

        var soloResponse = await CreateRoomAsync(deck.Id, solo: true);
        Assert.Equal(HttpStatusCode.Created, soloResponse.StatusCode);
        var soloRoom = (await soloResponse.Content.ReadFromJsonAsync<RoomsController.CreateRoomResponse>())!;

        var body = await ScrapeMetricsAsync();

        Assert.Contains("cronotune_rooms_created_total 2\n", body);
        Assert.DoesNotContain("cronotune_rooms_created_total{", body);
        Assert.DoesNotContain(standardRoom.RoomCode, body);
        Assert.DoesNotContain(standardRoom.SessionId.ToString(), body);
        Assert.DoesNotContain(soloRoom.RoomCode, body);
        Assert.DoesNotContain(soloRoom.SessionId.ToString(), body);
    }
}
