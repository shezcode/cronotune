using System.Net;
using System.Net.Http.Json;

namespace Cronotune.Api.Tests.TestInfrastructure;

// Fakes both Deezer hosts: the track API answers with PreviewUrl, and PreviewUrl answers with Audio. Prefetches run
// in the background, so requests are recorded under a lock.
public sealed class PreviewHttpHandler : HttpMessageHandler
{
    public const string PreviewUrl = "https://cdns-preview-a.dzcdn.net/stream/preview.mp3";
    private readonly List<Uri> _requests = [];

    public IReadOnlyList<Uri> Requests
    {
        get
        {
            lock (_requests)
                return [.. _requests];
        }
    }

    public int AudioRequests => Requests.Count(uri => uri.AbsoluteUri == PreviewUrl);

    public string? Preview { get; set; } = PreviewUrl;
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public byte[] Audio { get; set; } = [0x49, 0x44, 0x33, 1, 2, 3];
    public HttpStatusCode AudioStatus { get; set; } = HttpStatusCode.OK;

    public Func<HttpRequestMessage, CancellationToken, Task>? BeforeResponse { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (_requests)
            _requests.Add(request.RequestUri!);
        if (BeforeResponse is not null)
            await BeforeResponse(request, cancellationToken);
        return request.RequestUri!.AbsoluteUri == PreviewUrl
            ? new HttpResponseMessage(AudioStatus) { Content = new ByteArrayContent(Audio) }
            : new HttpResponseMessage(Status) { Content = JsonContent.Create(new { preview = Preview }) };
    }
}
