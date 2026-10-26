using System.Net;
using System.Net.Http.Headers;
using Cronotune.Api.Tests.Auth;
using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Infrastructure.ExternalServices;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Api.Tests.Audio;

public sealed class AudioApiTests
{
    private readonly PreviewHttpHandler _deezer = new();

    [Fact]
    public async Task ValidToken_ServesAudioWithoutAuthorizationOrRedirecting()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var token = await IssueTokenAsync(factory);

        using var response = await client.GetAsync($"/api/audio/{token}");

        Assert.Null(client.DefaultRequestHeaders.Authorization);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal("audio/mpeg", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(["bytes"], response.Headers.AcceptRanges);
        Assert.Equal(6, response.Content.Headers.ContentLength);
        Assert.Equal(new byte[] { 0x49, 0x44, 0x33, 1, 2, 3 }, await response.Content.ReadAsByteArrayAsync());
        Assert.DoesNotContain("dzcdn.net", response.ToString());
    }

    [Fact]
    public async Task TwoPlayersAndAReplay_FetchThePreviewFromDeezerOnce()
    {
        using var factory = CreateFactory();
        using var first = factory.CreateClient();
        using var second = factory.CreateClient();
        var token = await IssueTokenAsync(factory);

        foreach (var client in new[] { first, second, first })
        {
            using var response = await client.GetAsync($"/api/audio/{token}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal(1, _deezer.AudioRequests);
    }

    [Fact]
    public async Task RangeRequest_ReturnsThatSliceAsPartialContent()
    {
        _deezer.Audio = Enumerable.Range(0, 1000).Select(index => (byte)index).ToArray();
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var token = await IssueTokenAsync(factory);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/audio/{token}");
        request.Headers.Range = new RangeHeaderValue(0, 99);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal("bytes 0-99/1000", response.Content.Headers.ContentRange?.ToString());
        Assert.Equal(_deezer.Audio[..100], await response.Content.ReadAsByteArrayAsync());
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedDownload_IssuesNoToken(bool connectionFailure)
    {
        if (connectionFailure)
        {
            _deezer.BeforeResponse = (request, _) => request.RequestUri!.AbsoluteUri == PreviewHttpHandler.PreviewUrl
                ? throw new HttpRequestException($"Could not fetch {PreviewHttpHandler.PreviewUrl}")
                : Task.CompletedTask;
        }
        else
        {
            _deezer.AudioStatus = HttpStatusCode.Forbidden;
        }
        using var factory = CreateFactory();

        Assert.Null(await IssueAsync(factory));
    }

    [Fact]
    public async Task PrefetchedTrack_IssuesWithoutCallingDeezer()
    {
        using var factory = CreateFactory();
        await factory.Services.GetRequiredService<PreviewAudioCache>().PrefetchAsync(123);
        var requests = _deezer.Requests.Count;

        Assert.NotNull(await IssueAsync(factory));
        Assert.Equal(requests, _deezer.Requests.Count);
        Assert.Equal(1, _deezer.AudioRequests);
    }

    [Fact]
    public async Task FailedPrefetch_DoesNotThrow()
    {
        _deezer.AudioStatus = HttpStatusCode.InternalServerError;
        using var factory = CreateFactory();

        await factory.Services.GetRequiredService<PreviewAudioCache>().PrefetchAsync(123);

        Assert.Equal(1, _deezer.AudioRequests);
    }

    [Fact]
    public async Task IssuanceDuringAPrefetch_SharesItsDownload()
    {
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _deezer.BeforeResponse = async (request, cancellationToken) =>
        {
            if (request.RequestUri!.AbsoluteUri == PreviewHttpHandler.PreviewUrl)
            {
                requested.TrySetResult();
                await release.Task.WaitAsync(cancellationToken);
            }
        };
        using var factory = CreateFactory();
        var prefetch = factory.Services.GetRequiredService<PreviewAudioCache>().PrefetchAsync(123);
        await requested.Task.WaitAsync(TimeSpan.FromSeconds(2));

        var issue = IssueAsync(factory);
        release.SetResult();

        Assert.NotNull(await issue);
        await prefetch;
        Assert.Equal(1, _deezer.AudioRequests);
    }

    // 0 stands for a request that timed out.
    [Theory]
    [InlineData(403)]
    [InlineData(429)]
    [InlineData(503)]
    [InlineData(0)]
    public async Task OpenCircuit_IssuesNoTokenWithoutCallingDeezer(int failure)
    {
        if (failure == 0)
            _deezer.BeforeResponse = (_, _) => throw new TaskCanceledException("The request timed out.");
        else
            _deezer.Status = (HttpStatusCode)failure;
        using var factory = CreateFactory();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            Assert.Null(await IssueAsync(factory, deezerId: attempt));
        }
        _deezer.Status = HttpStatusCode.OK;
        _deezer.BeforeResponse = null;
        var requests = _deezer.Requests.Count;

        Assert.Null(await IssueAsync(factory));
        Assert.Equal(requests, _deezer.Requests.Count);
    }

    private WebApplicationFactory<Program> CreateFactory(TimeProvider? time = null) =>
        new AuthApiFactory
        {
            DisableBackgroundServices = true,
            PreviewHandler = () => _deezer,
            Time = time,
        };

    private static async Task<Guid?> IssueAsync(WebApplicationFactory<Program> factory, long deezerId = 123)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AudioTokenService>()
            .IssueAsync(deezerId, Guid.NewGuid(), Guid.NewGuid());
    }

    private static async Task<Guid> IssueTokenAsync(WebApplicationFactory<Program> factory) =>
        (await IssueAsync(factory))!.Value;
}
