# Release years are decided by a vote of four sources

Supersedes docs/adr/0006.

ADR-0006 took MusicBrainz's year and verified it only when Spotify or Deezer agreed. That flagged 274 of the
three decks' tracks, and reviewing them by hand took minutes per track. The first 24 reviews (2026-10) showed
why so many were flagged, and that MusicBrainz was wrong on 6 of the 19 it had dated:

- It took the earliest first-release-date among up to 100 matching recordings, so one bad entry decided the
  year: a "Never Ever" promo dated 1994, a "Left Outside Alone" single entered as 2001-01-01, a "Lonely" album
  dated 2003.
- When it holds only a compilation ("¡Chas! Y aparezco a tu lado", 2017), nothing could correct it.
- For songs only reissues date (I'm Not In Love, The Shoop Shoop Song), no source had the year at all.

So the seeder now asks two sources that know originals, and lets four sources vote:

- **MusicBrainz**, stricter: only recordings whose length is within 10 s of the Spotify track (no demos, live
  takes or extended mixes), and the earliest date among their non-bootleg releases.
- **Wikidata** (new): the publication date of the entry with the same title whose *first* performer is the
  track's artist. A song's entry lists everyone who recorded it, original first, but its date is the
  original's: Whitney Houston is third on Dolly Parton's 1974 "I Will Always Love You".
- **Spotify** and **Deezer**, as before.

The rule (`YearCorrectionPolicy`):

- A Manual year wins over everything.
- Verified: the earliest year two sources agree on within a year, as long as one of them is MusicBrainz or
  Wikidata (Spotify and Deezer agreeing alone may be one compilation), and no source dates the track more than
  a year earlier still. Such an earlier year is either the real original (MusicBrainz and Spotify carrying the
  same 1990s compilation of the 1956 "Soy minero", which Wikidata knows) or another song's (the original of a
  cover). The year comes from the most trusted source in the agreement: MusicBrainz, Wikidata, Spotify, Deezer.
- Otherwise flagged. The guess is the agreed year if there was one, else Wikidata's, else the earliest.

## Measurements (2026-10)

- Lookups: MusicBrainz dated 1,001 of the 1,116 deck rows and Wikidata 993.
- Against the 24 reviewed years, the vote verifies 16, all exact, and flags 8 with 5 guesses exact. The rule
  was designed on these 24, so this is no unbiased estimate.
- Two random samples of verified tracks (45, then 40) were checked against well-known release years. None was
  more than a year off. Before the earlier-source check, 4 of 419 verified tracks were wrong by decades, all
  old Spanish songs on compilations (Soy minero, El Reloj, A tu vera, Volando Voy). The check flags them,
  along with 10 others whose agreed year was right.
- Tracks left to review: 274 under ADR-0006, 93 now. Year-verified playable tracks, counting the 24
  corrections: Español 238/276, US 247/264, Platinum 405/449 (197, 197 and 293 under ADR-0006).

## Consequences

- `years` asks both sources at once and keeps both dates in matched.csv (`wikidata_release_date` is new).
  `--refresh` looks every row up again. A full run takes about 35 minutes, set by MusicBrainz's one request a
  second.
- `evaluate` recomputes the vote from the files without a database. It scores the vote against
  year-corrections.csv and writes `year-review.csv`, so the rule can change without another lookup.
- The 1-year tolerance can still store a year one off (Stand By Me as 1962, the year after its single).
- `YearSource.Wikidata` is a new member; the column is text, so no migration.
- Wikidata is edited by anyone. Its errors seen so far are covers and standards, and the earlier-source
  check routes those to a human.
