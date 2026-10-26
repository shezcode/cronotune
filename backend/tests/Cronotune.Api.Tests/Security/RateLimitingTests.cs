using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Cronotune.Api.Tests.Auth;
using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Domain.Entities;
using Cronotune.Domain.ValueObjects;

namespace Cronotune.Api.Tests.Security;

// Per-client-IP request limits on the anonymous and room endpoints (issue #56).
public sealed class RateLimitingTests : IClassFixture<TestDatabase>, IDisposable
{
    // The client container's nginx, on the Docker network, is the API's only direct peer in production.
    private const string ClientNginx = "172.18.0.5";

    private static readonly object WrongLogin = new { email = "nobody@example.com", password = "Wrong-passw0rd" };

    private readonly TestDatabase _database;
    private readonly AuthApiFactory _factory;
    private readonly HttpClient _client;

    public RateLimitingTests(TestDatabase database)
    {
        _database = database;
        _factory = new AuthApiFactory { ConnectionString = database.ConnectionString, EnforceRateLimits = true };
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task AuthorizeAsGuestAsync()
    {
        var guest = await (await _client.PostAsync("/api/auth/guest", content: null)).Content.ReadFromJsonAsync<JsonElement>();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", guest.GetProperty("token").GetString());
    }

    private Task<HttpResponseMessage> LoginAsync() => _client.PostAsJsonAsync("/api/auth/login", WrongLogin);

    private Task<HttpResponseMessage> LoginAsync(string remoteIp, string forwardedFor)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(WrongLogin),
        };
        request.Headers.Add(AuthApiFactory.RemoteIpHeader, remoteIp);
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return _client.SendAsync(request);
    }

    private async Task ExhaustLoginsAsync(string remoteIp, string forwardedFor)
    {
        for (var attempt = 1; attempt <= 10; attempt++)
        {
            await LoginAsync(remoteIp, forwardedFor);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(remoteIp, forwardedFor)).StatusCode);
    }

    [Fact]
    public async Task TheEleventhLoginAttemptInAMinute_IsTooManyRequests()
    {
        for (var attempt = 1; attempt <= 10; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync()).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync()).StatusCode);
    }

    [Fact]
    public async Task TheEleventhRoomCreatedInAMinute_IsTooManyRequests()
    {
        await AuthorizeAsGuestAsync();
        var deck = new Deck { Name = "Deck", Region = Region.ES, SourcePlaylistId = Guid.NewGuid().ToString("N"), IsActive = true };
        await using (var context = _database.CreateDbContext())
        {
            context.Decks.Add(deck);
            await context.SaveChangesAsync();
        }

        Task<HttpResponseMessage> CreateRoomAsync() => _client.PostAsJsonAsync("/api/rooms", new { deckId = deck.Id });

        for (var room = 1; room <= 10; room++)
        {
            Assert.Equal(HttpStatusCode.Created, (await CreateRoomAsync()).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await CreateRoomAsync()).StatusCode);
    }

    [Fact]
    public async Task BehindTheProxies_EachForwardedClientIpHasItsOwnLimit()
    {
        // NPM appends the browser's address, then the client nginx appends NPM's.
        await ExhaustLoginsAsync(ClientNginx, "203.0.113.1, 172.19.0.2");

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(ClientNginx, "203.0.113.2, 172.19.0.2")).StatusCode);
    }

    [Fact]
    public async Task AForwardedForHeaderFromOutsideTheDockerNetwork_IsIgnored()
    {
        await ExhaustLoginsAsync("198.51.100.7", "203.0.113.1");

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync("198.51.100.7", "203.0.113.2")).StatusCode);
    }

    [Fact]
    public async Task AnAddressTheBrowserPutInForwardedFor_DoesNotEscapeTheLimit()
    {
        await ExhaustLoginsAsync(ClientNginx, "10.9.9.1, 203.0.113.1, 172.19.0.2");

        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await LoginAsync(ClientNginx, "10.9.9.2, 203.0.113.1, 172.19.0.2")).StatusCode);
    }

    [Fact]
    public async Task TheSixtyFirstRoomLookupInAMinute_IsTooManyRequests()
    {
        await AuthorizeAsGuestAsync();

        for (var lookup = 1; lookup <= 60; lookup++)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/rooms/ZZZZZZ")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await _client.GetAsync("/api/rooms/ZZZZZZ")).StatusCode);
    }
}
