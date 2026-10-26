using System.Net;
using Cronotune.Api.Tests.TestInfrastructure;
using Cronotune.Infrastructure.ExternalServices;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;

namespace Cronotune.Api.Tests.ExternalServices;

public sealed class DeezerPreviewResolverTests
{
    private const string PreviewUrl = "https://cdns-preview-a.dzcdn.net/stream/preview.mp3";

    [Fact]
    public async Task Resolves_preview_from_the_Deezer_track_endpoint()
    {
        using var handler = new TrackHandler();
        using var http = new HttpClient(handler);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var resolver = new DeezerPreviewResolver(http, cache);

        var preview = await resolver.ResolveAsync(3135556, CancellationToken.None);

        Assert.Equal(PreviewUrl, preview);
        Assert.Equal("https://api.deezer.com/track/3135556", Assert.Single(handler.Requests).AbsoluteUri);
    }

    [Fact]
    public async Task Reuses_the_preview_within_ten_minutes()
    {
        var time = new ManualTimeProvider(DateTimeOffset.Parse("2026-10-15T12:00:00Z"));
        using var handler = new TrackHandler();
        using var http = new HttpClient(handler);
        using var cache = new MemoryCache(new MemoryCacheOptions { Clock = new CacheClock(time) });
        var resolver = new DeezerPreviewResolver(http, cache);

        Assert.Equal(PreviewUrl, await resolver.ResolveAsync(3135556));
        time.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(PreviewUrl, await resolver.ResolveAsync(3135556));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Refetches_at_ten_minutes_even_after_a_recent_cache_hit()
    {
        var time = new ManualTimeProvider(DateTimeOffset.Parse("2026-10-15T12:00:00Z"));
        using var handler = new TrackHandler();
        using var http = new HttpClient(handler);
        using var cache = new MemoryCache(new MemoryCacheOptions { Clock = new CacheClock(time) });
        var resolver = new DeezerPreviewResolver(http, cache);

        await resolver.ResolveAsync(3135556);
        time.Advance(TimeSpan.FromMinutes(9));
        await resolver.ResolveAsync(3135556);
        Assert.Single(handler.Requests);
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(PreviewUrl, await resolver.ResolveAsync(3135556));
        Assert.Equal(2, handler.Requests.Count);
    }

    private sealed class CacheClock(TimeProvider time) : ISystemClock
    {
        public DateTimeOffset UtcNow => time.GetUtcNow();
    }

    private sealed class TrackHandler : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"id":3135556,"preview":"{{PreviewUrl}}"}"""),
            });
        }
    }
}
