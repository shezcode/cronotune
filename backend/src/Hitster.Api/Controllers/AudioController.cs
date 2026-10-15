using Hitster.Infrastructure.ExternalServices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Hitster.Api.Controllers;

// The short-lived audio token is the credential: <audio src> cannot send an Authorization header.
[AllowAnonymous]
[ApiController]
[Route("api/audio")]
public sealed class AudioController(AudioTokenService tokens, IHttpClientFactory clients) : ControllerBase
{
    [HttpGet("{token:guid}")]
    public async Task<IActionResult> Get(Guid token, CancellationToken cancellationToken)
    {
        var entry = tokens.Find(token);
        if (entry is null)
            return NotFound();

        using var client = clients.CreateClient("AudioProxy");
        HttpResponseMessage upstream;
        try
        {
            upstream = await client.GetAsync(
                entry.PreviewUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException
            || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // Provider errors can contain the preview URL. Keep it out of error responses too.
            return StatusCode(StatusCodes.Status502BadGateway);
        }

        using (upstream)
        {
            if (!upstream.IsSuccessStatusCode)
                return StatusCode(StatusCodes.Status502BadGateway);

            // Never forward upstream headers or redirect: either would expose the answer's CDN URL.
            Response.ContentType = "audio/mpeg";
            await upstream.Content.CopyToAsync(Response.Body, cancellationToken);
            return new EmptyResult();
        }
    }
}
