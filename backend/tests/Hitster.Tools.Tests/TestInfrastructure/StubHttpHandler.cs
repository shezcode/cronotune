using System.Net;
using System.Text;

namespace Hitster.Tools.Tests.TestInfrastructure;

// Answers each request from a table keyed by method and absolute URI, and records what was sent. An unknown request
// fails the test with its URI, which is clearer than the 404 a lenient fake would hand the code under test.
public sealed class StubHttpHandler : HttpMessageHandler
{
    private readonly Dictionary<(HttpMethod, string), HttpResponseMessage> _responses = [];

    public List<RecordedRequest> Requests { get; } = [];

    public StubHttpHandler Respond(HttpMethod method, string uri, string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        _responses[(method, uri)] = new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new RecordedRequest(request.Method, request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString(), body));

        return _responses.TryGetValue((request.Method, request.RequestUri.AbsoluteUri), out var response)
            ? response
            : throw new InvalidOperationException($"No stubbed response for {request.Method} {request.RequestUri}");
    }
}

public sealed record RecordedRequest(HttpMethod Method, string Uri, string? Authorization, string? Body);
