using Cronotune.Application.Abstractions;
using Cronotune.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace Cronotune.Api.Controllers;

// Never exposes a deck's tracks: they are the answer key (spec.md §6 Decks).
[ApiController]
[Route("api/decks")]
public sealed class DecksController(IDeckRepository decks) : ControllerBase
{
    public sealed record DeckResponse(Guid Id, string Name, string Region, int TrackCount)
    {
        public static DeckResponse From(Deck deck, int trackCount) => new(deck.Id, deck.Name, deck.Region.ToString(), trackCount);
    }

    [HttpGet]
    public async Task<IReadOnlyList<DeckResponse>> List(CancellationToken cancellationToken)
    {
        var active = await decks.GetActiveDecksAsync(cancellationToken);
        var counts = await decks.CountPlayableTracksAsync(active.Select(deck => deck.Id).ToList(), cancellationToken);
        return active.Select(deck => DeckResponse.From(deck, counts[deck.Id])).ToList();
    }

    // An inactive deck is "not found" here: it isn't offered, so a client can't start a game with it.
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<DeckResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var deck = await decks.GetByIdAsync(id, cancellationToken);
        if (deck is not { IsActive: true })
        {
            return NotFound();
        }

        var counts = await decks.CountPlayableTracksAsync([id], cancellationToken);
        return DeckResponse.From(deck, counts[id]);
    }
}
