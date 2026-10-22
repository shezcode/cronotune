# Spotify for offline metadata, Deezer for proxied audio

The catalogue is built offline by scraping Spotify playlists for track metadata, then matching each track
to a Deezer id. At play time the server never calls Spotify; it resolves a 30-second Deezer preview URL
and streams the bytes through a short-lived proxy so no client ever receives the audio CDN URL, title,
artist, or year before the round resolves.

We split the two providers deliberately: the system must not store or redistribute audio (a copyright
constraint), and Spotify's own preview URLs are unavailable under client-credentials since its Nov 2024
API deprecations — so Deezer's auth-free public preview is the only viable runtime audio source, while
Spotify remains useful purely as an offline, single-user curation source.

## Consequences

- Spotify is a build-time-only dependency (offline seeder, developer's own credentials). Its extended-
  access lockdown does not affect the running app, and it can be dropped later without touching runtime.
- Deezer is a hard runtime dependency for audio. Preview URLs rotate, so only the stable `deezer_id` is
  stored and the URL is resolved per round.
- Every request reaches Deezer from the server's IP, so its rate limits apply to all rooms together. The
  server downloads each round's preview once and serves every player, replay and range request from
  memory (spec.md §9.3), so Deezer traffic grows with rounds, not players × plays. A circuit breaker
  stops asking for a while after repeated refusals. The buffer lives in process memory for minutes and
  never on disk, which keeps the "no audio stored" constraint.
- The anti-cheat design defends against network inspection, not audio recognition (a player could Shazam
  the preview) — an inherent, acknowledged limitation.
