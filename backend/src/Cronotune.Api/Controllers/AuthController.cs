using System.ComponentModel.DataAnnotations;
using Cronotune.Application.Abstractions;
using Cronotune.Application.Auth;
using Cronotune.Domain.Rules;
using Cronotune.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Cronotune.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/auth")]
public sealed class AuthController(
    IJwtTokenService tokens,
    IRefreshTokenStore refreshTokens,
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    VisitorMetrics metrics) : ControllerBase
{
    // Checking a password against this costs what checking a real account's does (the hash records its own cost).
    private static readonly ApplicationUser UnknownUser = new() { DisplayName = string.Empty };
    private static readonly string UnknownUserHash =
        new PasswordHasher<ApplicationUser>().HashPassword(UnknownUser, Guid.NewGuid().ToString());

    public sealed record GuestResponse(string Token, Guid PlayerId, string DisplayName);

    public sealed record RegisterRequest(
        [Required, EmailAddress, StringLength(256)] string Email,
        [Required, StringLength(128)] string Password,
        [Required, StringLength(32, MinimumLength = 2)] string DisplayName);

    public sealed record LoginRequest([Required] string Email, [Required] string Password);

    public sealed record UserResponse(Guid Id, string Email, string DisplayName);

    public sealed record LoginResponse(string AccessToken, string RefreshToken, UserResponse User);

    public sealed record RefreshRequest([Required] string RefreshToken);

    public sealed record TokenPairResponse(string AccessToken, string RefreshToken);

    [HttpPost("guest")]
    [EnableRateLimiting(RateLimitPolicies.Guest)]
    public GuestResponse Guest()
    {
        var playerId = Guid.NewGuid();
        var displayName = GuestNames.Generate();
        var token = tokens.IssueGuestToken(playerId, displayName);
        metrics.RecordGuestCreated();
        return new GuestResponse(token, playerId, displayName);
    }

    [HttpPost("register")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<IActionResult> Register(RegisterRequest request)
    {
        if (PlayerDisplayName.Normalize(request.DisplayName) is not { } displayName)
        {
            ModelState.AddModelError(nameof(request.DisplayName), PlayerDisplayName.Requirement);
            return ValidationProblem(ModelState);
        }

        var user = new ApplicationUser { UserName = request.Email, Email = request.Email, DisplayName = displayName };
        var result = await users.CreateAsync(user, request.Password);
        if (result.Succeeded)
        {
            metrics.RecordRegistration();
            return StatusCode(StatusCodes.Status201Created);
        }

        // RequireUniqueEmail makes Identity reject a taken email (and, since it is also the user name, a taken
        // user name) with these codes.
        if (result.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName)))
        {
            return Conflict(new ProblemDetails { Title = "That email is already registered." });
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(error.Code, error.Description);
        }

        return ValidationProblem(ModelState);
    }

    [HttpPost("login")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        // An unknown email and a locked-out account hash anyway, and all three answer 401: neither the status nor the
        // time taken tells them apart from a wrong password, so neither confirms that the email is registered.
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null || await users.IsLockedOutAsync(user))
        {
            users.PasswordHasher.VerifyHashedPassword(UnknownUser, UnknownUserHash, request.Password);
            return Unauthorized();
        }

        if (!(await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true)).Succeeded)
        {
            return Unauthorized();
        }

        var accessToken = tokens.IssueUserToken(user.Id, user.DisplayName);
        var refreshToken = await refreshTokens.IssueAsync(user.Id, cancellationToken);
        metrics.RecordLogin();
        return Ok(new LoginResponse(
            accessToken,
            refreshToken,
            new UserResponse(user.Id, user.Email!, user.DisplayName)));
    }

    // Rotation and reuse detection are atomic within the login family.
    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh(RefreshRequest request, CancellationToken cancellationToken)
    {
        var rotation = await refreshTokens.RotateAsync(request.RefreshToken, cancellationToken);
        var user = rotation is null ? null : await users.FindByIdAsync(rotation.UserId.ToString());
        if (user is null)
        {
            return Unauthorized();
        }

        return Ok(new TokenPairResponse(
            tokens.IssueUserToken(user.Id, user.DisplayName),
            rotation!.RefreshToken));
    }

    // Idempotent: an unknown or already revoked token is not an error.
    [HttpPost("logout")]
    public async Task<NoContentResult> Logout(RefreshRequest request, CancellationToken cancellationToken)
    {
        await refreshTokens.RevokeAsync(request.RefreshToken, cancellationToken);
        return NoContent();
    }
}
