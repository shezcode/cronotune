# MusicBrainz's first-release year is primary, confirmed by a streaming source

Supersedes docs/adr/0005. Superseded by docs/adr/0008.

ADR-0005 trusted Spotify's year whenever it was the earlier of Spotify's and Deezer's. Play-testing the first
real decks (2026-10) showed that both services date the *release* they carry, and for older songs that is
usually a remaster or a compilation: Enrico Caruso's "La donna è mobile" (1909) came through as a verified
2011, Dean Martin's "That's Amore" (1953) as 2009. Two later years, or two agreeing ones, say nothing about
the original. A game about placing songs in time can't date a 1960s song by its 2011 remaster.

MusicBrainz models this directly: remasters and compilations are releases of the same *recording*, and a
recording's `first-release-date` is when it first came out. The `years` seeder command searches it by artist
and title and keeps the earliest first-release-date among recordings with the same title credited to the same
artist. A sample of 40 deck tracks found a date for all 40 and fixed 9 that both streaming services had wrong.
It is not infallible: it also returned 1993 for Bon Jovi's "It's My Life" (2000) and 2010 for "Bésame Mucho".

So the rule is (strict, chosen by the project owner):

- A Manual year wins over everything.
- With a MusicBrainz year, the track takes it (`year_source = MusicBrainz`). It is verified only if Spotify or
  Deezer agrees within a year; otherwise it is flagged, still carrying MusicBrainz's year as the best guess.
- Without one, the track takes the earlier streaming year and is always flagged: even two agreeing streaming
  years may be a compilation's.

## Consequences

- Many more tracks are flagged on the first run, and a deck stays inactive (below the 95% threshold) until
  they are reviewed into `catalogue/year-corrections.csv`. Every year in a game is then either confirmed by two
  sources or checked by a person.
- `match` is unchanged; `years` runs after it and adds `musicbrainz_release_date` to matched.csv. MusicBrainz
  allows one request a second and refuses about a third of requests when busy, so a full catalogue takes
  roughly half an hour; refused tracks are left blank and retried by running `years` again.
- The 1-year tolerance can still store a year one off (a single released the year after its album).
- `YearSource.MusicBrainz` is a new member; the column is text, so no migration.
