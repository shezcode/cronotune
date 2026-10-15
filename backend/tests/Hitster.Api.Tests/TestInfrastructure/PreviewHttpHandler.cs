using System.Net;
using System.Net.Http.Json;

namespace Hitster.Api.Tests.TestInfrastructure;

public sealed class PreviewHttpHandler : HttpMessageHandler
{
    public const string PreviewUrl = "https://cdns-preview-a.dzcdn.net/stream/preview.mp3";
    public List<Uri> Requests { get; } = [];
    public string? Preview { get; set; } = PreviewUrl;
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        return Task.FromResult(new HttpResponseMessage(Status) { Content = JsonContent.Create(new { preview = Preview }) });
    }
}
