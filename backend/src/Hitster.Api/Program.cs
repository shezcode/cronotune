using System.Text;
using Hitster.Api.Hubs;
using Hitster.Api.BackgroundServices;
using Hitster.Application.Auth;
using Hitster.Application.Game;
using Hitster.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddHitsterInfrastructure(builder.Configuration);
builder.Services.AddControllers();
builder.Services.AddHttpClient("AudioProxy");
builder.Services.AddSingleton<GameSessionRegistry>();
builder.Services.AddScoped<GameCoordinator>();
builder.Services.AddSingleton<DeadlineScannerService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DeadlineScannerService>());
builder.Services.AddSingleton<IGameEventPublisher, GameEventBroadcaster>();
// Two 200-character fields fit even when every character is JSON-escaped (6 bytes each).
// Reject oversized messages at the transport before deserialising a guess DTO.
builder.Services.AddSignalR().AddHubOptions<GameHub>(options => options.MaximumReceiveMessageSize = 4096);

// Read eagerly, like the connection string: a missing or short key stops the host at startup.
var jwtOptions = builder.Configuration.GetSection("Jwt").Get<JwtOptions>()
    ?? throw new InvalidOperationException("The Jwt section is not configured.");
builder.Services.Configure<IdentityOptions>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireNonAlphanumeric = false;
});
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

// Every endpoint needs a token unless it opts out with [AllowAnonymous] (spec.md §6). This covers the hub too.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<GameHub>(GameHub.Path);

app.Run();

// Lets WebApplicationFactory<Program> in the tests see the entry point.
public partial class Program;
