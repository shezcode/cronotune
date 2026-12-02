using Cronotune.Api.Tests.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace Cronotune.Api.Tests.Deployment;

// Loki reads the API's container output (monitoring/alloy/config.alloy), so outside Development every log line must be
// one JSON object. What reaches it must not carry tokens: the SignalR handshake puts the access token in the query
// string, which ASP.NET Core's request logging writes at Information. Nor Track identity before the Round resolves:
// HttpClient's request lines carry the Deezer URL.
public sealed class LoggingTests
{
    private static WebApplicationFactory<Program> StartApi(string environment)
    {
        var factory = new AuthApiFactory { DisableBackgroundServices = true }
            .WithWebHostBuilder(builder => builder.UseEnvironment(environment));
        factory.CreateClient();
        return factory;
    }

    [Theory]
    [InlineData("Production", ConsoleFormatterNames.Json)]
    [InlineData("Development", ConsoleFormatterNames.Simple)]
    public void ConsoleFormatter_IsJsonOnlyOutsideDevelopment(string environment, string formatter)
    {
        using var api = StartApi(environment);
        var options = api.Services.GetRequiredService<IOptions<ConsoleLoggerOptions>>().Value;

        Assert.Equal(formatter, options.FormatterName);
    }

    [Theory]
    [InlineData("Microsoft.AspNetCore.Hosting.Diagnostics")] // request lines, with the query string
    [InlineData("Microsoft.EntityFrameworkCore.Database.Command")] // every SQL command the deadline scanner runs
    [InlineData("System.Net.Http.HttpClient.DeezerPreviewResolver.LogicalHandler")] // the Deezer id: a hidden Track
    public void Production_DoesNotLogAtInformation(string category)
    {
        using var api = StartApi("Production");
        var logger = api.Services.GetRequiredService<ILoggerFactory>().CreateLogger(category);

        Assert.False(logger.IsEnabled(LogLevel.Information));
        Assert.True(logger.IsEnabled(LogLevel.Warning));
    }
}
