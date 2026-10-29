using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Cronotune.Api.Tests.Auth;

// POST /api/auth/refresh and /logout (spec.md §3.2: 7-day refresh token, rotated on use, stored hashed).
public sealed class RefreshTokenTests : IClassFixture<TestDatabase>, IDisposable
{
    private const string Password = "Passw0rd-ok";

    private record TokenPair(string AccessToken, string RefreshToken);

    private readonly TestDatabase _database;
    private readonly AuthApiFactory _factory;
    private readonly HttpClient _client;

    public RefreshTokenTests(TestDatabase database)
    {
        _database = database;
        _factory = new AuthApiFactory { ConnectionString = database.ConnectionString };
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private async Task<(string RefreshToken, Guid UserId)> RegisterAndLoginAsync()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        await _client.PostAsJsonAsync("/api/auth/register", new { email, password = Password, displayName = "Ada" });
        var response = await _client.PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("refreshToken").GetString()!, body.GetProperty("user").GetProperty("id").GetGuid());
    }

    private Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
        _client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });

    [Fact]
    public async Task Refresh_ReturnsANewPairAndRejectsTheOldTokenOnReuse()
    {
        var (original, userId) = await RegisterAndLoginAsync();

        var first = await RefreshAsync(original);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var pair = (await first.Content.ReadFromJsonAsync<TokenPair>(Web))!;
        Assert.NotEqual(original, pair.RefreshToken);
        var jwt = new JsonWebToken(pair.AccessToken);
        Assert.Equal(userId.ToString(), jwt.Subject);
        Assert.Equal(TimeSpan.FromMinutes(15), jwt.ValidTo - jwt.ValidFrom);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(original)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(pair.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_WithAnUnknownTokenOrAnExpiredOne_ReturnsUnauthorized()
    {
        var (_, userId) = await RegisterAndLoginAsync();
        const string expiredRaw = "expired-token-value";
        var expiredId = Guid.NewGuid();
        await using (var context = _database.CreateDbContext())
        {
            context.RefreshTokens.Add(new RefreshToken
            {
                Id = expiredId,
                FamilyId = expiredId,
                SessionStartedAt = DateTime.UtcNow.AddDays(-7),
                UserId = userId,
                TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(expiredRaw))),
                ExpiresAt = DateTime.UtcNow.AddMinutes(-1),
            });
            await context.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync("never-issued")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(expiredRaw)).StatusCode);
    }

    [Fact]
    public async Task Logout_RevokesTheToken()
    {
        var (token, userId) = await RegisterAndLoginAsync();

        var logout = await _client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = token });

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(token)).StatusCode);
        await using var context = _database.CreateDbContext();
        Assert.NotNull((await context.RefreshTokens.SingleAsync(t => t.UserId == userId)).RevokedAt);
    }

    [Fact]
    public async Task Logout_WithAnUnknownToken_StillReturnsNoContent()
    {
        var logout = await _client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = "never-issued" });

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
    }

    [Fact]
    public async Task Refresh_WhenTheSameTokenIsUsedConcurrently_SucceedsOnlyOnce()
    {
        var (token, _) = await RegisterAndLoginAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => RefreshAsync(token)));

        var success = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Equal(4, responses.Count(response => response.StatusCode == HttpStatusCode.Unauthorized));
        var pair = (await success.Content.ReadFromJsonAsync<TokenPair>(Web))!;
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(pair.RefreshToken)).StatusCode);
    }
}
