# Only verified years are played, and a Mix pools each region's editions

Three decks of 250–400 playable tracks repeat within a few evenings, and growing the catalogue was blocked on
reviewing flagged years by hand (93 left after ADR-0008, minutes each). So the catalogue grows by importing more
official Hitster editions with no review step, and a Track whose year the vote (ADR-0008) only guesses is never
drawn. It stays in the catalogue, and a Manual year or a later vote can still make it playable, so review becomes
a way to win tracks back rather than a gate on importing.

Each region (Spanish, English) also gets a **Mix**: every Playable track of every Edition deck in that region, each
once, rebuilt on every `seed`. The English Mix is the default deck, since it is the biggest pool and repetition is
the problem being solved.

## Considered Options

- **Keep the 95% activation threshold and review flagged years.** Rejected: review is what doesn't scale, and the
  threshold still let up to 5% of a deck be drawn on a guessed year.
- **Drop flagged rows at import.** Rejected: it throws away tracks a later correction or rule change could verify,
  and leaves the existing decks on a different rule from new ones.
- **A stricter vote for bulk imports** (exact agreement, or three sources). Rejected: spot checks found none of 85
  verified tracks more than a year off (ADR-0008), and a stricter rule would discard many good tracks.

## Consequences

- Playable now means a Deezer preview *and* a verified year, for the three existing decks too. They lose their
  remaining guessed-year tracks.
- The 95% activation threshold is retired. A deck is offered once it holds at least **200** Playable tracks; a
  room too big for its deck is still refused at start (`DeckTooSmall`). An Edition deck under 200 isn't offered
  alone but still feeds its region's Mix.
- With no human in the loop, `seed` reports per Edition deck its verified share (warning below 70%, a sign the
  source is full of covers or compilations) and 10 random newly verified tracks to check by eye. The report never
  blocks the seed; both numbers are expected to be tuned after the first editions.
- `evaluate` still writes `year-review.csv`, now as optional work: the flagged tracks a Manual year would recover.
- Regions stay Spanish and English. Another region would be one more set of `seed` lines and its own Mix.
