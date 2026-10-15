using System.Net;
using Hitster.Api.Tests.Auth;
using Hitster.Api.Tests.TestInfrastructure;
using Hitster.Infrastructure.ExternalServices;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Hitster.Api.Tests.Audio;

public sealed class AudioApiTests
{
    [Fact]
    public async Task ValidToken_StreamsAudioWithoutAuthorizationOrRedirecting()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var token = await IssueTokenAsync(factory);

        using var response = await client.GetAsync($"/api/audio/{token}");

        Assert.Null(client.DefaultRequestHeaders.Authorization);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal("audio/mpeg", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(new byte[] { 0x49, 0x44, 0x33, 1, 2, 3 }, await response.Content.ReadAsByteArrayAsync());
        Assert.DoesNotContain("dzcdn.net", response.ToString());
    }

    [Fact]
    public async Task UnknownToken_ReturnsNotFound()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"/api/audio/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ExpiredToken_ReturnsNotFoundEvenAfterRepeatedPlayback()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        using var factory = CreateFactory(time);
        using var client = factory.CreateClient();
        var token = await IssueTokenAsync(factory);

        using var first = await client.GetAsync($"/api/audio/{token}");
        time.Advance(TimeSpan.FromSeconds(89));
        using var second = await client.GetAsync($"/api/audio/{token}");
        time.Advance(TimeSpan.FromSeconds(1));
        using var expired = await client.GetAsync($"/api/audio/{token}");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, expired.StatusCode);
    }

    [Fact]
    public async Task AudioArrivesBeforeUpstreamCompletes()
    {
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var factory = CreateFactory(content: () => new GatedAudioContent(finish.Task));
        using var client = factory.CreateClient();
        var token = await IssueTokenAsync(factory);

        try
        {
            using var response = await client.GetAsync($"/api/audio/{token}", HttpCompletionOption.ResponseHeadersRead)
                .WaitAsync(TimeSpan.FromSeconds(5));
            using var stream = await response.Content.ReadAsStreamAsync();
            var prefix = new byte[3];
            await stream.ReadExactlyAsync(prefix).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(new byte[] { 0x49, 0x44, 0x33 }, prefix);

            finish.SetResult();
            using var remainder = new MemoryStream();
            await stream.CopyToAsync(remainder).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(new byte[] { 1, 2, 3 }, remainder.ToArray());
        }
        finally
        {
            finish.TrySetResult();
        }
    }

    [Fact]
    public async Task UpstreamConnectionFailure_DoesNotExposeThePreviewUrl()
    {
        using var factory = CreateFactory(content: () => throw new HttpRequestException(
            $"Could not fetch {PreviewHttpHandler.PreviewUrl}"));
        using var client = factory.CreateClient();
        var token = await IssueTokenAsync(factory);

        using var response = await client.GetAsync($"/api/audio/{token}");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.DoesNotContain("dzcdn.net", await response.Content.ReadAsStringAsync());
    }

    private static WebApplicationFactory<Program> CreateFactory(
        TimeProvider? time = null, Func<HttpContent>? content = null) =>
        new AuthApiFactory
        {
            DisableBackgroundServices = true,
            PreviewHandler = () => new PreviewHttpHandler(),
            Time = time,
        }.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services
            .AddHttpClient("AudioProxy")
            .ConfigurePrimaryHttpMessageHandler(() => new AudioHttpHandler(content))));

    private static async Task<Guid> IssueTokenAsync(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<AudioTokenService>()
            .IssueAsync(123, Guid.NewGuid(), Guid.NewGuid()))!.Value;
    }

    private sealed class GatedAudioContent(Task finish) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync(new byte[] { 0x49, 0x44, 0x33 });
            await stream.FlushAsync();
            await finish;
            await stream.WriteAsync(new byte[] { 1, 2, 3 });
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class AudioHttpHandler(Func<HttpContent>? content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(PreviewHttpHandler.PreviewUrl, request.RequestUri?.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = content?.Invoke() ?? new ByteArrayContent([0x49, 0x44, 0x33, 1, 2, 3]),
            });
        }
    }
}
