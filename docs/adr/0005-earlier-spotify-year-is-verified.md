# An earlier Spotify year is trusted without review

Superseded by docs/adr/0006.

spec.md §8.3 made Deezer's release year primary and Spotify's a cross-check vote: on a disagreement of more
than a year, take the earlier year and mark the track unverified for the admin queue. A live sample of 7
well-known tracks (step 3.2, 2026-10-07) found Deezer reporting a reissue year for 4 of them (Smells Like
Teen Spirit 2011, Billie Jean 2009, Despacito 2019, Mr. Brightside 2007) and Spotify right for all 7.
Deezer's catalogue often holds only the remaster, so choosing a different Deezer candidate doesn't help.

Under the original rule those tracks got the right year but all went to the review queue. That could be half
a deck, and a deck isn't playable until 95% of it is verified.

So when Spotify's year is more than a year earlier than Deezer's, the track takes Spotify's year
(`year_source = Spotify`) and is verified. §8.3's own reasoning covers it: reissues only ever report a later
year. A track is flagged only when Deezer's year is the earlier one, because no reissue explains that, or
when only one source has a year. Agreement within a year still uses Deezer's, and a Manual year still wins.

## Consequences

- The review queue shrinks to the cases that need a human. The real manual-correction rate (spec.md §14)
  is measured under this rule.
- A compilation where both sources report the same wrong year still passes as verified. That was already
  true under the original rule; the admin queue and Manual overrides remain the fix.
- `YearSource.Spotify` now owns years in the catalogue, but only through this rule, never by default.
