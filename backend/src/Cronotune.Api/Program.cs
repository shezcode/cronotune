using System.Text;
using Cronotune.Api;
using Cronotune.Api.Hubs;
using Cronotune.Api.BackgroundServices;
using Cronotune.Application.Auth;
using Cronotune.Application.Game;
using Cronotune.Infrastructure;
using Cronotune.Infrastructure.Identity;
using Cronotune.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddCronotuneInfrastructure(builder.Configuration);
builder.Services.AddControllers();
builder.Services.AddSingleton<GameSessionRegistry>();
builder.Services.AddScoped<GameCoordinator>();
// Dev mode's inspector reveals every room's mystery track. Configuration can come from anywhere (an environment
// variable in a compose file), so the flag alone is not trusted: outside Development it stops the host instead.
var devMode = builder.Configuration.GetSection("DevMode").Get<DevModeSettings>() ?? new DevModeSettings();
if (devMode.Enabled && !builder.Environment.IsDevelopment())
    throw new InvalidOperationException(
        $"DevMode is enabled in the {builder.Environment.EnvironmentName} environment; it is allowed only in Development.");
builder.Services.AddSingleton(devMode);
builder.Services.AddSingleton<DeadlineScannerService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DeadlineScannerService>());
builder.Services.AddHostedService<RefreshTokenCleanupService>();
builder.Services.AddSingleton(_ => Prometheus.Metrics.NewCustomRegistry()); // per host, so test hosts don't share metrics
builder.Services.AddSingleton<VisitorMetrics>();
builder.Services.AddSingleton<GameEventBroadcaster>();
builder.Services.AddSingleton<IGameEventPublisher>(sp => new GameEventMetrics(
    sp.GetRequiredService<GameEventBroadcaster>(), sp.GetRequiredService<Prometheus.CollectorRegistry>()));
// Two 200-character fields fit even when every character is JSON-escaped (6 bytes each).
// Reject oversized messages at the transport before deserialising a guess DTO.
builder.Services.AddSignalR().AddHubOptions<GameHub>(options => options.MaximumReceiveMessageSize = 4096);

// Read eagerly, like the connection string: a missing or short key stops the host at startup.
var jwtOptions = builder.Configuration.GetSection("Jwt").Get<JwtOptions>()
    ?? throw new InvalidOperationException("The Jwt section is not configured.");
jwtOptions.Validate();
builder.Services.Configure<IdentityOptions>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireNonAlphanumeric = false;
    // Password guessing: after five wrong passwords in a row the account refuses logins for 15 minutes. The rate
    // limit bounds guesses per client address; this bounds them per account, whatever the addresses.
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
});
// Only for its password check with lockout; tokens, not its cookies, carry the sign-in.
new IdentityBuilder(typeof(ApplicationUser), typeof(IdentityRole<Guid>), builder.Services).AddSignInManager();
builder.Services.AddSingleton<IJwtTokenService>(sp => new JwtTokenService(jwtOptions, sp.GetRequiredService<TimeProvider>()));

// One scheme validates guest and user tokens: they differ only in claims (spec.md §3).
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.MapInboundClaims = false; // keep "sub" and "typ" as issued instead of renaming them to long URI types
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwtOptions.Issuer,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key)),
        ValidateAudience = false,
        ClockSkew = TimeSpan.Zero, // one server issues and checks the tokens; the default 5 minutes would outlast a user token's 15
        NameClaimType = "name",
    };

    // The SignalR WebSocket transport can't set headers, so the hub receives the token as ?access_token= (spec.md §7).
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            if (context.Request.Path.StartsWithSegments("/hubs")
                && context.Request.Query["access_token"] is { Count: > 0 } token)
            {
                context.Token = token;
            }

            return Task.CompletedTask;
        },
    };
});

// The production client proxies /api and /hubs on its own origin (frontend/client/nginx.conf), so this only matters
// when a browser reaches the API from another origin. Credentials are allowed for SignalR's negotiate request.
var corsOrigins = CorsOrigins.Read(builder.Configuration);
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(corsOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

// Per-client-IP rate limits (RateLimitPolicies), with the client IP read through the proxies (ProxyNetworks).
var proxyNetworks = ProxyNetworks.Read(builder.Configuration);
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
    options.ForwardLimit = null; // two proxies (NPM, then the client's nginx); trust ends at the first unknown address
    foreach (var network in proxyNetworks)
    {
        options.KnownIPNetworks.Add(network);
    }
});
builder.Services.AddCronotuneRateLimits(builder.Configuration);

// Every endpoint needs a token unless it opts out with [AllowAnonymous] (spec.md §6). This covers the hub too.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

var app = builder.Build();

// Configure the HTTP request pipeline. Forwarded headers come first, so everything after sees the client's address.
app.UseForwardedHeaders();
app.UseLiveActivityMetrics();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

// Nothing else migrates the production database (docker-compose.prod.yml sets this); dev and tests migrate their own.
// EF Core takes a database lock while migrating, so two starting instances can't apply the same migration twice.
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<CronotuneDbContext>().Database.MigrateAsync();
}

app.UseHttpsRedirection();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllers();
app.MapHub<GameHub>(GameHub.Path);

app.Run();

// Lets WebApplicationFactory<Program> in the tests see the entry point.
public partial class Program;
