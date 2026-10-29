using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cronotune.Api.Tests.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Cronotune.Api.Tests.Auth;

// POST /api/auth/register and /login (spec.md §3.2, §6).
public sealed class RegistrationAndLoginTests : IClassFixture<TestDatabase>, IDisposable
{
    private const string Password = "Passw0rd-ok";

    private record LoginResponse(string AccessToken, string RefreshToken, UserDto User);

    private record UserDto(Guid Id, string Email, string DisplayName);

    private readonly TestDatabase _database;
    private readonly AuthApiFactory _factory;
    private readonly HttpClient _client;

    public RegistrationAndLoginTests(TestDatabase database)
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

    private static string NewEmail() => $"{Guid.NewGuid():N}@example.com";

    private Task<HttpResponseMessage> RegisterAsync(string email, string password = Password, string displayName = "Ada") =>
        _client.PostAsJsonAsync("/api/auth/register", new { email, password, displayName });

    private Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        _client.PostAsJsonAsync("/api/auth/login", new { email, password });

    private static async Task<LoginResponse> ReadLoginAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<LoginResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
    }

    [Fact]
    public async Task Register_CreatesTheAccount()
    {
        var email = NewEmail();

        var response = await RegisterAsync(email, displayName: "Ada Lovelace");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await using var context = _database.CreateDbContext();
        var user = await context.Users.SingleAsync(u => u.Email == email);
        Assert.Equal("Ada Lovelace", user.DisplayName);
        Assert.NotEqual(Password, user.PasswordHash);
    }

    [Fact]
    public async Task Register_TrimsTheDisplayName()
    {
        var email = NewEmail();

        var response = await RegisterAsync(email, displayName: " Ana ");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await using var context = _database.CreateDbContext();
        Assert.Equal("Ana", (await context.Users.SingleAsync(u => u.Email == email)).DisplayName);
    }

    [Theory]
    [InlineData("a\0b")]
    [InlineData("\u200B\u200B")] // zero-width spaces render blank
    [InlineData("Ana\u202Eabc")] // right-to-left override can impersonate another player
    public async Task Register_WithAnUnusableDisplayName_ReturnsBadRequest(string displayName)
    {
        var response = await RegisterAsync(NewEmail(), displayName: displayName);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Register_WithAnEmailAlreadyInUse_ReturnsConflict()
    {
        var email = NewEmail();
        await RegisterAsync(email);

        var response = await RegisterAsync(email.ToUpperInvariant());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData("not-an-email", Password, "Ada")]
    [InlineData("ok@example.com", "short", "Ada")]
    [InlineData("ok@example.com", Password, "")]
    public async Task Register_WithInvalidInput_ReturnsBadRequest(string email, string password, string displayName)
    {
        var response = await RegisterAsync(email, password, displayName);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_ReturnsAFifteenMinuteUserTokenARefreshTokenAndTheUser()
    {
        var email = NewEmail();
        await RegisterAsync(email, displayName: "Grace");

        var login = await ReadLoginAsync(await LoginAsync(email, Password));

        Assert.Equal(email, login.User.Email);
        Assert.Equal("Grace", login.User.DisplayName);
        var jwt = new JsonWebToken(login.AccessToken);
        Assert.Equal(login.User.Id.ToString(), jwt.Subject);
        Assert.Equal("user", jwt.GetClaim("typ").Value);
        Assert.Equal(TimeSpan.FromMinutes(15), jwt.ValidTo - jwt.ValidFrom);
        Assert.InRange(jwt.ValidTo, DateTime.UtcNow.AddMinutes(14), DateTime.UtcNow.AddMinutes(16));
    }

    [Fact]
    public async Task Login_StoresOnlyTheHashOfASevenDayRefreshToken()
    {
        var email = NewEmail();
        await RegisterAsync(email);

        var login = await ReadLoginAsync(await LoginAsync(email, Password));

        await using var context = _database.CreateDbContext();
        var stored = await context.RefreshTokens.SingleAsync(t => t.UserId == login.User.Id);
        Assert.NotEqual(login.RefreshToken, stored.TokenHash);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(login.RefreshToken))), stored.TokenHash);
        Assert.InRange(stored.ExpiresAt, DateTime.UtcNow.AddDays(7).AddMinutes(-1), DateTime.UtcNow.AddDays(7).AddMinutes(1));
        Assert.Null(stored.RevokedAt);
    }

    [Fact]
    public async Task Login_WithAWrongPasswordOrUnknownEmail_ReturnsUnauthorized()
    {
        var email = NewEmail();
        await RegisterAsync(email);

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, "Wrong-passw0rd")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(NewEmail(), Password)).StatusCode);
    }

    [Fact]
    public async Task AfterFiveWrongPasswords_TheAccountIsLockedAndTheRightPasswordIsRefusedToo()
    {
        var email = NewEmail();
        await RegisterAsync(email);

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, "Wrong-passw0rd")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, Password)).StatusCode);
    }

    [Fact]
    public async Task ASuccessfulLogin_ResetsTheFailureCount()
    {
        var email = NewEmail();
        await RegisterAsync(email);
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            await LoginAsync(email, "Wrong-passw0rd");
        }

        await ReadLoginAsync(await LoginAsync(email, Password));
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            await LoginAsync(email, "Wrong-passw0rd");
        }

        await ReadLoginAsync(await LoginAsync(email, Password));
    }
}
