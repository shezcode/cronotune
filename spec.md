# Cronotune — Developer Specification

**Project type:** TFG, CFGS Desarrollo de Aplicaciones Web (DAW)
**Status:** Pre-implementation. This document is the build guide.
**Stack:** Angular (frontend) · ASP.NET Core + SignalR (backend) · PostgreSQL · .NET console seeder · Docker on VPS

---

## 0. How to use this document

Sections 1–4 are frozen decisions. Change them only deliberately, and update this file when you do.
Sections 5–10 are contracts — build against them, don't improvise.
Section 11 is the schedule. Section 12 is what to cut when you fall behind.

Anything marked **[VERIFY]** is something I'm not certain about and you need to confirm before relying on it.
Anything marked **[VERIFIED <date>]** was a `[VERIFY]` item that has since been confirmed against sources.
Anything marked **[DECIDED]** is a choice made to remove ambiguity, not because it's the only valid option.
Anything marked **[DEFERRED]** is out of MVP scope by decision, tracked as future work in §13.

Domain vocabulary is fixed in `CONTEXT.md` at the repo root; architectural decisions are recorded in
`docs/adr/`. This spec should agree with both.

---

## 1. Scope

### In scope

- Real-time online multiplayer via room codes, 2–6 players per room
- The music-timeline ruleset (see §2), server-authoritative
- Hybrid identity: fully anonymous guest lobbies, plus optional registered accounts with persisted stats
- Audio playback of 30-second previews, proxied through the backend so the client never learns the answer early
- A pre-seeded track catalogue built offline from Spotify metadata matched to Deezer track IDs
- Deployment to your own VPS behind Docker + Nginx Proxy Manager

### Out of scope (state this explicitly in the memoria as "future work")

- Custom user-created decks
- Spotify/Deezer OAuth on behalf of the player
- Mobile native apps
- Spectator mode
- The **challenge** mechanic — deferred to future work; the core loop stands alone (see §2.3, §13)
- Reconnection *after* the grace window expires, or across a server restart (same-seat reconnect *within*
  the grace window is in scope — see §7.6)
- Any UI internationalisation — the UI and code are **English-only**; only the memoria is in Spanish

### Non-goals worth naming in the defense

The system deliberately **does not** host, cache to disk, or redistribute audio files. It plays a
third-party preview through a short-lived proxy. The server holds a round's preview bytes in memory
for a few minutes so it fetches them from Deezer once, not once per player. That buffering lasts about
as long as the round's token and never touches disk, so it isn't storing audio (§9.3). This is a design
constraint driven by copyright, and it's one of the more defensible decisions in the project. Section 9
covers it.

---

## 2. Ruleset (frozen)

**[VERIFY]** I have reconstructed these from memory of the music-timeline party-game genre and have not checked
them against a printed rulebook. Before you build the rules engine, check them once and
correct this section. The schema depends on it.

### 2.1 Core loop

1. Each player starts with **one** random card already placed on their personal timeline, face up, year visible.
2. On a player's turn, a random unplayed track from the deck begins playing (30s preview).
3. The active player places the track on **their own** timeline: before the earliest card, between two
   adjacent cards, or after the latest card.
4. The placement is locked. (A challenge window would open here once the deferred challenge feature is
   added — §2.3.)
5. The track's real year is revealed to everyone.
6. If the placement was correct, the active player keeps the card — it stays on their timeline. If wrong,
   the card is discarded and their timeline is unchanged.
7. Turn passes clockwise. First player to reach **10 cards** on their timeline wins.

### 2.2 Correctness

A placement is correct if the track's release year falls within the interval the player chose, inclusive
of ties.

**[DECIDED] Tie handling:** if the new track's year equals the year of an adjacent card, placing it on
either side of that card counts as correct. This avoids unwinnable coin-flips and is trivial to state in
the rules engine as `lowerBound <= year && year <= upperBound` with bounds taken from the neighbouring
cards' years.

### 2.3 Tokens

- A player earns **one token** by correctly naming the title *and* artist of the playing track on their own turn. **[DECIDED]** This is entered as free text before placement is submitted, and matched with normalisation (case, accents, punctuation, "feat." segments stripped). A near-match within an edit-distance threshold counts. **[DECIDED]** The token is awarded on a correct name **regardless of whether the placement turns out right** — it rewards music knowledge, which is the game's soul.
- Tokens may be spent to **Skip** the current track (1 token): the skipped track returns to the **bottom of the deck** (not discarded — this protects a small deck from depletion) and a fresh track is drawn. **[DECIDED]** At most **one skip per turn**, even if the player holds more tokens.
- Maximum tokens held: **[DECIDED]** 3.

**[DEFERRED] Challenges.** Spending a token to challenge another player's placement is deferred to future
work (§13). The core loop stands alone without it, and the blind, 8-second, cross-timeline placement it
requires is a UX and state-machine cost not worth taking before the MVP is solid. When re-added: the
challenger submits year bounds against **their own** timeline, one challenge per round, first submission
wins.

### 2.4 Timing

**[DECIDED]** These are server-enforced, with the deadline broadcast as an absolute UTC timestamp so
clients render their own countdown without needing clock sync beyond a few hundred ms.

| Phase | Limit | On expiry |
|---|---|---|
| Title/artist guess + placement | Turn duration: 30, 45 (default), 60 or 90 s, set by the host in the lobby | Placement auto-submitted where the active player last picked without confirming (`SelectPlacement`), or "after latest card" if they picked nothing; counts as a normal attempt |
| Between rounds | 5 s | Next turn starts |

(The challenge window is deferred with the challenge feature — §2.3.)

---

## 3. Identity model

Three actor types. This is the hybrid you asked for.

| Actor | Token | Persisted? | Can do |
|---|---|---|---|
| Anonymous guest | Guest JWT, 12h | No user row | Create or join rooms, play |
| Registered user | Access JWT 15min + refresh token | `users` row | Everything a guest can, plus persisted stats and match history |
| Admin | Registered user with `Admin` role | Yes | Track catalogue CRUD, year verification |

### 3.1 Guest flow

- `POST /api/auth/guest` issues a JWT with `sub = <generated GUID>`, `typ = "guest"`, and a
  server-generated display name.
- **[DECIDED]** Display names come from a curated **English** adjective+noun word list
  (`Shy Bassist`, `Wandering Drummer`). The UI is English-only and the app targets an international
  audience. Do not let guests type their own name — it's a moderation surface you don't want in a graded
  project, and generated names are a nicer party-game touch anyway.
- The guest GUID is stored in `game_players.guest_id`, never in `users`.
- **[DECIDED]** The client persists the guest JWT in `localStorage`, so a page refresh or screen-lock
  re-presents the same identity and reclaims the same seat (§7.6).
- A room can be entirely guests. There is no "host must be registered" requirement.

### 3.2 Registered flow

- ASP.NET Core Identity with EF Core, Npgsql provider.
- Access token 15 min, refresh token up to 7 days, rotated on use, stored hashed.
- Each login starts a refresh-token family with an absolute 30-day lifetime. Reusing a revoked token or
  logging out revokes that family, not the user's other logins. Rotation and family revocation are atomic.
- Expired refresh rows are pruned at startup and daily; revoked hashes are retained until the family's
  absolute expiry so cleanup cannot disable reuse detection.
- Registered players get rows in `user_stats` updated at game end.

### 3.3 Mixing

Guests and registered players sit in the same room with no functional difference during play. The only
divergence is at `GameEnded`: registered players' stats are written, guests' are discarded.

**[DECIDED] No guest→account claiming.** "Play as guest then sign up and keep your history" is a nice
feature and a genuine scope trap (identity merging, race conditions, abuse). Note it as future work.

---

## 4. Domain model

PostgreSQL, EF Core code-first with migrations. Snake_case naming via `UseSnakeCaseNamingConvention`.

### 4.1 Catalogue (written by the seeder, read by the game)

**`tracks`**

| Column | Type | Notes |
|---|---|---|
| `id` | uuid PK | |
| `spotify_id` | text, unique | source of truth for identity |
| `deezer_id` | bigint, nullable | null = unplayable, excluded from decks |
| `title` | text | |
| `artist` | text | primary artist only |
| `release_year` | int | **the game's core data** |
| `year_source` | enum | `Spotify`, `Deezer`, `Manual`, `MusicBrainz`, `Wikidata` |
| `year_verified` | bool | false until a human confirms |
| `duration_ms` | int | used by the matcher |
| `match_confidence` | real | 0–1, from the seeder's fuzzy match |
| `created_at` / `updated_at` | timestamptz | |

Index on `deezer_id`, partial index on `year_verified = false` for the admin queue.

**`decks`** — `id`, `name`, `region` (`EN`, `ES` — `US` unused for now), `source_playlist_id`,
`is_active`. **[DECIDED]** `is_active` is set true only when ≥95% of the deck's tracks are `year_verified`
(the deck activation threshold). **[DECIDED]** Three decks ship, one per source playlist: Cronotune Español (`ES`),
Cronotune US and Cronotune Platinum (both `EN`). A new room starts on the first active `EN` deck by name (the default deck); the host can change it in the lobby.
**`deck_tracks`** — `deck_id`, `track_id`, composite PK

### 4.2 Accounts

**`users`** — ASP.NET Identity schema, plus `display_name`
**`user_stats`** — `user_id` PK, `games_played`, `games_won`, `cards_placed`, `cards_correct`, `tokens_earned`
**`refresh_tokens`** — `id`, `user_id`, `family_id`, `session_started_at`, `token_hash`, `expires_at`, `revoked_at`

### 4.3 Game state

**`game_sessions`**

| Column | Type | Notes |
|---|---|---|
| `id` | uuid PK | |
| `room_code` | char(6), unique among `Lobby`/`InProgress` rows | uppercase alphanumeric, ambiguous chars excluded (no `O`/`0`/`I`/`1`). A room that returns to the lobby keeps its code, so its earlier games share it |
| `deck_id` | uuid FK | |
| `host_player_id` | uuid FK, nullable | |
| `status` | enum | `Lobby`, `InProgress`, `Finished`, `Abandoned` |
| `target_cards` | int, default 10 | |
| `created_at`, `started_at`, `finished_at` | timestamptz | |

**`game_players`** — `id`, `session_id`, `user_id` (nullable), `guest_id` (nullable), `display_name`,
`turn_order`, `tokens`, `is_connected`, `joined_at`.
Constraint: exactly one of `user_id` / `guest_id` is non-null.
**[DECIDED]** Lobby seats live in memory only. `StartGame` writes the `game_players` rows, sets
`host_player_id`, `status = InProgress` and `started_at` in one step, before any in-memory change, so a
failed write leaves the room in `Lobby`. A lobby that is removed or abandoned therefore leaves no seat rows.
**[DECIDED]** One row per game. `ReturnToLobby` writes the next game's `Lobby` row, under a new id and the same
room code, before the room changes in memory, and leaves the finished game's row as it was.

**`game_results`** — `id`, `session_id` FK, `player_id` FK, `final_rank` int, `cards_at_end` int,
`won` bool. Written once per player at `GameEnded`. This is the **only** persisted game-outcome record
(see §7.4 and ADR-0001 on audit-only persistence).

> **Rounds, placements, and timelines are in-memory only** — they exist as domain types in the live game
> state (`Cronotune.Domain`), never as tables. Per §7.4 the database is an audit trail, not a recovery
> store, so there is nothing to persist round-by-round. A player's timeline is the ordered set of cards
> they hold in memory (sorted by `tracks.release_year`); a placement is a year interval evaluated against
> it. Nothing about them is written until the game ends, and then only as aggregate `game_results`.

### 4.4 The one modelling decision that matters

Placements are **year intervals**, not positions. A player who places "between the 1985 card and the 1992
card" submits `{ lowerBound: 1985, upperBound: 1992 }`. Bounds make the correctness check a pure
comparison with no lookups, and they stay valid even though another player's timeline can change under
them — which keeps the door open for the deferred challenge feature (§2.3), where a challenger places
against a *different* timeline entirely.

`lowerBound = null` means "before everything", `upperBound = null` means "after everything".

This lives entirely in the in-memory domain model (§4.3); intervals are never persisted.

---

## 5. Solution structure

```
Cronotune.sln
├── src/
│   ├── Cronotune.Domain/          ← pure C#, no dependencies
│   │   ├── Entities/
│   │   ├── Rules/               ← PlacementValidator, TurnSequencer, WinCondition
│   │   └── ValueObjects/        ← RoomCode, YearInterval
│   ├── Cronotune.Application/     ← use cases, DTOs, interfaces
│   ├── Cronotune.Infrastructure/  ← EF Core, Npgsql, Deezer client, caching
│   ├── Cronotune.Api/             ← controllers, SignalR hub, DI, auth
│   └── Cronotune.Tools/           ← the seeder CLI (evolved CronotuneTools)
├── tests/
│   ├── Cronotune.Domain.Tests/    ← xUnit, the highest-value tests
│   └── Cronotune.Api.Tests/       ← integration, real Postgres via throwaway databases (ADR-0003)
└── client/                      ← Angular workspace
```

**`Cronotune.Domain` must not reference EF Core, ASP.NET, or anything else.** This is the single structural
decision that makes the rules testable, and it's the thing a tribunal can most easily be shown. Every
rule in §2 is a pure function here with a unit test.

---

## 6. REST API contract

Base path `/api`. JSON, camelCase. All non-auth endpoints require a bearer token (guest or user).

### Auth

```
POST   /api/auth/guest              → { token, playerId, displayName }
POST   /api/auth/register           { email, password, displayName } → 201
POST   /api/auth/login              { email, password } → { accessToken, refreshToken, user }
POST   /api/auth/refresh            { refreshToken } → { accessToken, refreshToken }
POST   /api/auth/logout             { refreshToken } → 204
```

Rate limits, per client IP and fixed one-minute windows, answer 429 past the limit: 10 for login and register
together, 20 guest tokens, 10 room creations, 60 room lookups and joins together. After five wrong passwords in a row
an account refuses logins for 15 minutes, with the same 401 as a wrong password.

### Decks

```
GET    /api/decks                   → [{ id, name, region, trackCount }]
GET    /api/decks/{id}              → { id, name, region, trackCount }
```

Never expose deck track listings to clients. That's the answer key.

### Rooms

```
POST   /api/rooms                   { deckId?, targetCards } → { roomCode, sessionId }
POST   /api/rooms/{code}/join       → { sessionId, playerId, hostPlayerId, players[], audioMode, deckId, turnDurationSeconds, targetCards }
GET    /api/rooms/{code}            → { roomCode, sessionId, status, deck, targetCards, audioMode, hostPlayerId, players[], turnDurationSeconds }
```

**[DECIDED]** Join rules:

- REST join is the only thing that creates a seat; the hub's `JoinRoom` attaches a connection to an existing
  seat (§7.1). Join is idempotent on the caller's identity and always returns 200 with the same `playerId`.
- A new identity gets **409** if the room is full (**8** players) or no longer in `Lobby`; an identity that
  already holds a seat can always re-join. An unknown or malformed room code is 404.
  The 409 has no body, so clients show one message for both causes ("This room is full or its game has
  already started").
- `playerId` here and in every hub payload is the **seat id**, not the auth `playerId` (the identity id).
- The host is the identity that created the room. `hostPlayerId` is the host's seat id, or null until they join.
  It moves when the host disconnects (§7.6), and the creator does not take it back.
- A seat created over REST is `isConnected = false` until its owner calls `JoinRoom`. Turn order is the join
  order. A player is `{ playerId, displayName, turnOrder, isConnected, isReady }`.
- A lobby is removed when its last seat leaves, and one with no activity for 30 minutes is removed too.
- `audioMode` is `AllDevices` (the default) or `ActivePlayerOnly`: which devices play a round's preview.
  The host sets it in the lobby with `SetAudioMode` (§7.1), and a return to the lobby keeps it.
- `turnDurationSeconds` is the Turn duration: 30, 45 (the default), 60 or 90. The host sets it in the lobby with
  `SetTurnDuration` (§7.1), and a return to the lobby keeps it. It is on `GET /api/rooms/{code}`, the join response
  and the `GameState` snapshot.
- `targetCards` is the number of cards in a Timeline that wins the game. `POST /api/rooms` without one uses 10
  and accepts 2–20. The host changes it in the lobby with `SetTargetCards` (§7.1), which offers 5, 10, 15 or 20,
  and a return to the lobby keeps it. A target larger than the deck can supply is allowed: the game then ends when
  the draw pile runs out. `game_sessions.target_cards` records the target the game started with.
- `deckId` is the deck the game will draw from. `POST /api/rooms` without one uses the default deck (§4.1); an
  unknown or inactive one is 404. The host changes it in the lobby with `SetDeck` (§7.1), and a return to the
  lobby keeps it. `GET /api/rooms/{code}`'s `deck` is the room's current one, and `game_sessions.deck_id` records
  the deck the game started with.

All in-game actions go over SignalR, not REST. These three endpoints exist only to get a player into the
hub with a valid session.

Players may supply an optional `{ displayName }` body when joining over REST. It uses the same
validation as `SetDisplayName` and names a new Seat; an existing Seat keeps its live name. Omitting
the body keeps the token's default name. The client remembers an explicitly saved name on the device
independently of the guest session, and supplies it when joining future rooms. A Lobby edit updates
Live truth and the room roster; it does not rename a registered account. Names are fixed once play starts.

### Audio

```
GET    /api/audio/{audioToken}      → audio/mpeg stream
```

See §9. No auth header required on this one — the token *is* the credential — because `<audio src>`
can't carry headers. **[DECIDED]** Accept that trade-off; the token is room-scoped (shared by every player
in the room for one round, not single-use) and expires in 90s.

### Me

```
GET    /api/me/stats                → stats (registered only; 403 for guests)
GET    /api/me/history?page=        → recent games (final standings only; see §4.3)
```

### Admin (role: Admin)

```
GET    /api/admin/tracks?unverified=true&page=
PUT    /api/admin/tracks/{id}       { releaseYear, yearVerified }
POST   /api/admin/decks/{id}/rebuild
```

---

## 7. SignalR contract

Hub at `/hubs/game`. Auth via `access_token` query parameter (SignalR's WebSocket transport can't set
headers — configure `JwtBearerEvents.OnMessageReceived` to read it).

### 7.1 Client → server

| Method | Payload | Notes |
|---|---|---|
| `JoinRoom` | `{ roomCode }` | Needs a seat from REST join (`GameError` otherwise); attaches the connection, adds to SignalR group, broadcasts `PlayerJoined`. One live connection per seat: a newer one replaces the old |
| `LeaveRoom` | — | In the lobby, and while paused (§7.6); otherwise once a game has started `GameAlreadyStarted`, and the client leaves by dropping its connection |
| `SetDisplayName` | `{ displayName }` | Lobby only, caller’s seat only. Trimmed to 2–32 characters, no control characters; invalid input returns `InvalidDisplayName` |
| `SetReady` | `{ ready }` | Lobby only. The host is ready from the moment of seating |
| `SetAudioMode` | `{ mode }` | Host only (`NotHost`), lobby only (`GameAlreadyStarted`). `mode` is `AllDevices` or `ActivePlayerOnly`; anything else is `InvalidAudioMode`. Broadcasts `AudioModeChanged` when it changes |
| `SetTurnDuration` | `{ seconds }` | Host only (`NotHost`), lobby only (`GameAlreadyStarted`). `seconds` must be 30, 45, 60 or 90; anything else is `InvalidTurnDuration`. Broadcasts `TurnDurationChanged` when it changes |
| `SetDeck` | `{ deckId }` | Host only (`NotHost`), lobby only (`GameAlreadyStarted`). `deckId` must be an active deck's; anything else is `InvalidDeck`. Broadcasts `DeckChanged` when it changes. Whether the deck is big enough is `StartGame`'s call (`DeckTooSmall`) |
| `SetTargetCards` | `{ targetCards }` | Host only (`NotHost`), lobby only (`GameAlreadyStarted`). `targetCards` is 5, 10, 15 or 20; anything else is `InvalidTargetCards`. Broadcasts `TargetCardsChanged` when it changes |
| `StartGame` | — | Host only, ≥2 seats, every seat connected and ready |
| `SubmitGuess` | `{ title, artist }` | Optional, active player only, before placement |
| `SubmitPlacement` | `{ lowerBoundYear, upperBoundYear }` | Active player only |
| `SelectPlacement` | `{ lowerBoundYear, upperBoundYear }` | Active player only, before placement and the deadline; the interval must be a gap of their timeline (`InvalidPlacement`). Records an unconfirmed pick, the latest one winning, for the deadline to place; publishes nothing. A skip keeps it; the next turn clears it |
| `UseSkipToken` | — | Active player, before placement and the deadline, once per turn, needs a token (`SkipNotAllowed` otherwise, no token spent). Restarts the turn's deadline (§7.3) |
| `PauseGame` | — | Host only (`NotHost`), in a turn or between turns (`PauseNotAllowed` otherwise), not already paused (`GamePaused`). Stops the turn clock or the gap; while paused every game action is `GamePaused` (§7.3) |
| `ResumeGame` | — | Host only (`NotHost`), while paused (`NotPaused` otherwise). Carries the game on (§7.3) |
| `ReturnToLobby` | — | Host only, once the game has ended or been abandoned (`GameNotOver` otherwise). The room becomes a fresh lobby: new seats, in the same turn order, for the players still connected, each waiting for its owner to attach again. A failed audit write returns `ReturnToLobbyFailed` and changes nothing |

### 7.2 Server → client

| Event | Payload | Sent to |
|---|---|---|
| `PlayerJoined` | `{ playerId, displayName, turnOrder }` | room |
| `PlayerLeft` | `{ playerId }` | room |
| `RoomClosed` | `{}` — an idle Lobby removed after 30 minutes; clients show a notice and return home | room |
| `PlayerConnectionChanged` | `{ playerId, isConnected }` | room |
| `PlayerNameChanged` | `{ playerId, displayName }` | room, including caller |
| `PlayerReadyChanged` | `{ playerId, ready }` | room |
| `HostChanged` | `{ playerId }` | room |
| `AudioModeChanged` | `{ mode }` | room, including caller |
| `DeckChanged` | `{ deckId }` | room, including caller |
| `TurnDurationChanged` | `{ seconds }` | room, including caller |
| `TargetCardsChanged` | `{ targetCards }` | room, including caller |
| `GameStarted` | `{ players[], turnOrder[], hostPlayerId, startingCards[] }` where a starting card is `{ playerId, card: { title, artist, releaseYear } }` | room |
| `TurnStarted` | `{ roundId, activePlayerId, roundNumber, deadlineUtc, serverNowUtc }` | room |
| `AudioReady` | `{ audioToken }` | room |
| `DeadlineChanged` | `{ deadlineUtc, serverNowUtc }` — the turn's new deadline after a skip (§7.3); same turn, so no new `roundId` | room |
| `GamePaused` | `{ pausedAtUtc, serverNowUtc }` — the Host paused the game (§7.3) | room |
| `GameResumed` | `{}` — mid-turn followed in the same batch by a fresh `AudioReady` and `DeadlineChanged` (§7.3) | room |
| `PlacementLocked` | `{ playerId, lowerBoundYear, upperBoundYear }` | room |
| `RoundResolved` | `{ roundId, track: { title, artist, releaseYear }, outcome, awardedToPlayerId, tokenAwarded }` — `tokenAwarded` is `true` exactly when the active player's correct guess on this track was granted a token now, at resolution (`false` at the cap of 3) | room |
| `TokensChanged` | `{ playerId, tokens }` — the absolute new count: after a skip (§7.3), and after `RoundResolved` in the same batch when it grants a token. Never sent for a guess | room |
| `TimelineChanged` | `{ playerId, cards[] }` | room |
| `GameEnded` | `{ winnerId, finalStandings[] }` — abandonment sends `winnerId: null`, empty standings, and records `Abandoned` without results or stats | room |
| `GameState` | `{ players[], turnOrder[], hostPlayerId, tokens, timelines[], currentRound: { activePlayerId, roundNumber, deadlineUtc }, audioToken?, audioMode, deckId, turnDurationSeconds, targetCards, pausedAtUtc?, serverNowUtc }` — in the lobby `timelines` and `currentRound` are empty; while paused `pausedAtUtc` is set, `deadlineUtc` and `audioToken` are null | reconnecting caller only |
| `ReturnedToLobby` | `{}` — every seat id is now stale: a client joins again over REST (idempotent on identity) for its new seat, then sends `JoinRoom` | room |
| `GameError` | `{ code, message }` | caller |

Every event that carries an absolute instant (`TurnStarted`, `DeadlineChanged`, `GamePaused`, `GameState`) also
carries `serverNowUtc`, the server's clock as the event is sent. A client counts down and times a pause against
the server's clock through it, so a device clock that is off still shows the right seconds; the server stays
authoritative about expiry.

`GameError.code` values: `NotHost`, `NotEnoughPlayers`, `PlayersNotReady`, `NoSuchSeat`, `RoomFull`,
`GameAlreadyStarted`, `SeatTakenOver`, `StartFailed`, `DeckTooSmall`, `GameNotOver`, `ReturnToLobbyFailed`,
`InvalidAudioMode`, `InvalidDeck`, `InvalidTurnDuration`, `InvalidTargetCards`, `GamePaused`, `NotPaused`,
`PauseNotAllowed`.
Chunks 7 and 9 add their own. A client
shows `message` and need not branch on a code, except that `SeatTakenOver` means "do not reconnect".

**`RoundResolved` is the first and only moment the year, title and artist reach the client.** Nothing
before it may carry identifying information about the track. This is the invariant the whole anti-cheat
design rests on — if you add a field to an earlier event, check it against this rule. The `GameState`
snapshot sent on reconnect is bound by the same rule: it may carry the in-flight `audioToken` but never
the current track's identity. Whether a guess was right counts as identifying information too, so
`SubmitGuess` publishes nothing and changes no visible state, right or wrong: its token is granted, and
`TokensChanged` sent, only when the round resolves, and a reconnect mid-turn sees the pre-guess count. A
token earned this way cannot fund a skip in the same turn.

### 7.3 Round state machine

```
Lobby
  └─ StartGame ──▶ TurnStarted
                      │
                      ▼
                  AwaitingPlacement ──(Turn duration timeout)──▶ auto-place
                      │  SubmitPlacement
                      ▼
                  Resolving
                      │
                      ▼
                  RoundResolved ──▶ win condition met? ─ yes ─▶ GameEnded
                      │                                 no
                      └───────────(5s)──────────────▶ TurnStarted

(The ChallengeWindow state is deferred with the challenge feature — §2.3.)
```

**[DECIDED]** The session stores four phases: `Lobby`, `BetweenTurns`, `AwaitingPlacement`, `Ended`. `TurnStarted`
and `RoundResolved` are events, and `Resolving` is not stored because resolution runs to completion under the
session lock. One `PhaseDeadline` drives the scanner (§7.5). `StartGame` enters `BetweenTurns` for the 5 s
that precede the first `TurnStarted`. A skip keeps the turn's `roundId`, `roundNumber`, active player and
pending `SelectPlacement` pick, sends a new `AudioReady`, and restarts the deadline at the full turn duration,
counted from when the new track's audio is issued (the same rule as a turn start). The room learns the new
deadline from `DeadlineChanged`, sent after `TokensChanged` and `AudioReady` in the same batch. One skip per turn
means a turn lasts at most twice the turn duration. A skip at or after the deadline is `SkipNotAllowed` and
spends no token; one racing the scanner is decided by the room lock, with no grace window.

**[DECIDED] Pause and Resume** (CONTEXT.md). The Host may pause at any moment of a turn or between turns, as often
as they like. While paused `PhaseDeadline` is null, so the scanner neither places nor starts a turn, and every game
action (`SubmitGuess`, `SelectPlacement`, `SubmitPlacement`, `UseSkipToken`) is `GamePaused`; players can still look
at the board and leave. If the Host role passes while paused, the new Host resumes. `ResumeGame` mid-turn gives the
turn back the time it had left, but never less than 10 s, issues a fresh `AudioReady` (the preview plays again from
the start) and sends the deadline in `DeadlineChanged`; a skip already used stays used and the unconfirmed pick is
kept. Between turns it restarts the full 5 s gap. A Pause holds every seat (§7.6); an active player who leaves
while paused gives up their turn's track, and the game stays paused between turns.

`StartGame` draws the starting cards and each turn's track from one shuffled draw
pile, built at start, so no track repeats, and a skipped track goes to the bottom. It fails with `DeckTooSmall`
if the deck has fewer playable tracks than players + 10.

### 7.4 Server authority

The server holds all game state in memory per room — this in-memory state is the **live truth**. The
database is an **audit trail, not a recovery store**: nothing is written round-by-round, and only final
standings (`game_results`) plus registered-user stats are persisted, at `GameEnded` (ADR-0001). A server
restart therefore ends any in-progress game — an accepted, documented limitation. The client holds a
*projection* and never computes correctness; if a client and the server disagree, the server wins and the
client re-syncs from a `TimelineChanged` (or a full `GameState` on reconnect).

**[DECIDED]** State lives in a singleton `GameSessionRegistry` (a `ConcurrentDictionary<string, GameSession>`),
with a per-session `SemaphoreSlim` so concurrent hub calls for one room serialise. This is single-instance-only
by design. Horizontal scaling would need a Redis backplane and distributed locks — mention this as a known
limitation in the memoria rather than building it.

### 7.5 Timers

Use a hosted background service scanning for expired deadlines every 500ms, not a `Timer` per round.
Per-round timers leak on disconnect and are a classic source of ghost rounds.

### 7.6 Disconnects and reconnection

- Disconnect during lobby: the seat is kept for the same **2-minute reconnect grace window** as in a game, shown
  to the room as disconnected (`PlayerConnectionChanged`), keeping its turn order and ready flag. If the window
  expires the player is removed (`PlayerLeft`). A deliberate `LeaveRoom` still removes the seat at once. When
  every seat is gone the lobby is abandoned. A disconnected seat blocks `StartGame` (`PlayersNotReady`).
- Disconnect during game: player marked `is_connected = false`, keeps their seat, timeline, tokens, and
  turn order. Their turns auto-skip after the placement timeout. **[DECIDED]** A **2-minute reconnect
  grace window** runs; if it expires the player is removed **and their timeline is dropped** (no card
  redistribution) and the game continues. If fewer than 2 connected players remain, the session is
  `Abandoned`.
- **[DECIDED] An Empty game stands still.** When the last connected player disconnects, the turn clock stops:
  no turn starts and none is placed for anyone. The first player back sets it going again with the time that
  was left, but a turn gets at least 10 seconds (the gap between turns gets back exactly what it had
  left); the in-flight round gets a fresh `audioToken`, since the old one may have expired. Grace windows keep
  running meanwhile (unless the game is paused, below); if one expires with nobody connected the session is
  `Abandoned` and the room removed at once, since nobody is there to see the result.
- **[DECIDED] A Pause lasts at most 30 minutes.** At 30 minutes the deadline scanner abandons the game: no
  winner or Final standings, the Audit trail records abandonment, and connected clients see the abandoned
  results. A room with nobody connected is removed immediately. Only the Host’s pause overlay shows:
  "The game ends if it stays paused for 30 minutes." Other players see no countdown.
- **[DECIDED] A Pause holds every Seat** (CONTEXT.md "Pause"). While paused no reconnect grace window runs: a
  seat that disconnects, or was already disconnected when the Host paused, is held however long the Pause lasts,
  and the game is not abandoned for too few connected players. A Pause overrides the Empty game: a paused game
  that everyone disconnects from stays paused until the 30-minute limit; someone returning
  does not set the clock going again, only `ResumeGame` does. A returning player takes up a host role left empty,
  so they can resume. On `ResumeGame` every seat still disconnected starts a fresh 2-minute grace window from that
  moment. Leaving on purpose still gives up the seat at once: `LeaveRoom` is accepted while paused, the client
  sends it before dropping its connection, and a held seat still counts towards the 2 players a game needs, so the
  game is `Abandoned` when fewer than 2 seats remain or the Pause reaches 30 minutes (and the room removed if nobody is connected).
- Leaving a room's pages in the client by any route (not only its Leave button) drops the hub connection, so
  the server sees the player as disconnected and the room's events stop reaching that tab.
- **[DECIDED] Same-seat reconnect (in scope).** Reconnection reuses `JoinRoom`, which is **idempotent on
  identity**: if the caller's `user_id`/`guest_id` already matches a `game_players` row in the session,
  the server re-attaches the connection to that existing seat, sets `is_connected = true`, and cancels the
  removal timer — rather than creating a new player. The client persists its token (guest JWT in
  `localStorage`, §3.1) so a refresh or screen-lock reclaims the seat.
- **[DECIDED] Lobby recovery.** On `JoinRoom` the lobby also sends the caller a `GameState` snapshot (with the
  room's `deckId` and `targetCards`), so a returning player applies the roster, ready flags, host, deck, target cards and audio mode they
  missed. A client whose `JoinRoom` answers `NoSuchSeat` (grace expired, or the room is gone) redoes the REST
  join and tells the player it rejoined; if that fails (room gone, or full) it shows a "you left the room"
  state with a way home, never a silent stale lobby. The REST join, connect and `JoinRoom` sequence lives in
  one client place that lobby, game and play all call.
- On reconnect the server sends the returning caller a **`GameState`** snapshot (§7.2) so their board
  resyncs immediately — including the in-flight `audioToken` if a round is mid-flight, but never the
  current track's identity.
- After the grace window expires the seat is gone; there is no spectator mode, so the removed player can
  only join a *different* room. Reconnection also does not survive a server restart — state is in-memory
  (§7.4, ADR-0001).
- Host disconnect: host role transfers to the lowest `turn_order` connected player, announced by `HostChanged
  { playerId }`. **[DECIDED]** The old host does not reclaim it on return. **[DECIDED]** The one exception is
  the lobby: a host who disconnects there keeps the role through the grace window, so a locked phone doesn't cost
  them the Start button. If the window expires the seat is removed first, the role passes on, and the new host is
  marked ready. With no connected player, a lobby is left without a host
  (`HostChanged { playerId: null }`) and an in-game host keeps the role until another player connects (it then passes to them) or the host
  returns. Once the game has ended the role still passes on disconnect, so someone on the results can take
  the room back to the lobby. The audit row's `host_player_id` stays the host at game start.

---

## 8. Catalogue pipeline (the seeder)

`Cronotune.Tools` — evolution of the existing `CronotuneTools` CLI. Runs **offline**, never at request time.

### 8.1 Commands

```
dotnet run -- scrape playlists.txt
    Pull Spotify playlist metadata (id, title, artist, release_date, duration_ms) for each
    playlist link in the file, into <playlist-id>.csv next to it. Paginates at 50/page.
    Signs in once as the developer (Authorization Code + PKCE, loopback redirect); each
    playlist must be owned by that account (ADR-0004). Client id via dotnet user-secrets.

dotnet run -- match <playlist-id>.csv --out matched.csv
    For each track, find the Deezer track ID. Writes match_confidence and flags
    ambiguous rows for review.

dotnet run -- import <exportify.csv> --out <playlist-id>.csv
    Stand-in for scrape when Spotify refuses the app (e.g. its owner lacks Premium):
    converts an exportify.net playlist export into the same CSV.

dotnet run -- years matched.csv... [--refresh]
    Add each track's MusicBrainz first-release date and Wikidata publication date (ADR-0008)
    to matched.csv, in place. Resumable: dates already there are kept unless --refresh.

dotnet run -- evaluate matched.csv... --corrections year-corrections.csv [--review-out year-review.csv]
    Score the year vote against the reviewed years, say whether each deck would activate, and
    write the flagged playable tracks still to review. No database needed.

dotnet run -- seed matched.csv --playlist <link> --deck "Cronotune Español" --region ES
        [--corrections year-corrections.csv]
    Upsert tracks, create/refresh the deck. Idempotent on spotify_id (tracks) and on
    the playlist (decks.source_playlist_id is unique).

dotnet run -- verify --deck <id>
    Report tracks with unverified years, year disagreements, or missing Deezer IDs.
```

### 8.2 Matching strategy

Spotify → Deezer has no shared identifier, so this is fuzzy matching. Be systematic:

1. Normalise both sides: lowercase, strip accents, remove `(feat. X)`, `- Remastered YYYY`, `(Live)`,
   bracketed suffixes, and punctuation.
2. Query Deezer search with the normalised `"<artist> <title>"`. **[VERIFIED 2026-10]** the advanced
   `artist:"X" track:"Y"` syntax returns no results (and `artist:` alone returns unrelated tracks).
3. Score each candidate: title similarity (Jaro-Winkler) × artist similarity × duration proximity.
4. Accept if score ≥ 0.85 **and** duration within ±3s. Otherwise write `match_confidence` and leave it
   for manual review.
5. Rate-limit to ~5 req/s and retry with backoff when throttled. **[VERIFIED 2026-10]** Deezer throttles
   with HTTP 200 and `{"error":{"code":4,"message":"Quota limit exceeded"}}`, not a 429, and sends no
   Retry-After. Search results carry no release date, so `match` also fetches `/track/{id}` for the chosen
   candidate: two requests per track, about two minutes for a 308-track playlist.

**[VERIFIED 2026-09]** Deezer's public API rate limit is **50 requests per 5 seconds** (~10/s), and the
public catalogue needs no API key. Staying at ~5/s leaves comfortable headroom.

### 8.3 Year correction

This is the quality problem that silently ruins the game, and it's also free TFG content.

- **[DECIDED 2026-10, ADR-0008, superseding ADR-0006 and ADR-0005]** Four sources vote: MusicBrainz (the
  recording's earliest non-bootleg release, among recordings of the same length), Wikidata (the publication
  date of the song entry whose first performer is the track's artist), Spotify and Deezer (the release they
  carry, often a remaster or compilation).
  A `Manual` year wins over all of them.
- `year_verified = true` when two sources agree within 1 year, one of them is MusicBrainz or Wikidata, and
  no source dates the track more than a year earlier still (that is either the real original or another
  song's, as with a cover: a human tells which). The year is the earliest such agreement, taken from the most
  trusted source in it (MusicBrainz, Wikidata, Spotify, Deezer). Spotify and Deezer agreeing alone verify
  nothing: a 1975 song on a 2004 greatest-hits album reports 2004 from both APIs.
- A flagged agreement keeps its year as the guess.
- With no such agreement, flag it with Wikidata's year as the guess, or else the earliest year (reissues only
  ever report later).
- `evaluate` scores the rule against the reviewed years; ADR-0008 has the measurements.
- **[DECIDED 2026-10]** Reviewed years live in `catalogue/year-corrections.csv` (`spotify_id,year,note`), one
  file for every deck. `seed --corrections <file>` stores them as `Manual`, replacing any earlier Manual year,
  so a fresh database gets the same corrections. Its line count is the manual-correction measurement.

Budget real time for this. On a 308-track deck, expect **30–60 tracks needing manual correction**
(that's a guess, not a measurement — measure it and put the real number in the memoria).

### 8.4 What is never stored

Deezer preview MP3 URLs. They rotate. Store `deezer_id` only and resolve the preview URL at round start.

Preview audio. The server buffers a round's MP3 in process memory for a few minutes (§9.3) and never
writes it to the database or disk.

---

## 9. Audio and anti-cheat

### 9.1 The threat

A player opens devtools. If any network response before `RoundResolved` contains the title, the artist,
the year, or a `cdns-preview-*.dzcdn.net` URL, they read the answer and place perfectly every time. In a
party game that's not a theoretical attack — it's the first thing someone will try.

### 9.2 The design

```
Round starts
  → server gets the preview bytes for deezer_id: from memory if prefetched, otherwise it resolves the
    preview URL (API call, ~100ms) and downloads the MP3 (~480 KB), within one 5 s budget
  → no bytes (no preview, Deezer failing, circuit open) → no token: the turn starts without audio
  → server generates audioToken = GUID
  → server caches: audioToken → { audio bytes, roundId, sessionId, expiresAt = now+90s }
  → broadcasts AudioReady { audioToken }        ← the ONLY thing the client gets
  → the turn's clock (the Turn duration) starts once the audio is ready, so a slow fetch can't shorten the turn
  → starts a background prefetch of the track at the top of the draw pile, outside the room lock

Client
  → <audio src="/api/audio/{audioToken}">

Server GET /api/audio/{token}
  → look up cache, 404 if missing/expired
  → serve the bytes from memory, content-type audio/mpeg, with Range support
    (Accept-Ranges: bytes, 206 Partial Content): iOS needs it, and it makes seeking work
  → never contacts Deezer, never redirects (a 302 leaks the CDN URL in the Network tab), and never
    forwards an upstream header
```

**`Results.Redirect` is the mistake to avoid.** It's the obvious implementation and it defeats the entire
design. Serve the bytes.

### 9.3 Caching

- Audio tokens: `IMemoryCache` with absolute 90s expiry. Each entry holds its round's bytes, so they
  stay available for exactly as long as the token does.
- Preview bytes: `deezer_id → MP3`, in a dedicated memory cache with a 5-minute absolute expiry and a
  64 MB size limit (about 130 previews). Every player, replay and range request for a round, and any
  room drawing the same track within those minutes, shares one download. Concurrent requests for the
  same track (a prefetch and an issuance, say) share one download in flight.
- Preview URLs: `deezer_id → previewUrl` for ~10 minutes, so a re-download doesn't re-hit the API.
- A circuit breaker wraps the Deezer client. When at least half of 4+ requests within 30 s fail with
  403, 429, 5xx or a timeout, it opens for 30 s and issuance goes straight to "no audio". It logs once
  when it opens.

### 9.4 Cost

From Deezer: about **1 × 480 KB per round**, whatever the number of players or replays, so roughly
20 MB per game. Deezer only sees the server's IP, so this is what its rate limits and bans count.

To clients: ~480 KB per round per player, ~40 rounds per game, so roughly **20 MB per game per player**
of egress from your VPS. Negligible at TFG scale. Write the number down; being able to state it is worth
more in a defense than having optimised it away.

### 9.5 Legal framing for the memoria

Write a short section covering: no audio is stored or redistributed (a round's preview is buffered in
memory for minutes, never written to disk); previews are fetched on demand from Deezer's public API; the
proxy exists for game integrity, not to circumvent access controls; Spotify is used only for metadata
under its documented Web API. Cite the relevant terms. This is the kind of
consideration that reads as professional maturity.

---

## 10. Frontend (Angular)

**[VERIFIED 2026-09]** The current major is **Angular 22** (shipped 3 Jun 2026). Zoneless change detection
and `OnPush` are the defaults for new projects, and **Vitest** is the default test runner (Karma/Jasmine
removed). The signals-for-state architecture below sidesteps the known Vitest + `zone.js` import issue by
not depending on zone.js at all.

### 10.1 Ground rules

- Standalone components throughout. No `NgModule`.
- `inject()` over constructor injection.
- **Signals for state, RxJS for the wire.** SignalR events arrive as observables; a store adapts them
  into signals; components read only signals. Never let a component subscribe to SignalR directly.
- `ChangeDetectionStrategy.OnPush` everywhere.
- Zoneless is the default in v22, so SignalR callbacks from outside Angular will not trigger change
  detection unless state lands in signals. The architecture above makes this a non-issue — but it's why
  you must not shortcut with plain properties.

### 10.2 Structure

```
client/src/app/
├── core/
│   ├── auth/              auth.service.ts, auth.interceptor.ts, guest/user token handling
│   ├── realtime/          signalr.service.ts  ← connection lifecycle, reconnect, typed event streams
│   └── api/               generated or hand-written typed HTTP clients
├── state/
│   └── game.store.ts      ← signals: roundState, myTimeline, players, tokens, audioToken
├── features/
│   ├── home/              create room / join by code / login
│   ├── lobby/             player list, ready toggle, deck picker, start
│   ├── game/
│   │   ├── game-board/    orchestrator
│   │   ├── timeline/      CDK drag-drop, the centrepiece
│   │   ├── audio-player/  opaque-token player
│   │   ├── guess-panel/   title/artist input
│   │   ├── challenge-bar/ countdown + challenge action  (DEFERRED — future work, §2.3)
│   │   └── reveal/        RoundResolved animation
│   ├── profile/           stats, history (registered only)
│   └── admin/             track verification queue
└── shared/                ui primitives, pipes, countdown directive
```

### 10.3 Routing

```
/                           home
/lobby/:roomCode            guard: hasSession
/game/:roomCode             guard: hasSession + gameInProgress
/profile                    guard: isRegistered
/admin                      guard: isAdmin
```

### 10.4 Timeline component

Use `@angular/cdk/drag-drop`. The timeline renders owned cards sorted by year, with **drop zones between
them**, not on them. Each drop zone carries `{ lowerBoundYear, upperBoundYear }` — dropping emits exactly
the payload `SubmitPlacement` needs, so there's no index-to-bounds translation anywhere in the client.

Mobile matters here — this is a party game played on phones. Test drag-drop on a real device early, and
provide a tap-to-select fallback for the drop zones. Drag on touch is fiddly and you don't want to
discover that in week 10.

### 10.5 Audio player component

```ts
private audio = viewChild.required<ElementRef<HTMLAudioElement>>('player');
token = input.required<string>();

constructor() {
  effect(() => {
    const el = this.audio().nativeElement;
    el.src = `${environment.apiBase}/api/audio/${this.token()}`;
    el.load();
    el.play().catch(() => this.needsUserGesture.set(true));
  });
}
```

Do not bind `[src]` in the template — you'll fight the media element's loading state. Set it
imperatively and call `load()`.

**Autoplay will be blocked** until the user has interacted with the page. Every player taps a lobby
button before the first round ("I'm ready", or the host's "Start game"), and that tap is the gesture,
so the lobby has no separate sound gate. Keep `needsUserGesture` as a fallback.

The board mounts the player only where the room's audio mode says it plays (CONTEXT.md "Audio mode"):
on every device, or in `ActivePlayerOnly` only on the active player's, for the whole turn.

### 10.6 Testing

Priority order, given the timeline: domain rules (xUnit) first, a handful of Angular store tests second,
component tests last. **[VERIFIED 2026-09]** the CLI scaffolds **Vitest** by default in v22.

---

## 11. Deployment

Target: your existing VPS, Docker Compose behind Nginx Proxy Manager.

### 11.1 Compose services

```
api        ASP.NET Core, ports internal only; applies EF migrations at startup
db         postgres:16, named volume, not exposed publicly
client     nginx serving the built Angular bundle and proxying /api and /hubs to api
seeder     one-off (`docker compose run --rm seeder`), loads the committed catalogue
```

Only `client` sits on the NPM proxy network, so the site is one origin behind one proxy host (ADR-0009). `api`, `db`
and `seeder` share an internal network. Runbook: `docs/deployment.md`.

### 11.2 The gotcha that will cost you an evening

**Nginx Proxy Manager blocks WebSockets by default.** Enable "Websockets Support" on the proxy host that serves `/hubs` (the site's only one)
or SignalR silently falls back to long-polling — or fails outright. Verify in the browser's Network tab
that the connection shows as `websocket`, not `xhr`.

Also raise the proxy read timeout; the default will kill idle hub connections between rounds.

### 11.3 Config

| Setting | Where |
|---|---|
| `ConnectionStrings__Default` | compose env / `.env`, not committed |
| `Spotify__ClientId` | seeder only, user-secrets locally; PKCE needs no secret (ADR-0004) |
| `Jwt__Key`, `Jwt__Issuer` | env |
| `Cors__AllowedOrigins` | env, exact origins, comma-separated — never `*`, it breaks credentialed SignalR (the API refuses to start with one) |
| `Database__MigrateOnStartup` | set to `true` by the production compose file only |
| `ForwardedHeaders__KnownNetworks` | appsettings (`172.16.0.0/12, 192.168.0.0/16`, Docker's default pools): the proxies whose `X-Forwarded-For` is believed, so the rate limits see the client's IP |
| `RateLimits__<policy>__PermitLimit`, `__Window` | optional overrides of the §6 rate limits (`auth`, `guest`, `room-creation`, `room-access`) |

Every compose variable is listed, without values, in `.env.example`.

### 11.4 CI

GitHub Actions: build + test on push, build and push images on tag. Deploy by SSH + `docker compose pull && up -d`.
Keep it simple — a complex pipeline is not what earns marks here.

---

## 12. Schedule (12 weeks)

Assumes you're learning Angular in parallel. The first week is deliberately not project work.

| Week | Backend | Frontend | Milestone |
|---|---|---|---|
| 1 | Solution skeleton, EF model, migrations | Angular tutorial, build a throwaway CRUD app | Repo scaffolded, `docker compose up` runs |
| 2 | Seeder: scrape + match | Auth pages, guest flow, HTTP interceptor | 308 tracks matched to Deezer with a review CSV |
| 3 | Seeder: seed + verify; deck endpoints | Home + lobby UI against real API | One deck in the DB, verified enough to play |
| 4 | Domain rules + unit tests (highest value week) | Timeline component with CDK, mock data | `PlacementValidator` fully tested |
| 5 | SignalR hub, join/leave/start, in-memory registry | SignalR service + game store wiring | Two browsers see each other in a lobby |
| 6 | Round loop, timers, audio token + proxy | Audio player, guess panel | **First playable round end-to-end** |
| 7 | Tokens (earn/skip), win condition, final-standings persistence | Reveal, timeline updates | Full game completable |
| 8 | Same-seat reconnect + disconnect handling, edge cases | Mobile layout pass, real-device drag-drop testing | Playable on phones |
| 9 | Stats, history, admin track CRUD | Profile + admin screens | Feature complete |
| 10 | Integration tests, hardening, logging | Polish, loading/error states, a11y pass | Release candidate |
| 11 | Deploy to VPS, CI, WebSocket config | — | **Live at a public URL** |
| 12 | — | — | Memoria written, defense rehearsed, playtested with real people |

**Week 6 is the checkpoint.** If a round isn't playing end-to-end by the end of week 6, start cutting
from §13 immediately rather than hoping to catch up.

---

## 13. Cut list (in order)

When you're behind, cut from the top of this list. Each item moves to "future work" in the memoria,
which is a legitimate and expected section — an honest one reads better than a half-finished feature.

1. Admin verification UI → verify years directly in the DB, keep the endpoints
2. Profile stats and match history screens → keep the `game_results` / `user_stats` writes, drop the screens
3. Guess panel + skip tokens → the core place-and-score loop stands without them
4. Registered accounts → guests only

**Already deferred (not MVP):** the **challenge** mechanic (§2.3) — future work from the outset.
**Promoted to must-have (do not cut):** **same-seat reconnect** (§7.6) — without it the game is
unplayable on phones, where screens lock mid-game.

**Never cut:** the rules engine with its tests, the audio proxy, the seeder, server authority. Those four
are the project's technical argument.

---

## 14. Open items

- [ ] Check the ruleset against a printed rulebook and correct §2
- [x] Confirm the Angular major version and test runner — **Angular 22, Vitest, zoneless default** (§10)
- [x] Confirm Deezer's rate limits — **50 req/5s, no API key** (§8.2)
- [x] Decide the documentation/UI language — **Spanish memoria, English-only UI/code** (§1, §3.1)
- [ ] Check whether San Valero's TFG rubric mandates anything not covered here (UML deliverables,
      specific testing coverage, particular documentation format)
- [ ] Measure the real manual-correction rate on the first deck and record it

---

## 15. Glossary for the memoria

> The canonical glossary lives in `CONTEXT.md` at the repo root; ADRs are in `docs/adr/`. This table is
> the memoria-facing summary.

| Term | Meaning here |
|---|---|
| Deck | A curated set of tracks built from one regional source playlist; playable only past the ≥95% year-verified activation threshold |
| Round | One track played, placed, and resolved (challenges are deferred) |
| Timeline | A player's ordered, owned cards — the win condition is its length; in-memory only |
| Seat | A player's place in a game, keyed by identity, reclaimable on same-seat reconnect |
| Audio token | Opaque, room-scoped, ~90s credential exchanged for an audio stream; carries no answer |
| Live truth | The authoritative in-memory game state; the database never holds live game state |
| Audit trail | The final-standings record persisted at game end; never read back to resume a game |
| Server authority | All correctness decisions happen server-side; clients never hold answers |
