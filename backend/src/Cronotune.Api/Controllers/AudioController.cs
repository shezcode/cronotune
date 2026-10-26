using Cronotune.Infrastructure.ExternalServices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Cronotune.Api.Controllers;

// The short-lived audio token is the credential: <audio src> cannot send an Authorization header.
[AllowAnonymous]
[ApiController]
[Route("api/audio")]
public sealed class AudioController(AudioTokenService tokens) : ControllerBase
{
    // Served from memory, never from Deezer: issuance already fetched the bytes, so no CDN URL, redirect or upstream
    // header can reach the client. Range support lets iOS play the preview and the player seek.
    [HttpGet("{token:guid}")]
    public IActionResult Get(Guid token)
    {
        var entry = tokens.Find(token);
        return entry is null ? NotFound() : File(entry.Audio, "audio/mpeg", enableRangeProcessing: true);
    }
}
