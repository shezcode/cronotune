# FAQ page content spec

The `/faq` page gives concise, canonical answers to common questions:

- Guests can create and join rooms without an account; accounts are optional.
- The catalogue uses curated music metadata. Deezer provides 30-second previews streamed at play time; previews are not stored.
- Release years are verified using MusicBrainz, Wikidata, Spotify, and Deezer votes. Verification requires two sources within one year, including MusicBrainz or Wikidata, with no earlier reported year; a human correction overrides the votes.
- Rooms support 2–6 players. Players use browser devices, with audio configured for all devices or only the active player's device.
- A disconnected seat can be reclaimed for two minutes. After that it is removed; a server restart ends the live game state.

The page uses native `<details>` and `<summary>` controls, one page-level `<h1>`, and the shared site header, footer, and Panel primitive.
