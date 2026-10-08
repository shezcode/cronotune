# The seeder reads Spotify playlists as the signed-in developer

Spotify's February 2026 Web API changes for Development Mode apps (in force for all apps since 9 Mar 2026)
broke the client-credentials `scrape` that spec.md §8.1 first described. Playlist contents now come from
`GET /playlists/{id}/items` (at most 50 per page, each entry under `item` rather than `track`), and are
returned only for playlists the signed-in user owns or collaborates on. A client-credentials token has no
user, so it can no longer read any playlist's tracks.

So `scrape` signs in as the developer with the Authorization Code flow with PKCE: it prints Spotify's
authorize URL, receives the code on a loopback redirect (`http://127.0.0.1:8888/callback`, registered in the
Spotify dashboard), and exchanges it for a short-lived access token. Each official Hitster playlist is first
copied into the developer's own Spotify account. `scrape` takes a text file of those copies' links, signs in
once per run, and writes one `<playlist-id>.csv` per playlist next to the file.

We kept Spotify (instead of building decks from Deezer playlists) because ADR-0002's split still holds:
Spotify's playlists mirror the physical Hitster editions, and its release year is the cross-check vote in
the year-correction policy (spec.md §8.3).

## Consequences

- The seeder needs only `Spotify:ClientId`. PKCE has no client secret, so none is stored.
- No refresh token is stored either: `scrape` asks for a browser sign-in on every run. It runs a handful
  of times per deck, so a stored long-lived credential would buy nothing.
- Spotify requires the app owner to hold Premium while the app is in Development Mode.
- A playlist the developer doesn't own or collaborate on fails with 403. The seeder reports that, rather
  than writing an empty `tracks.csv`.
- The running app is unaffected: Spotify stays a build-time-only dependency (ADR-0002).
