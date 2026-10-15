using System.Net;
using System.Net.Http.Json;

namespace Hitster.Api.Tests.TestInfrastructure;

public sealed class PreviewHttpHandler : HttpMessageHandler
{
    public const string PreviewUrl = "https://cdns-preview-a.dzcdn.net/stream/preview.mp3";
    public List<Uri> Requests { get; } = [];
    public string? Preview { get; set; } = PreviewUrl;
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    public Func<HttpRequestMessage, CancellationToken, Task>? BeforeResponse { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        if (BeforeResponse is not null)
            await BeforeResponse(request, cancellationToken);
        return new HttpResponseMessage(Status) { Content = JsonContent.Create(new { preview = Preview }) };
    }
}
