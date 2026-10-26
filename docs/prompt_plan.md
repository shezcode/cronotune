# Cronotune — Implementation Blueprint & Prompt Plan

> Companion to `spec.md` (the frozen contract) and `CONTEXT.md` (the glossary). This document turns
> those into an ordered, test-driven build sequence. It does not restate rules, schemas, or contracts —
> every prompt below points back at the relevant `spec.md` section instead of duplicating it, so if the
> spec changes, re-read the section before running the prompt.
>
> Feed the prompts in **§4** to a code-generation LLM (Claude Code, in this repo) one at a time, in order.
> Each one assumes every previous prompt has been completed, committed, and is green (build passes, tests
> pass). Do not skip ahead — later prompts wire into artifacts earlier ones create.

---

## Progress

**56 of 60 steps done (93%).** Last updated 2026-10-21.

**Next up: Step 13.1 (Stats and history endpoints)**, post-MVP. Chunk 12 is done: `docker compose -f docker-compose.prod.yml` runs the whole app (migrations at startup, a one-off `seeder`, one NPM proxy host), verified end to end on a local copy of the stack; the first real VPS deploy follows `docs/deployment.md` → "First deploy". CI is green in GitHub Actions on both jobs as of step 12.1 (PR #8). The backend (chunks 0–9) and the frontend (chunks 10–11, with integration Gates A–D in `docs/frontend_plan.md`) are complete: the MVP is feature-complete on both ends. Human-only manual checks remain (listed under "Found at Gate D" in `docs/frontend_plan.md`).

Every step in §4 carries a status line: **DONE** (with its commit), **NEXT UP**, or **to do**. Each
finished step was built test-first, reviewed on two axes (coding standards and spec conformance), fixed,
and committed to `main`, which is pushed to `origin`. Open PRs against `main`, never against another
step's branch: a stacked PR merges into its parent branch, not into `main`.

When a step lands: tick it in the checklist with its commit, change its status line in §4 to DONE, move
**NEXT UP** to the following step, update the chunk row, and refresh "Current state" below.

The remaining steps are tagged with the model that should implement them: `[opus]` for steps with
concurrency, state-machine, anti-cheat or cross-cutting integration risk; `[sonnet]` for well-specified,
self-contained work.

### By chunk

| Chunk | Area | Done | Status |
|---|---|---|---|
| 0 | Repo, CI, and Docker consolidation | 1/1 | DONE |
| 1 | Domain rules engine | 9/9 | DONE |
| 2 | Persistence | 5/5 | DONE |
| 3 | Seeder CLI | 5/5 | DONE |
| 4 | Auth API | 4/4 | DONE |
| 5 | Decks & Rooms REST | 3/3 | DONE |
| 6 | SignalR hub skeleton + live-truth registry | 4/4 | DONE |
| 7 | Round loop completion | 4/4 | DONE |
| 8 | Audio proxy & anti-cheat | 3/3 | DONE |
| 9 | Reconnect & disconnect handling | 4/4 | DONE |
| 10 | Frontend foundations | 5/5 | DONE |
| 11 | Frontend game board | 5/5 | DONE |
| 12 | Deployment & CI hardening | 4/4 | DONE |
| 13 | Stats, history, admin (post-MVP; cut per spec §13 if behind schedule) | 0/4 | not started |

### Step checklist

**Chunk 0 — Repo, CI, and Docker consolidation**

- [x] 0.1 Repo, CI, and Docker consolidation · `d824838`

**Chunk 1 — Domain rules engine**

- [x] 1.1 RoomCode value object · `4aa39fc`
- [x] 1.2 YearInterval value object · `7c1756d`
- [x] 1.3 Track and Deck entities · `0bbf91d`
- [x] 1.4 GamePlayer and Timeline · `2a6d589`
- [x] 1.5 PlacementValidator (the centrepiece rule) · `5bcb483`
- [x] 1.6 TurnSequencer · `c4442c9`
- [x] 1.7 WinCondition · `64f6498`
- [x] 1.8 Guess-text normaliser and matcher · `00b772e`
- [x] 1.9 Token rules · `228a9a9`

**Chunk 2 — Persistence**

- [x] 2.1 DbContext skeleton and connectivity proof · `ae505a6`
- [x] 2.2 Catalogue tables (tracks, decks, deck_tracks) · `184d42a`
- [x] 2.3 Account tables (users, user_stats, refresh_tokens) · `4f7b9ca`
- [x] 2.4 Game audit tables (game_sessions, game_players, game_results) · `b0f960f`
- [x] 2.5 Repository interfaces and implementations · `d09b63f`

**Chunk 3 — Seeder CLI**

- [x] 3.1 CLI scaffolding and `scrape` · `75df839`
- [x] 3.2 `match` command and Deezer fuzzy matching · `bb4438a`
- [x] 3.3 Year-correction policy · `7849054`
- [x] 3.4 `seed` command · `8637f6a`
- [x] 3.5 `verify` command · `75e902b`

**Chunk 4 — Auth API**

- [x] 4.1 Guest token issuance · `5ecd442`
- [x] 4.2 Registration and login · `05cd6ac`
- [x] 4.3 Refresh token rotation · `718fcc6`
- [x] 4.4 JWT bearer middleware wiring · `72d82a3`

**Chunk 5 — Decks & Rooms REST**

- [x] 5.1 Deck listing · `d3e7bd3`
- [x] 5.2 Room creation · `89b9db6`
- [x] 5.3 Room join and lobby state · `6a5bf7f`

**Chunk 6 — SignalR hub skeleton + live-truth registry**

- [x] 6.1 GameSessionRegistry with real concurrency control · `992b1eb`
- [x] 6.2 Hub: JoinRoom, LeaveRoom, SetReady, StartGame · `b51274d`
- [x] 6.3 Round state machine skeleton · `348f9c3`
- [x] 6.4 Deadline scanner background service · `f5c3495`

**Chunk 7 — Round loop completion**

- [x] 7.1 SubmitGuess and token award · `1e40d7d`
- [x] 7.2 SubmitPlacement, resolution, and the anti-cheat invariant · `22b9cdf`
- [x] 7.3 UseSkipToken · `7f3df2a`
- [x] 7.4 Win condition and audit persistence · `b3ccc47`

**Chunk 8 — Audio proxy & anti-cheat**

- [x] 8.1 Deezer preview URL resolution and caching · `dfcb374`
- [x] 8.2 Audio token issuance and AudioReady · `1c3176f`, `8b47714`
- [x] 8.3 Streaming proxy endpoint · `bca1e15`

**Chunk 9 — Reconnect & disconnect handling**

- [x] 9.1 Disconnect marking and turn auto-skip · `ea5362d`
- [x] 9.2 Grace window and removal · `7a56103`
- [x] 9.3 Idempotent reconnect and GameState snapshot · `5d18213`
- [x] 9.4 Host transfer on disconnect · `b024997`

**Chunk 10 — Frontend foundations**

- [x] 10.1 Auth service, token storage, HTTP interceptor · `54b5cef`
- [x] 10.2 SignalR service · `bac4ca7`
- [x] 10.3 game.store · `6254253`
- [x] 10.4 Home feature · `3ba9ec0`
- [x] 10.5 Lobby feature · `1e18f89`

**Chunk 11 — Frontend game board**

- [x] 11.1 Timeline component (CDK drag-drop) · `2d613c9`
- [x] 11.2 Audio player component · `910425c`
- [x] 11.3 Guess panel · `fe3eaa0`
- [x] 11.4 Reveal component · `1505e5f`
- [x] 11.5 Game board orchestrator (the integration step) · `5f8b08f`, `cd5a5c3`, `3fe40e1`

Extra frontend steps and gates from `docs/frontend_plan.md` (not counted in the 60): F0 SPA baseline `aa3715d`, F1 contract module `0e2b096`, F2 fake backend `f8802b9`; integration Gates A `1661934`, B `91e57e5`, C `c5127db`, D `a7222a9` (each followed by a commit recording it).

**Chunk 12 — Deployment & CI hardening**

- [x] 12.1 CI correctness re-check · `0f05f81`
- [x] 12.2 Production image builds `[sonnet]`
- [x] 12.3 Nginx Proxy Manager / WebSocket configuration notes `[sonnet]`
- [x] 12.4 Environment and CORS wiring `[sonnet]`

**Chunk 13 — Stats, history, admin (post-MVP; cut per spec §13 if behind schedule)**

- [ ] 13.1 Stats and history endpoints `[sonnet]`
- [ ] 13.2 Admin track verification endpoints `[sonnet]`
- [ ] 13.3 Profile screen (frontend) `[sonnet]`
- [ ] 13.4 Admin screen (frontend) `[sonnet]`

### Current state (verified at the last commit)

| Check | Result |
|---|---|
| Backend build (`backend/Cronotune.slnx`) | 0 warnings, 0 errors |
| Domain unit tests (`Cronotune.Domain.Tests`) | 165 passing |
| Seeder tests (`Cronotune.Tools.Tests`) | 34 passing, HTTP and browser stubbed |
| Database integration tests (`Cronotune.Api.Tests`) | 352 passing, in GitHub Actions too (step 12.1): most against real Postgres (includes the seeder's `seed` and `verify` commands, the REST API through `WebApplicationFactory`, and the hub through real `HubConnection`s over the TestServer's WebSocket transport), the rest in-memory deadline decision, registry, coordinator, round state machine and mocked-HTTP preview resolver tests |
| EF model vs. migrations (`dotnet ef migrations has-pending-model-changes`) | in sync |
| Dev database (`db` service) | migrations `AddCatalogue`, `AddAccounts`, `AddGameAudit`, `KeyUnverifiedQueueOnPageOrder` and `UniqueDeckSourcePlaylist` applied; no catalogue rows yet |
| Frontend (`frontend/client`) | 220 Vitest tests passing and `npm run build` green at Gate D; the fake backend (F2) and the smoke scripts replace the manual two-tab game (see `docs/frontend_plan.md`) |
| `Cronotune.Domain` framework references | none (no EF Core, ASP.NET, or SignalR) |
| `Cronotune.Application` | repository interfaces (`Abstractions/`), JWT issuing (`Auth/`), and live room state plus `GameCoordinator` and `RoundStateMachine` (`Game/`); references Domain, `Microsoft.IdentityModel.JsonWebTokens` and `Microsoft.Extensions.Logging.Abstractions`, no EF Core, ASP.NET or SignalR |

Environment facts the remaining steps rely on:

- The dev container has **no Docker** by design. Integration tests create and drop their own
  `cronotune_test_<guid>` databases on the server in `ConnectionStrings__Default`; CI runs a Postgres
  service container for the same tests. See `docs/adr/0003-integration-tests-on-throwaway-databases.md`.
- `dotnet-ef` 10.0.12 is installed globally (in `~/.dotnet/tools`, which may need adding to `PATH`). Because the dev database is already migrated (Docker `postgres:16-alpine` on host port 5433; set `DOTNET_ROOT=/usr/lib/dotnet` so the .NET 10 SDK is used), **schema
  changes must be new migrations**, never edits to existing ones.

### Decisions made during implementation

Where a ticket turned out to be wrong or underspecified, the fix was applied and the affected prompts in
§4 were amended (look for "As built" notes and extra bullets). The notable ones:

| Step | Decision | Why |
|---|---|---|
| 0.1 | Added a root `.gitignore` and untracked 405 `bin/`/`obj/` files | Build output was staged with nothing excluding it |
| 1.4 | `Timeline.PlacementIntervals()` returns one `YearInterval` per gap, instead of index accessors | A placement is never a positional index (CONTEXT.md); validation becomes an equality check; the list is exactly the frontend's drop zones (§10.4) |
| 1.5 | `PlacementValidator` returns `Illegal` / `Incorrect` / `Correct` | "Illegal but correct" can't be represented; bogus claims such as "anywhere" are rejected, never scored |
| 1.6 | Disconnected players are **not** skipped; their turn resolves by the 45 s timeout | The ticket contradicted spec §7.6 and step 9.1 |
| 1.7 | `DetermineWinner` dropped; the round loop checks `HasWon(activePlayer)` after each round | "First to reach 10" means first in time; a seat-order tie-break could name the wrong winner |
| 1.8 | `TextNormaliser` built here (not in step 3.1) and applied to guesses: suffixes, a leading "the", "&", spacing, small typos; guesses over 200 characters rejected | Guesses are compared with raw Spotify titles; review measured a crafted guess taking seconds to normalise |
| 1.9 | Token rules live on `GamePlayer`; `AwardToken()` reports whether a token was added; the skip flag is scoped to the **turn** | The private setter guards the 0–3 range; a skip draws a new track within the same turn |
| 2.1 | No Testcontainers: throwaway databases on real Postgres, plus a CI Postgres service | The dev container forbids Docker (ADR-0003; spec §5 updated) |
| 2.2 | Enums stored as text; `match_confidence` 0–1 check; timestamps are shadow properties stamped in `SaveChanges`; EF Core pinned to 10.0.12 | New enum members can't renumber rows; bulk or raw-SQL updates must set `updated_at` themselves |
| 2.3 | Identity tables renamed (`users`, `roles`, …); account entities live in Infrastructure | Spec §4.2 names the table `users`; Domain stays framework-free |
| 2.4 | Persisted seat is `GamePlayerRecord`, session is `GameSessionRecord` (Infrastructure, `Persistence/Audit`); `target_cards` has a `> 0` check and its EF sentinel is moved off 0; `created_at`/`joined_at` default to `now()`; added unique `(session_id, turn_order)` and `(session_id, player_id)` | `GameSession` is the planned live-truth type name (§7.4); an explicit `TargetCards = 0` would otherwise be silently stored as 10; one result per player is "written once". Deleting a session cascades to its seats and results |
| 3.1 | `scrape` signs in as the developer (PKCE, loopback redirect) and reads a file of playlist links, writing `<playlist-id>.csv` each; 50 per page; spec §8.1 and §11.3 updated, ADR-0004 added | Spotify's February 2026 changes: playlist tracks only for the owner or a collaborator, `/items` replaces `/tracks`, 50-item pages. Client credentials can't read any playlist |
| 3.4 | `seed` takes `--playlist`; unaccepted rows are stored unplayable and linked, with no Deezer vote; rows without a year are skipped; `decks.source_playlist_id` made unique; seed tests drive the real CLI against Postgres | matched.csv doesn't carry the playlist id; spec §4.1 and step 3.5 expect unplayable tracks in decks; a rejected candidate's date is another recording's |
| 3.3 | An earlier Spotify year is used and verified; only a Deezer-earlier disagreement or a single source is flagged (ADR-0005; spec §8.3 and CONTEXT.md updated). Policy lives in `Cronotune.Domain/Rules` | Deezer gave a reissue year for 4 of 7 sampled tracks; the original rule would send about half a deck to review |
| 3.2 | Plain `"<artist> <title>"` Deezer search; throttling detected as error code 4 as well as 429; a ×0.8 penalty for an unrequested live/remix/etc. version; `match` fetches `/track/{id}` for the best candidate's date; `matched.csv` keeps rejected candidates with `accepted = false` | Verified against the live API: advanced search returns nothing and throttling is HTTP 200; a live Queen take is within 3 s of the studio cut; search results have no release date |
| 4.1 | JWT issuing lives in `Cronotune.Application/Auth`; `Jwt:Key`/`Jwt:Issuer` are read eagerly in `Program.cs` into a `JwtOptions` (key of 32+ bytes or the host won't start); `appsettings.Development.json` carries a dev-only key; the `typ` claim is a payload claim | No DB dependency; same fail-fast as the connection string; compose files already pass `Jwt__Key`/`Jwt__Issuer` |
| 4.2 | Login also issues the first refresh token (`IRefreshTokenStore.IssueAsync`, hex SHA-256 stored); `UserManager.CheckPasswordAsync` rather than `SignInManager` (no cookies, no lockout); `RequireUniqueEmail` on, passwords 8+ characters with no symbol required; register returns 409 for a taken email and 400 for bad input | The login response needs a refresh token before 4.3 exists; this is a bearer-token API, so SignInManager adds nothing; a symbol rule is hostile in a party game |
| 4.3 | `IRefreshTokenStore` gained one method, `ConsumeAsync` (atomic conditional UPDATE, returns the owner or null); refresh is Consume then Issue, logout is Consume alone and always 204; replaying a rotated token is a plain 401 with no token-family revocation | One method serves both endpoints and makes concurrent reuse safe (tested); family revocation is beyond the spec |
| 4.4 | A fallback authorization policy (authenticated user) covers every endpoint, with `[AllowAnonymous]` on `AuthController` and the OpenAPI route, instead of per-controller `[Authorize]`; `MapInboundClaims = false` and zero clock skew; claims are read through `ClaimsPrincipalExtensions` (`PlayerId`, `DisplayName`, `IsGuest`); the template `/weatherforecast` was deleted | "All non-auth endpoints require a token" can't be forgotten on a new controller or the hub; the default claim mapping renames `sub`; the 5-minute default skew would outlast a 15-minute token by a third |
| 5.1 | `IDeckRepository.CountPlayableTracksAsync(deckIds)` returns a dictionary with every requested deck (0 for an empty one); `GET /api/decks/{id}` answers 404 for an inactive deck as well as an unknown one; `region` is serialized as its name ("ES") | One grouped query instead of one per deck; an inactive deck is never offered, so a client can't start a game with it; strings read better than enum numbers on the wire |
| 5.2 | `targetCards` is 2–20, default 10; room creation returns 201, writes the audit `game_sessions` row through `IGameSessionRepository`, and adds an Application-level `GameSession` to a singleton thin `GameSessionRegistry`; unknown and inactive decks both return 404 | A target of 1 means the starting card has already won; 20 keeps games bounded; Step 5.3 needs the persisted session FK, while §7.4 requires live state to remain in memory; one external 404 does not reveal draft deck ids |
| 5.3 | Lobby seats live in memory only; `game_players` rows, host and `InProgress` are written together at `StartGame` (step 6.2). REST join is the only thing that creates a seat; hub `JoinRoom` attaches to it. Host is the room creator's identity, exposed as `hostPlayerId`. 8 seats max; a new identity gets 409 for a full or started room; join order is turn order; `DisplayName` and `IsReady` live on `GamePlayer`; `PlayerId()` renamed `IdentityId()` | ADR-0001 says the audit trail is written at game end, and seat rows written at join would need deleting on every lobby leave and could drift from live state; a hub-created seat would leave ghost seats; the frontend's derived host breaks when the creator is absent or a stranger joins first; `playerId` meant two different ids (identity vs seat) |
| 6.1 | No `GetOrCreate`; `WithSessionAsync(roomCode, work)` takes the lock and re-checks `IsRemoved` after acquiring it; `TimeProvider` is injected | Sessions are created by REST with explicit ids; a caller waiting on the lock while the room is removed must not mutate a dead session |
| 6.2 | A thin hub over a framework-free `GameCoordinator` that returns domain events, mapped to SignalR by `GameEventBroadcaster`; `DrawPile` in Domain, built at `StartGame`; one live connection per seat; the host is ready implicitly and `StartGame` needs ≥ 2 seats, all connected and ready; the audit write happens before any in-memory change | The scanner and chunk 9 need the same transitions without a hub; no step built a draw pile and starting cards plus round tracks must not repeat; a stale socket closing after its replacement attached must not mark the seat disconnected; a failed write must leave the room in `Lobby` |
| 6.3 | The session stores four phases (`Lobby`, `BetweenTurns`, `AwaitingPlacement`, `Ended`) and one `PhaseDeadline`; `Resolving` isn't stored; the first turn starts after the same 5 s pause as every other; a skip keeps `roundId`, `roundNumber` and the deadline (CONTEXT.md gained Turn, Draw pile and a reworded Round) | `TurnStarted`/`RoundResolved` are events and resolution runs under the lock; one deadline gives the scanner one rule; the first `TurnStarted` needs clients to reach the board and unlock audio; a skip can't be used to stall. As built: `EndTurn(bool cardAwarded)`, not `EndTurn(Track?)`, because the only card a turn can award is the session's own track; `GameEnded` standings are `{ playerId, cards }`, ranks left to 7.4; a wrong-phase transition throws; an empty draw pile after a turn ends the game (7.4's default, confirmed) |
| 6.4 | The auto-submit stub ends the turn with no card (turns cycle until 7.2); the scanner re-checks under the lock; lobbies idle 30 min, and seats never attached after 60 s, are removed and the audit row marked `Abandoned`; the hub-level `TurnStarted` test moved here from 6.3 | A do-nothing stub would be re-flagged every 500 ms; a late placement mustn't be overridden; REST seats may never reach the hub; the first `TurnStarted` is produced by the scanner |
| 2.5 | `GetByDeezerIdAsync` returns a list; `UpsertAsync` returns the stored track and always advances `updated_at`; the unverified queue pages oldest first (`created_at`, `id`) and `ix_tracks_unverified_year` is re-keyed on those columns (migration `KeyUnverifiedQueueOnPageOrder`); `GetActiveDecksAsync` reads the `is_active` flag; results go in as Application-level `FinalStanding` records | `deezer_id` isn't unique; the seeder needs the stored id to link `deck_tracks`; the planner now serves the queue's ORDER BY from the index; the flag is the stored threshold decision (3.4 and 13.2 set it); Application can't see Infrastructure's `GameResult` |
| 9.4 | The host role passes to the lowest-turn-order connected Seat on a host disconnect, Lobby leave and grace removal, and the old host does not reclaim it; with nobody connected a Lobby has no host and an in-game host keeps the role until another Seat attaches; the new Lobby host is marked ready; `host_player_id` in the audit row stays the starting host | Spec §7.6 gives only the transfer; reclaiming would flip the host twice for a flaky connection and the client would need a second event; `StartGame` requires every Seat ready, so a non-ready new host could never start |
| 10.1/10.3 (Gate A) | The store's `myPlayerId` comes from the REST join response (`applyJoin`), not from `AuthService`; the lobby and board re-join over REST (idempotent) when the store has no seat | `POST /api/auth/guest` returns the identity id while every `playerId` in room and hub payloads is a per-room seat id (CONTEXT.md, Player id); a refreshed tab learns its seat, roster and host that way |
| 10.2 (Gate B) | Hub calls take one camelCase object (`LeaveRoom`, `StartGame`, `UseSkipToken` none); a `GameError SeatTakenOver` makes the client stop that socket and forget the room; the host gets no ready toggle | A positional argument makes the server throw; the server leaves the evicted socket open, so a transport blip would reconnect and steal the seat back; the host is ready from seating and `SetReady` is a silent no-op |
| 11.3 (Gate C) | A skip is read from the active player's `TokensChanged` dropping mid-turn (then `AudioReady`), not from a second `AudioReady`; a guess needs both fields (1–200 characters) and one is allowed per track, reopened by a skip | The server sends no `TurnStarted` and keeps the `roundId` on a skip; no `AudioReady` follows when the new track has no preview; the hub answers `InvalidGuess` / `GuessAlreadySubmitted` |
| 11.2 (Gate C) | `GET /api/audio/{token}` stays anonymous: the audio token is an opaque 90 s GUID streamed as `audio/mpeg`, never redirected | An `<audio src>` cannot send a bearer header (spec §6, §9); a smoke run found no `Location`, upstream header, `dzcdn.net` URL or track identity in any response or event before `RoundResolved` |
| 11.4/11.5 (Gate C) | Results rank by the server's `finalRank`, which is competition ranking (1, 2, 2, 4) with the winner first; `winnerId` is `null` for a tied lead or an abandoned game | The standings are `{ playerId, cards, finalRank }`; the client never computes a winner or a rank |
| 11.5 (Gate D) | The guess lock lives in the store and survives a same-turn reconnect; a snapshot has no `roundId` and no guess/skip flag, so the server's `GuessAlreadySubmitted` / `SkipNotAllowed` are read as the answer; after a snapshot taken between turns the board asks the room status and ends on `Finished` / `Abandoned`; `SignalrService` rejoins when the tab becomes visible after the retries gave up | `GameState` is sent for any non-lobby phase and carries no phase, a guess or a skip; no result is resent; a locked phone outlasts SignalR's ~2 minute retries while the seat survives the 2 minute grace. No backend change was needed |
| 12.4 | The client container proxies `/api` and `/hubs` to `api:8080`, so production is one origin behind one NPM proxy host (ADR-0009); CORS is still configured but refuses `*` and malformed origins at startup in every environment; the API migrates at startup when `Database__MigrateOnStartup` is set; the catalogue is loaded by a `seeder` image run as a one-off compose service; connection strings disable GSS encryption | Baking an API URL into the bundle ties an image to a domain and makes every request cross-origin; nothing else migrated the production database, and Postgres is reachable only on the internal network; Npgsql otherwise logs a libgssapi error per connection in the slim .NET images |

### Open questions for you

The spec doesn't settle these. A default is written into the relevant prompt so work can continue, but
each is your call:

- [x] **Deck exhaustion**: end the game; most cards wins; a tie means no winner. Confirmed and built in step 6.3.
- [x] **Ranking non-winners** (step 7.4): by cards held, with ties sharing a rank (1, 2, 2, 4). Confirmed and built in step 7.4 (`finalRank` on every standing, competition ranking); the results view shows it (Gate C).
- [x] **`targetCards` range** (step 5.2): 2–20, default 10.
- [x] **Token at the cap** (step 7.1): `TokenAwardedForCurrentTrack` is false when the player already
  holds 3 tokens; step 7.2 carries this actual-award result into `RoundResolved.tokenAwarded`.
- [ ] **First real scrape** (step 3.1): create the Spotify app (redirect URI `http://127.0.0.1:8888/callback`),
  set `Spotify:ClientId` with user-secrets, paste your playlist links into
  `backend/src/Cronotune.Tools/catalogue/playlists.txt`, and run `scrape`. Also decide whether the scraped CSVs
  are committed.
- [ ] Still open from spec §14: check the printed rulebook against §2, check the San Valero TFG rubric,
  and measure the manual year-correction rate once the first deck is seeded.

### Prompts amended with notes for later steps

These later prompts gained bullets during implementation, so read them as written:
3.1, 3.2, 3.4, 3.5, 4.1, 4.2, 4.4, 5.1, 5.2, 5.3, 6.1, 6.2, 6.3, 6.4, 7.1, 7.2, 7.3, 7.4, 9.4, 10.1–11.5 (see `docs/frontend_plan.md`), 12.1, 13.2.
Steps 5.3 and 6.1–6.4 were rewritten after the chunk 5–6 design review (see the decisions table). Step 6.2 is the
largest in chunk 6 (draw pile, repository, coordinator, broadcaster, hub); its prompt orders the work so each
part can be checkpointed.

---

## 0. Grounding: repo state vs. spec, as of this plan

> Historical: everything in this section was resolved by Chunk 0 (commit `d824838`).

Before anything else, know what's actually in the repo, because it diverges from `spec.md` §5 in ways
that will break the first `dotnet restore` and the first CI run if untouched:

- The **real** backend scaffold is `backend/` (`backend/Cronotune.slnx`, `backend/src/Cronotune.*`,
  `backend/tests/Cronotune.*.Tests`), created with `dotnet new` but otherwise empty (`Class1.cs` stubs,
  a default `WeatherForecast` minimal API).
- The **real** frontend scaffold is `frontend/client/` (Angular 22, zoneless, Vitest), already running.
- There are **stray, stale duplicates at repo root**: `src/Cronotune.Domain/Class1.cs`,
  `src/Cronotune.Api/Dockerfile`, and `client/Dockerfile` + `client/nginx.conf`. These match the path
  layout `spec.md` §5 and `docker-compose.prod.yml`/CI assume, but they point at a solution and an
  Angular app that don't exist at those paths anymore. Right now, `.github/workflows/ci.yml` will fail
  (`dotnet restore` finds no solution at repo root; `client/` has no `package.json`), and neither
  production Dockerfile builds.
- `Cronotune.Api.csproj` currently references only `Cronotune.Infrastructure` — not `Cronotune.Application`,
  which every controller and the hub will need.

Chunk 0 fixes this before any feature work starts. Everything after it assumes `backend/` and
`frontend/client/` are the only scaffolds and CI/Docker point at them correctly.

---

## 1. Blueprint (the architecture-first pass)

Read bottom-to-top dependency order, top-to-bottom build order:

1. **`Cronotune.Domain`** (pure C#, zero framework deps) — value objects and rules: `RoomCode`,
   `YearInterval`, `Track`, `Deck`, `Timeline`, `PlacementValidator`, `TurnSequencer`, `WinCondition`,
   token rules, guess-text normalisation/matching. This is the highest-value, most-tested code in the
   project (spec §5, "never cut" list §13) and has no reason to wait on anything else.
2. **`Cronotune.Infrastructure`** — EF Core + Npgsql, mapping plain Domain POCOs via
   `IEntityTypeConfiguration<T>` (Domain stays framework-free per §5), snake_case convention, migrations
   for the catalogue (§4.1), accounts (§4.2), and audit tables (§4.3). Also houses the Deezer/Spotify
   HTTP clients.
3. **`Cronotune.Application`** — use-case services and interfaces sitting between Domain/Infrastructure and
   the two consumers (`Cronotune.Api`, `Cronotune.Tools`): repository interfaces, the in-memory
   `GameSessionRegistry` (live truth, §7.4), round orchestration, auth token issuance.
4. **`Cronotune.Tools`** (the seeder) — consumes Application/Infrastructure directly; no dependency on
   `Cronotune.Api`. Can be built in parallel with the API once the catalogue schema (step 2.2) exists.
5. **`Cronotune.Api`** — composition root: controllers (auth, decks, rooms, audio, admin, me), the SignalR
   hub, DI wiring, JWT auth. Depends on everything above it.
6. **`frontend/client`** — Angular. Mirrors the backend phases: auth/HTTP plumbing → SignalR service →
   game store (signals) → lobby → game board (timeline, audio, guess, reveal) → profile/admin.

Two invariants apply throughout and are worth stating once instead of in every prompt:

- **§7.4 server authority**: nothing about a track's identity crosses the wire before `RoundResolved`.
  Any step that touches an event payload should have a test asserting this.
- **§5**: `Cronotune.Domain` must never gain a reference to EF Core, ASP.NET, or SignalR. If a prompt seems
  to need one, the logic belongs in `Application` or `Infrastructure` instead.

---

## 2. Chunking — first pass (macro chunks)

| # | Chunk | Depends on | Spec refs |
|---|---|---|---|
| 0 | Repo/CI/Docker consolidation | — | §5, §11 |
| 1 | Domain rules engine | 0 | §2, §4.4 |
| 2 | Persistence (EF Core, migrations) | 0, 1 | §4 |
| 3 | Seeder CLI | 2 | §8 |
| 4 | Auth API | 2 | §3, §6 |
| 5 | Decks & Rooms REST | 2, 4 | §6 |
| 6 | SignalR hub skeleton + live-truth registry | 1, 4, 5 | §7.1–§7.4 |
| 7 | Round loop (guess, placement, resolve, tokens, win) | 1, 6 | §2, §7.2, §7.3 |
| 8 | Audio proxy & anti-cheat | 6, 7 | §9 |
| 9 | Reconnect & disconnect handling | 6, 7 | §7.6 |
| 10 | Frontend foundations (auth, SignalR, store, home, lobby) | 4, 5, 6 | §10.1–§10.3 |
| 11 | Frontend game board (timeline, audio, guess, reveal) | 7, 8, 10 | §10.4–§10.6 |
| 12 | Deployment & CI hardening | 0, 3, 8, 9, 11 | §11 |
| 13 | Stats, history, admin (post-MVP, cut-list order per §13) | 2, 4, 7, 12 | §13, §6 Admin/Me |

Chunk 3 (seeder) can run in parallel with 4–9 once chunk 2 is done — it shares no code with the API. The
prompts below still present it in this position because a solo build order benefits from finishing one
vertical slice before starting the next.

---

## 3. Chunking — second pass (right-sized steps) and the sizing review

Each macro chunk above splits into steps sized so that **one step is one red-green-refactor cycle that
ends green and wired in** — never a step that leaves code uncompiled, untested, or unreferenced by
anything else. The test for "too big": if a single step needs more than one new public type *and*
touches more than one project, split it. The test for "too small": if a step has no meaningful behaviour
to assert (e.g., "create an empty folder"), fold it into the next one.

Applying that to the chunks above gives the step list the prompts in §4 follow exactly:

- **Chunk 0** → 1 step (it's infrastructure surgery, not incremental code — see the note in the prompt).
- **Chunk 1** → 9 steps: `RoomCode`, `YearInterval`, `Track`/`Deck`, `Timeline`/`GamePlayer`,
  `PlacementValidator`, `TurnSequencer`, `WinCondition`, guess-text normaliser, token rules.
- **Chunk 2** → 5 steps: DbContext skeleton, catalogue tables, account tables, audit tables, repository
  interfaces + implementations.
- **Chunk 3** → 5 steps: one per CLI command (`scrape`, `match`, `seed`, `verify`) plus the year-correction
  policy as its own tested unit (it's the one piece of business logic hiding inside an I/O-heavy tool).
- **Chunk 4** → 4 steps: guest issuance, register/login, refresh rotation, JWT middleware wiring.
- **Chunk 5** → 3 steps: deck listing, room creation, room join/lobby-state.
- **Chunk 6** → 4 steps: registry + concurrency, hub join/leave/ready/start, round state machine, deadline
  scanner.
- **Chunk 7** → 4 steps: guess+token award, placement+resolve (the anti-cheat-critical step), skip token,
  win condition + audit write.
- **Chunk 8** → 3 steps: Deezer preview resolver+cache, audio-token cache+`AudioReady`, streaming proxy
  endpoint.
- **Chunk 9** → 4 steps: disconnect marking, grace-window timer, idempotent reconnect re-attach, host
  transfer.
- **Chunk 10** → 5 steps: auth service+interceptor, SignalR service, game store, home feature, lobby
  feature.
- **Chunk 11** → 5 steps: timeline (CDK drag-drop), audio player, guess panel, reveal, board orchestrator
  wiring (the integration step, with a scripted-event test standing in for a live server).
- **Chunk 12** → 4 steps: CI paths, Dockerfile paths, compose/NPM websocket notes, env/CORS wiring.
- **Chunk 13** → 4 steps: stats persistence+endpoints, admin endpoints, profile screen, admin screen.

That's 60 steps. It matches the 12-week schedule in spec §12 at roughly 5 steps/week if chunks 3 and
10–11 run in parallel with the backend track, which is exactly how the schedule in §12 assumes the work
splits. If you fall behind, cut from chunk 13 first, then thin chunk 12 to "step 1 only" (CI/Docker must
work; polish can wait) — this mirrors spec §13's cut list.

---

## 4. Prompt series

Each prompt is self-contained: it names the files it touches, the tests to write first, and — critically
— the line that wires the new code into something that already runs. None of them end with code that
nothing calls.

### Chunk 0 — Repo, CI, and Docker consolidation · DONE

**Step 0.1 · DONE** · commit `d824838`

```text
This repo has scaffold drift: backend/ and frontend/client/ are the real, working projects (the dev
container runs Angular out of frontend/client/, and backend/Cronotune.slnx is the real .NET
solution), but repo-root src/ (a stub Cronotune.Domain), repo-root client/ (Dockerfile + nginx.conf), and
.github/workflows/ci.yml all still assume a different, older layout (a root-level .sln, src/Cronotune.*,
tests/Cronotune.*, and an Angular app directly under client/). Fix this before any feature work:

1. Move client/Dockerfile and client/nginx.conf into frontend/client/. Update the Dockerfile's COPY
   paths only if needed (build context becomes frontend/client/, which is already what the file assumes
   internally — package*.json, npm ci, npm run build, dist/cronotune-client/browser).
2. Move src/Cronotune.Api/Dockerfile into backend/src/Cronotune.Api/Dockerfile. Update its COPY lines to the
   real paths: backend/Cronotune.slnx, backend/src/Cronotune.*/*.csproj,
   backend/tests/Cronotune.*.Tests/*.csproj, and the final dotnet publish target
   backend/src/Cronotune.Api/Cronotune.Api.csproj. Build context for this Dockerfile will be backend/.
3. Delete the now-empty repo-root src/ and client/ directories.
4. Fix .github/workflows/ci.yml: the backend job needs `dotnet restore backend/Cronotune.slnx` (and
   build/test against it, or set `working-directory: backend`); the frontend job's working-directory and
   cache-dependency-path must point at frontend/client, not client. The images job's API build context
   becomes backend with file backend/src/Cronotune.Api/Dockerfile; the client build context becomes
   frontend/client with file frontend/client/Dockerfile.
5. Fix the project reference graph so it matches the dependency order Domain → Application →
   Infrastructure → (Api, Tools): add a ProjectReference from Cronotune.Api.csproj to
   Cronotune.Application.csproj (it currently only references Cronotune.Infrastructure). Confirm
   Cronotune.Application references Cronotune.Domain, and Cronotune.Infrastructure references
   Cronotune.Application. Add whichever references are missing.
6. Verify the fix: `cd backend && dotnet build` succeeds from a clean checkout, and
   `cd frontend/client && npm run build` succeeds. Do NOT try to build the Docker images themselves in
   this step (no registry access needed yet) — just confirm the dotnet/npm builds that the Dockerfiles
   depend on are green, and that `docker build -f backend/src/Cronotune.Api/Dockerfile backend` and
   `docker build -f frontend/client/Dockerfile frontend/client` at least get past the COPY/restore
   stages (they will still fail at publish/build if step 1's contents aren't there yet — that's fine,
   this step is about paths, not full image builds).
7. Commit with a message explaining the drift and the fix — this is infrastructure history worth keeping
   legible.

There is no new application code in this step, so there's nothing to unit test — the acceptance
criteria are the two builds in point 6 passing.
```

### Chunk 1 — Domain rules engine (`backend/src/Cronotune.Domain`) · DONE

**Step 1.1 · DONE** · commit `4aa39fc`

```text
Context: Cronotune.Domain currently contains only a placeholder Class1.cs — delete it. This project must
never reference EF Core, ASP.NET Core, or SignalR (spec.md §5); it is pure C#, and its tests
(Cronotune.Domain.Tests, xUnit) are the highest-value tests in the project.

Step 1.1 — RoomCode value object.
Read spec.md §4.3 (room_code: char(6), uppercase alphanumeric, excludes O/0/I/1).
Write Cronotune.Domain.Tests/ValueObjects/RoomCodeTests.cs FIRST:
  - generating a code produces exactly 6 characters
  - generated codes never contain O, 0, I, or 1
  - RoomCode.TryParse rejects wrong length, lowercase, and excluded characters
  - two RoomCode instances with the same string value are equal (value semantics)
Then implement Cronotune.Domain/ValueObjects/RoomCode.cs as a readonly struct/record with a static
Generate() and a static TryParse(string). Run the tests, make them pass, refactor for clarity.
Nothing consumes this yet — that's expected, it's a leaf value object. Confirm `dotnet test` is green in
backend/tests/Cronotune.Domain.Tests before moving on.
```

**Step 1.2 · DONE** · commit `7c1756d`

```text
Step 1.2 — YearInterval value object.
Read spec.md §4.4 (the modelling decision this whole project pivots on: placements are year intervals,
not positions; lowerBound = null means "before everything", upperBound = null means "after everything").
Write Cronotune.Domain.Tests/ValueObjects/YearIntervalTests.cs FIRST:
  - Contains(year) is true when lowerBound <= year <= upperBound
  - Contains(year) with null lowerBound treats it as unbounded below
  - Contains(year) with null upperBound treats it as unbounded above
  - Contains(year) is true on exact boundary matches (ties count, spec §2.2)
  - constructing with lowerBound > upperBound throws
Implement Cronotune.Domain/ValueObjects/YearInterval.cs (record, immutable). This is a leaf type; nothing
wires into it yet. Confirm green tests before moving on.
```

**Step 1.3 · DONE** · commit `0bbf91d`

```text
Step 1.3 — Track and Deck entities.
Read spec.md §4.1 for the fields (Track: id, spotifyId, deezerId, title, artist, releaseYear, yearSource,
yearVerified, durationMs, matchConfidence; Deck: id, name, region, sourcePlaylistId, isActive) and
CONTEXT.md for "Year provenance" and "Deck activation threshold".
Write Cronotune.Domain.Tests/Entities/TrackTests.cs and DeckTests.cs FIRST:
  - a Track without a deezerId reports IsPlayable() == false (spec §4.1: "null = unplayable, excluded
    from decks")
  - Deck.MeetsActivationThreshold(verifiedCount, totalCount) is true only at >= 95% (CONTEXT.md)
Implement Cronotune.Domain/Entities/Track.cs and Deck.cs as plain POCOs — public settable or
init-only properties as appropriate, no EF attributes, no annotations that imply a specific ORM. These
are leaf entities for now (Infrastructure will map them in chunk 2). Confirm green tests.
```

**Step 1.4 · DONE** · commit `2a6d589`

```text
Step 1.4 — GamePlayer and Timeline.
Read CONTEXT.md's "Timeline", "Card", and "Seat" definitions, and spec.md §4.3's game_players
constraint (exactly one of user_id/guest_id is non-null).
Write Cronotune.Domain.Tests/Entities/TimelineTests.cs and GamePlayerTests.cs FIRST:
  - a new Timeline is empty
  - AddCard(track) keeps cards sorted by releaseYear
  - Timeline exposes the bounds needed for placement: LowerBoundFor(index)/UpperBoundFor(index)-style
    accessors (design this so PlacementValidator in step 1.5 can consume it directly — look ahead at
    spec §4.4's YearInterval shape before finalising the API)
  - GamePlayer construction throws if both or neither of userId/guestId are supplied (mirrors the DB
    constraint in the domain layer, where it's actually enforceable pre-persistence)
Implement Cronotune.Domain/Entities/Timeline.cs and GamePlayer.cs (GamePlayer owns a Timeline and a token
count). Confirm green tests. Nothing external consumes these yet.
```

**Step 1.5 · DONE** · commit `5bcb483`

```text
Step 1.5 — PlacementValidator (the centrepiece rule).
Read spec.md §2.2 and §4.4 again — this step turns YearInterval + Timeline into the single pure function
the entire anti-cheat design (§9) and round loop (§7) depend on.
Write Cronotune.Domain.Tests/Rules/PlacementValidatorTests.cs FIRST, covering:
  - placing into an empty timeline is always correct. The only legal claim there is (null, null), the
    single interval Timeline.PlacementIntervals() offers (step 1.4); (null, null).Contains(year) is
    always true. Do not special-case "any bounds accepted": an empty timeline can't occur in real play
    (spec §2.1 deals every player a starting card), so an exception to the honesty check buys nothing
  - placing before the earliest card: correct iff track year <= earliest card's year
  - placing after the latest card: correct iff track year >= latest card's year
  - placing between two cards: correct iff lowerCard.year <= track.year <= upperCard.year
  - tie handling: track year exactly equal to a neighbour's year counts as correct on either side
    (spec §2.2's DECIDED tie rule) — write this as an explicit named test case, not an incidental one
Implement Cronotune.Domain/Rules/PlacementValidator.cs with a single entry point, something like
  PlacementResult Validate(Timeline timeline, YearInterval claimedInterval, int actualYear)
that returns whether the claimed interval was itself a legal claim against the timeline AND whether the
actual year falls inside it. (Design note: the caller submits a YearInterval per spec §7.1's
SubmitPlacement payload — lowerBoundYear/upperBoundYear — so this validator's job is confirming that
interval is honestly bounded by two adjacent timeline cards, or an edge, before checking correctness.)
Confirm green tests. This function has no caller yet outside its tests — that's correct, chunk 7 wires it
into the round loop.
```

**Step 1.6 · DONE** · commit `c4442c9`

```text
Step 1.6 — TurnSequencer.
Read spec.md §7.6 (host transfer to lowest turn_order connected player) and §2.1 (turn passes clockwise).
Write Cronotune.Domain.Tests/Rules/TurnSequencerTests.cs FIRST:
  - Next(currentOrder, players) returns the next player by turn_order (connected or not), wrapping around
  - a disconnected player is NOT skipped: Next still returns them in turn_order. spec §7.6 (the frozen
    contract) says a disconnected player "keeps their seat... Their turns auto-skip after the placement
    timeout", i.e. the turn happens and resolves via the 45s auto-place, which is also what step 9.1
    tests. (An earlier draft of this ticket said to skip them; that contradicted the spec.) Removed
    players (grace window expired, step 9.2) are gone from the list entirely, so Next never sees them
  - NextHost(players) returns the lowest turn_order among connected players
Implement Cronotune.Domain/Rules/TurnSequencer.cs as pure functions over a list of GamePlayer (from step
1.4). Confirm green tests.
GamePlayer from step 1.4 only has UserId, GuestId, Timeline, and Tokens. This step must add what it
needs: TurnOrder and IsConnected, plus an Id (step 7.2's PlacementLocked { playerId } and §4.3's
host_player_id both reference players by id). Leave display_name/joined_at for the lobby and persistence
steps that need them.
```

**Step 1.7 · DONE** · commit `64f6498`

```text
Step 1.7 — WinCondition.
Read spec.md §2.1 ("first player to reach 10 cards... wins") and §4.3 (target_cards, default 10,
configurable per session).
Write Cronotune.Domain.Tests/Rules/WinConditionTests.cs FIRST:
  - HasWon(player, targetCards) is true only when the player's Timeline card count >= targetCards
Implement Cronotune.Domain/Rules/WinCondition.cs. Confirm green tests.
(An earlier draft also asked for DetermineWinner(players) returning the lowest-turn-order winner. It was
dropped in review: §2.1's "first player to reach" is first in time, and with challenges deferred only
the active player can gain a card, so the round loop checks HasWon(activePlayer) after each resolution.
A seat-order tie-break could never fire when checked every round, and would name the wrong winner if a
check ever ran late.)
```

**Step 1.8 · DONE** · commit `00b772e`

```text
Step 1.8 — Guess-text normaliser and matcher.
Read spec.md §2.3's DECIDED guess-matching rule: normalise case/accents/punctuation, strip "feat."
segments, accept near-matches within an edit-distance threshold.
Write Cronotune.Domain.Tests/Rules/GuessMatcherTests.cs FIRST:
  - "Bohemian Rhapsody" matches "bohemian rhapsody" (case)
  - "Céline Dion" matches "celine dion" (accents)
  - "Uptown Funk feat. Bruno Mars" matches "Uptown Funk" (feat. stripping)
  - a guess with one typo within the edit-distance threshold still matches; two+ typos past the
    threshold do not (pick and document a concrete threshold, e.g. Damerau-Levenshtein <= 2 for strings
    over N characters — write this choice down as a comment since the spec leaves the exact algorithm
    open)
  - matching requires BOTH title and artist to match (spec §2.3: "correctly naming the title and
    artist")
Implement Cronotune.Domain/Rules/GuessMatcher.cs. Confirm green tests. No caller yet — chunk 7 step 7.1
wires it into SubmitGuess handling.
(As built: this step also created Cronotune.Domain/Rules/TextNormaliser.cs with all of §8.2's rules, since
guesses are compared against the raw stored Spotify title and need the same suffix stripping. Step 3.1
reuses it.)
```

**Step 1.9 · DONE** · commit `228a9a9`

```text
Step 1.9 — Token rules.
Read spec.md §2.3 fully: one token per correct title+artist guess (regardless of placement outcome), at
most one skip per turn even with multiple tokens, max 3 tokens held.
Write Cronotune.Domain.Tests/Rules/TokenRulesTests.cs FIRST:
  - AwardToken(player) increments tokens, capped at 3 (awarding beyond the cap is a no-op, not an error)
  - SpendToken(player) for a skip decrements by 1 and fails (return false / throw a domain-specific
    exception — pick one and use it consistently with the rest of this project) if the player has 0
    tokens
  - a second skip attempt in the same turn is rejected — model "already skipped this turn" as an
    explicit piece of state the caller passes in or that lives on a per-round tracking type, not as
    global mutable state
Implement Cronotune.Domain/Rules/TokenRules.cs (or extend GamePlayer directly if that reads more naturally
— justify the choice in a one-line comment). Confirm green tests.
(As built: the rules went on GamePlayer, tested in Entities/GamePlayerTokenTests.cs. bool AwardToken()
returns whether a token was actually added (false at MaxTokens = 3); bool TrySpendTokenToSkip(bool
alreadySkippedThisTurn) refuses with false. There is no TokenRules type.)

This closes chunk 1. Run the full Cronotune.Domain.Tests suite once more and confirm everything is green
before starting chunk 2 — this is the code a tribunal/reviewer will read first, so leave it clean.
```

### Chunk 2 — Persistence (`backend/src/Cronotune.Infrastructure`) · DONE (5/5)

**Step 2.1 · DONE** · commit `ae505a6`

```text
Step 2.1 — DbContext skeleton and connectivity proof.
Read spec.md §4 intro (PostgreSQL, EF Core code-first, snake_case via UseSnakeCaseNamingConvention) and
ADR-0001 in docs/adr/ (Postgres is an audit trail, never read back to resume a game — keep this in mind
so you don't accidentally model rounds/placements as tables here).
Add NuGet packages to Cronotune.Infrastructure.csproj: Microsoft.EntityFrameworkCore,
Npgsql.EntityFrameworkCore.PostgreSQL, EFCore.NamingConventions, Microsoft.EntityFrameworkCore.Design.
(As built: no Testcontainers. The dev container has no Docker by design, so integration tests live in
Cronotune.Api.Tests and use tests/Cronotune.Api.Tests/TestInfrastructure/TestDatabase.cs, an xUnit fixture that
creates and drops a cronotune_test_<guid> database on the server from ConnectionStrings__Default; CI's backend
job runs a Postgres service container. See docs/adr/0003-integration-tests-on-throwaway-databases.md.
EF Core arrives transitively via the Npgsql provider; Microsoft.EntityFrameworkCore.Design is added in 2.2.)
Write an integration test FIRST against a throwaway database (there are no migrations yet — this test will
fail to compile/run until you add the DbContext below, which is expected TDD order here: write the test,
watch it fail because CronotuneDbContext doesn't exist, then implement):
  - the DbContext can open a connection and `Database.CanConnectAsync()` returns true
Implement Cronotune.Infrastructure/Persistence/CronotuneDbContext.cs (empty DbSet-wise for now, wired to
UseSnakeCaseNamingConvention()) and a DI extension method AddCronotuneInfrastructure(this IServiceCollection,
IConfiguration) that registers it with Npgsql using ConnectionStrings:Default (matches the env var name
already set in .devcontainer/docker-compose.yml and docker-compose.prod.yml — don't invent a new config
key). Confirm the test passes against the dev container's `db` service.
```

**Step 2.2 · DONE** · commit `184d42a`

```text
Step 2.2 — Catalogue tables (tracks, decks, deck_tracks).
Read spec.md §4.1 in full for exact columns, types, and the two indexes (deezer_id, partial index on
year_verified = false).
Write an integration test FIRST (same TestDatabase fixture as 2.1; give it a hook that applies migrations
with Database.MigrateAsync() once 2.2's first migration exists) that: inserts a Track and a Deck via
the DbContext, links them through deck_tracks, saves, and reads them back with the expected values —
including that yearSource round-trips as the right enum member.
Implement:
  - Cronotune.Infrastructure/Persistence/Configurations/TrackConfiguration.cs and
    DeckConfiguration.cs (IEntityTypeConfiguration<T>, mapping the Cronotune.Domain.Entities.Track/Deck
    from chunk 1 step 1.3 — do not create parallel "TrackEntity" types, map the domain POCOs directly)
  - the deck_tracks join, either as an explicit entity or a skip-navigation, your call
  - register both DbSets on CronotuneDbContext
  - the two indexes from §4.1, via .HasIndex() in the configurations
  - map the Region and YearSource enums as strings (.HasConversion<string>()), not ints. Adding a
    member later (e.g. Region.US, which §4.1 lists as unused for now) must not renumber stored rows,
    and YearSource's zero value is Spotify, so an int default would silently misattribute provenance
  - an EF Core migration: `dotnet ef migrations add AddCatalogue` from backend/src/Cronotune.Infrastructure
    (you'll need the EF Core tools installed and a design-time DbContext factory if Cronotune.Infrastructure
    has no direct entry point — add one if `dotnet ef` can't find the context)
Run the migration against the dev container's db and confirm the integration test passes.
```

**Step 2.3 · DONE** · commit `4f7b9ca`

```text
Step 2.3 — Account tables (users, user_stats, refresh_tokens).
Read spec.md §3.2 and §4.2. This step introduces ASP.NET Core Identity, which does reference
Microsoft.AspNetCore — confirm you're adding it to Cronotune.Infrastructure, NOT Cronotune.Domain.
Add NuGet packages: Microsoft.AspNetCore.Identity.EntityFrameworkCore.
Write an integration test FIRST: create a user via UserManager<ApplicationUser>, confirm display_name
persists (it's not a stock Identity column — you're extending IdentityUser), then insert a matching
user_stats row and a refresh_tokens row, save, and read back.
Implement:
  - Cronotune.Infrastructure/Identity/ApplicationUser.cs : IdentityUser<Guid> with a DisplayName property
  - CronotuneDbContext now derives from IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
    (still in Infrastructure — Domain remains untouched)
  - UserStats and RefreshToken entities/configurations per §4.2's columns
  - migration `AddAccounts`, applied and tested green
```

**Step 2.4 · DONE** · commit `b0f960f`

```text
Step 2.4 — Game audit tables (game_sessions, game_players, game_results).
Read spec.md §4.3 in full AND the callout paragraph right after it about rounds/placements/timelines
being in-memory only. This step persists ONLY session metadata, seat records, and final results — do not
add tables for rounds or placements, that would contradict ADR-0001.
Write an integration test FIRST: create a game_sessions row referencing a Deck (from 2.2), attach two
game_players rows (one with user_id set from 2.3, one with guest_id set and user_id null), save, then
confirm the "exactly one of user_id/guest_id" constraint is enforced at the DB level by attempting an
invalid insert and expecting it to fail. Also insert a game_results row per player and read it back.
Implement the entities/configurations (note: GamePlayer already exists as a pure domain type from chunk 1
step 1.4 for in-memory use during a game — decide here whether the persisted game_players row is the same
type or a distinct persistence-only record, since the domain GamePlayer carries a live Timeline object
that has no business being serialised to a "seat" audit row; the cleaner choice is a separate
Infrastructure-level GamePlayerRecord POCO mapped 1:1 to the table, kept deliberately thin). Add the CHECK
constraint for exactly-one-of via .HasCheckConstraint() in the configuration. Migration `AddGameAudit`,
applied and tested green.
```

**Step 2.5 · DONE** · commit `d09b63f`

```text
Step 2.5 — Repository interfaces and implementations.
Now that chunk 1 (domain) and 2.1–2.4 (schema) exist, bridge them for the layers above.
Write unit/integration tests FIRST (the TestDatabase fixture where the implementation touches the DB) for:
  - ITrackRepository: GetByDeezerId, UpsertAsync (idempotent on spotify_id, per spec §8.1 "seed" command
    requirement), GetUnverifiedAsync (paged, for the future admin queue). Two notes from step 2.2:
    tracks.updated_at is stamped by CronotuneDbContext's SaveChanges override, so an upsert written with
    ExecuteUpdate or raw INSERT ... ON CONFLICT bypasses it and must set updated_at itself (test that
    updated_at advances on a second upsert). And pick the queue's page order now (e.g. id or created_at):
    the partial index ix_tracks_unverified_year currently keys on year_verified, which is always false
    inside the filter; if paging needs an index, add a new migration keying that column WHERE
    year_verified = false. Step 2.2's migration is already applied to the dev database, so change the
    schema with new migrations only
  - IDeckRepository: GetActiveDecksAsync (only decks meeting the activation threshold from step 1.3),
    GetByIdAsync
  - IGameResultRepository: SaveResultsAsync(sessionId, results) — write-once, called once at GameEnded
Define the interfaces in Cronotune.Application/Abstractions/ (new folder — this is the first real content
in Cronotune.Application, replace its Class1.cs stub). Implement them in
Cronotune.Infrastructure/Persistence/Repositories/, registered in the same AddCronotuneInfrastructure DI
extension from step 2.1. Confirm all tests green.

This closes chunk 2. The seeder (chunk 3) and the API (chunks 4+) both build on ITrackRepository/
IDeckRepository from this step — nothing further to wire yet, but confirm `dotnet build` across the whole
backend/Cronotune.slnx solution succeeds now that Application has real content.
(As built: interfaces in Cronotune.Application/Abstractions/, internal implementations in
Persistence/Repositories/, registered scoped. GetByDeezerIdAsync returns every holder, since deezer_id isn't
unique. UpsertAsync loads by spotify_id, overwrites every catalogue field, returns the stored track (with its
existing Id) and marks updated_at modified so SaveChanges stamps it even when nothing changed.
GetUnverifiedAsync(offset, limit) orders by created_at, then id; migration KeyUnverifiedQueueOnPageOrder
re-keys ix_tracks_unverified_year on (created_at, id). GetActiveDecksAsync reads is_active, ordered by name.
SaveResultsAsync takes FinalStanding(PlayerId = the seat's game_players.id, FinalRank, CardsAtEnd, Won), and
rejects empty or duplicate standings, a session that already has results, and seats from another session.)
```

### Chunk 3 — Seeder CLI (`backend/src/Cronotune.Tools`) · DONE (5/5)

**Step 3.1 · DONE** · commit `75df839` · not yet run against real Spotify (needs your app's client id; see ADR-0004)

```text
Step 3.1 — CLI scaffolding and `scrape`.
Read spec.md §8.1's scrape command and §8.2 point 1 (normalisation). Cronotune.Domain/Rules/TextNormaliser.cs
and TextNormaliserTests.cs already exist from step 1.8 and cover §8.2's rules; reuse them in 3.2, don't
duplicate them in Tools. If Deezer data needs a new rule, add a TextNormaliserTests case first AND a
GuessMatcherTests case, because every normaliser rule also changes guess matching (§2.3).
Then, in Cronotune.Tools: add System.CommandLine (or your preferred CLI arg parser — Program.cs is
currently a bare stub, replace it). Write a test project if one doesn't exist yet for Tools
(Cronotune.Tools.Tests) with an HTTP-mocked test FIRST for the scrape command:
  - given a fake Spotify client-credentials response and a fake playlist-items response (mocked via
    HttpMessageHandler), `scrape <playlist-id> --out tracks.csv` writes a CSV with the documented columns
    (id, title, artist, release_date, duration_ms) and paginates at 100/page (assert it follows a `next`
    cursor across two mocked pages)
Implement the scrape command, reading Spotify credentials via dotnet user-secrets (spec §8.1). Confirm
the test is green. Nothing downstream consumes tracks.csv yet — that's step 3.2.
(As built: client credentials can no longer read playlist tracks — Spotify's February 2026 changes — so
scrape signs in as the developer with Authorization Code + PKCE on http://127.0.0.1:8888/callback; see
docs/adr/0004-seeder-reads-spotify-as-the-signed-in-user.md. The command is `scrape <playlists-file>`: one
playlist link per line (src/Cronotune.Tools/catalogue/playlists.txt), one sign-in per run, one
<playlist-id>.csv per playlist next to the file. Pages are 50 (the new maximum) from
GET /playlists/{id}/items, reading each entry's `item`; local files, episodes and unavailable entries are
skipped and counted. Only Spotify:ClientId is configured — PKCE has no secret, and no refresh token is
stored. Tests in Cronotune.Tools.Tests stub HTTP and the browser (FakeAuthorizationCodeReceiver).)
```

**Step 3.2 · DONE** · commit `bb4438a`

```text
Step 3.2 — `match` command and Deezer fuzzy matching.
Read spec.md §8.2 in full (Jaro-Winkler × artist similarity × duration proximity, accept >= 0.85 AND
duration within 3s, rate limit ~5 req/s with backoff on 429).
Write tests FIRST in Cronotune.Tools.Tests:
  - the scoring function (pull it out as a standalone, directly-testable method/class — e.g.
    DeezerMatchScorer — so you can unit test it without HTTP) scores an exact title/artist/duration match
    near 1.0, and a wrong-duration candidate below the 0.85 threshold even with perfect text similarity
  - given a mocked Deezer search response with one good and one ambiguous candidate, `match` picks the
    good one and flags the ambiguous row (when run against a track with no strong candidate) with a
    match_confidence rather than silently accepting a weak match
  - a mocked 429 response triggers a retry with backoff rather than failing the whole run
The input is a CSV written by step 3.1's scrape (<playlist-id>.csv, columns id,title,artist,release_date,
duration_ms); read it with the same CsvHelper column names (ScrapeCommand's ScrapedTrackMap). release_date
can be "1975", "1975-10" or "1975-10-31" (Spotify's album precision), so take the year from the first four
characters.
Implement DeezerMatchScorer (reusing TextNormaliser from 3.1) and the match command, writing
matched.csv with match_confidence per spec's format. Confirm green tests.
(As built: search uses the plain normalised "<artist> <title>" query, since Deezer's advanced syntax now
returns nothing; Deezer throttles with HTTP 200 + error code 4, so DeezerClient retries on that and on 429,
backing off 1–16 s over 6 attempts, and paces requests 200 ms apart. Duration proximity falls linearly to 0
at 30 s apart. A Deezer title naming a version the Spotify title doesn't (live, remix, acoustic,
instrumental, karaoke, demo, unplugged, cover) scores ×0.8, because TextNormaliser strips the bracket and a
real live take — Queen at Wembley — runs within 3 s of the studio cut. Ties go to the higher Deezer rank.
matched.csv columns: spotify_id,title,artist,release_date,duration_ms (Spotify's), deezer_id,deezer_title,
deezer_artist,deezer_duration_ms,deezer_release_date (best candidate, fetched from /track/{id}; Deezer's
"0000-00-00" is dropped), match_confidence (3 decimals, 0 with no candidate), accepted (true/false). The best
candidate is kept even when not accepted, so a reviewer can set accepted=true by hand. A live smoke run
matched 7 of 7 well-known tracks.)
```

**Step 3.3 · DONE** · commit `7849054`

```text
Step 3.3 — Year-correction policy.
Read spec.md §8.3 fully — this is the one piece of real business logic in the seeder and deserves its own
isolated unit, separate from any HTTP or CSV concerns.
Real data from step 3.2's smoke run: Deezer's release_date was a reissue year for 4 of 7 well-known tracks
(Smells Like Teen Spirit 2011, Billie Jean 2009, Despacito 2019, Mr. Brightside 2007), while Spotify's was
the original each time. Deezer often only carries the remaster, so taking the earliest candidate doesn't
help. With the spec's rule (Deezer primary, earlier year on a > 1-year disagreement, year_verified = false)
those tracks still get the right year but all land in the admin queue. Resolved by docs/adr/0005.
Write Cronotune.Tools.Tests (or, if you conclude this is general enough, Cronotune.Domain.Tests — it's pure
logic, so Domain is a defensible home; pick one and note why) FIRST:
  - Deezer year vs Spotify year agreeing (or within 1 year) marks year_verified true, uses the Deezer
    value (primary source per §8.3)
  - disagreement by more than 1 year sets year_verified = false and prefers the EARLIER of the two years
    (spec's DECIDED reasoning: remasters/reissues report later, never earlier)
  - a Manual override always wins regardless of what Deezer/Spotify say
Implement YearCorrectionPolicy as a pure function/class. Confirm green tests. This has no caller wired in
yet.
(As built, per docs/adr/0005: Cronotune.Domain/Rules/YearCorrectionPolicy.Decide(deezerYear, spotifyYear,
manualYear) returns YearDecision(Year, Source, Verified), or null when no source has a year. Domain is the
home: pure logic over Domain's YearSource. Agreement within 1 year → Deezer, verified; Spotify earlier →
Spotify, verified; Deezer earlier → Deezer, unverified; one source only → that one, unverified; Manual wins.)
```

**Step 3.4 · DONE** · commit `8637f6a`

```text
Step 3.4 — `seed` command.
Read spec.md §8.1's seed command (idempotent upsert on spotify_id, creates/refreshes a deck) and §4.1's
Deck.is_active activation rule (>= 95% year_verified, from chunk 1 step 1.3's MeetsActivationThreshold).
Write a test FIRST using the ITrackRepository/IDeckRepository abstractions from chunk 2 step 2.5 (fake or
in-memory implementations for a fast unit test, plus one TestDatabase-backed test for the real
Postgres path):
  - seeding the same matched.csv twice does not create duplicate track rows (idempotent on spotify_id —
    the second run only updates), and the second run advances tracks.updated_at (see the step 2.5 note:
    bulk or raw-SQL upserts bypass the SaveChanges stamp)
  - seeding computes and applies YearCorrectionPolicy (from 3.3) per row before upsert. A row with no year
    from either source (Decide returns null) can't become a track: skip it and report it
  - after seeding, Deck.is_active reflects the >= 95% threshold correctly (test both a deck that clears
    it and one that doesn't)
  - the threshold's totalCount counts only PLAYABLE tracks (Track.IsPlayable(), i.e. deezer_id not
    null): §4.1 excludes unplayable tracks from decks, and nothing upstream enforces that. Test a deck
    whose unplayable tracks would otherwise drag it below (or falsely lift it above) 95%
  - a re-seed must not undo an admin's correction: ITrackRepository.UpsertAsync (step 2.5) overwrites every
    catalogue field, so read the stored track first and feed its year to YearCorrectionPolicy (3.3), where a
    Manual year wins. Test that re-seeding keeps a Manual year and its year_verified
  - read matched.csv (step 3.2's columns): only accepted = true rows get a deezer_id; others are stored
    unplayable or skipped. Dates are raw ("1975", "1975-10", "1975-10-31", or empty), so take the year from
    the first four characters and treat an empty date as no vote
  - IDeckRepository has only reads so far: add what seeding needs (create or refresh a deck by
    source_playlist_id, replace its deck_tracks, set is_active). UpsertAsync returns the stored track, whose
    Id is what deck_tracks needs
Implement the seed command wiring CSV → YearCorrectionPolicy → ITrackRepository/IDeckRepository. Confirm
green tests. This is the first point the seeder actually writes to the real schema from chunk 2 — after
this step, `dotnet run -- seed matched.csv --deck "..." --region ES` against the dev container's db
should produce rows you can inspect with psql.
(As built: `seed matched.csv --playlist <link-or-id> --deck <name> --region <EN|ES>`. Every row with a year
is upserted and linked to the deck; rows match didn't accept are stored with deezer_id null (unplayable)
and their Deezer date gets no vote, since it belongs to a rejected candidate. Rows with no year are skipped
and listed. A stored Manual year is passed to YearCorrectionPolicy, so re-seeding keeps it. is_active uses
MeetsActivationThreshold over playable tracks only. New: ITrackRepository.GetBySpotifyIdAsync,
IDeckRepository.UpsertAsync(deck, trackIds) (idempotent on source_playlist_id, replaces deck_tracks in one
SaveChanges), and migration UniqueDeckSourcePlaylist. The database is built only when seed runs (a
Func<ServiceProvider> passed to SeederCommandLine.Create), so scrape and match need no connection string.
Tests run the real CLI against a TestDatabase in Cronotune.Api.Tests/Seeding, which now references
Cronotune.Tools. An end-to-end match → seed of 4 real tracks into the dev database gave the right year for
all 4; those rows were then deleted.)
```

**Step 3.5 · DONE** · commit `75e902b`

```text
Step 3.5 — `verify` command.
Read spec.md §8.1's verify command (report unverified years, disagreements, missing Deezer IDs).
Step 3.4 links unplayable tracks (deezer_id null) to the deck, so verify can list them from the database.
The database stores only the chosen year, not both votes, so "year disagreements" means the unverified
tracks: under docs/adr/0005 a track is unverified exactly when Deezer's year was earlier than Spotify's, or
only one source had a year. Report those with their year_source; don't re-fetch from Deezer. Run it as the
seed tests do, through the CLI against a TestDatabase in Cronotune.Api.Tests.
Write a test FIRST: given a deck with a mix of verified/unverified/missing-Deezer-id tracks (seeded via
the repositories from 3.4, or an in-memory fake), `verify --deck <id>` produces a report containing the
right counts and lists the offending track ids.
Implement the verify command. Confirm green tests.

This closes chunk 3. Run the seeder end-to-end once against a small real or fixture playlist to confirm
the whole pipeline (scrape → match → seed → verify) works against the dev container's Postgres before
moving on — this is also the moment to start the real "measure the manual-correction rate" open item from
spec.md §14.
(As built: `verify --deck <id>` prints the deck's track and playable counts, the verified share of playable
tracks against the 95% threshold, the stored is_active, then the playable tracks with unverified years
(with year_source) and the tracks missing a Deezer id. New: ITrackRepository.GetByDeckAsync. The
end-to-end run covered match → seed → verify on a 3-track fixture against the dev database (rows deleted
afterwards); scrape, and so the real manual-correction rate, wait on the first real scrape in "Open
questions".)
```

### Chunk 4 — Auth API (`backend/src/Cronotune.Api`) · not started (0/4)

**Step 4.1 · DONE** · `5ecd442`

```text
Step 4.1 — Guest token issuance.
Read spec.md §3.1 in full and §6's Auth section for the exact endpoint shape.
Write an integration test FIRST using WebApplicationFactory (Cronotune.Api.Tests; the UnitTest1.cs placeholder
is already gone). Note: AddCronotuneInfrastructure (step 2.1) reads ConnectionStrings:Default eagerly while
Program.cs registers services, so a factory override via ConfigureAppConfiguration may not be seen and a
host without the variable throws at startup. Either give the factory a TestDatabase connection string via
environment/`UseSetting` before the host builds, or make the registration read configuration lazily
(AddDbContext<T>((sp, options) => ...)). Then: POST /api/auth/guest returns 200 with { token, playerId, displayName }, the token is a
valid JWT with typ = "guest" and sub = a generated GUID, and displayName is drawn from a curated
adjective+noun word list (assert it matches a "Word Word" shape at minimum; if you commit the actual word
list, assert membership).
Implement:
  - Cronotune.Application/Auth/IJwtTokenService.cs + implementation (Infrastructure or Application,
    your call — it has no DB dependency, Application is defensible) issuing 12h guest tokens per §3.1
  - a curated English adjective+noun word list as a small static resource (spec §3.1's "Shy Bassist,
    Wandering Drummer" style — do NOT let guests type their own name, per spec's explicit reasoning)
  - Cronotune.Api/Controllers/AuthController.cs with the POST /api/auth/guest action
  - DI registration in Program.cs
Confirm the integration test is green.
(As built: `IJwtTokenService` has `IssueGuestToken(playerId, displayName)` and lives with `JwtOptions`, `JwtTokenService`
and `GuestNames` (30 adjectives × 30 nouns) in `Cronotune.Application/Auth`. `Program.cs` reads the `Jwt` section
eagerly and registers `TimeProvider.System`. Tests use `AuthApiFactory`, which passes `Jwt:*` and a dummy
connection string through `UseSetting` — that works with the eager reads, so no lazy registration was needed.
`Program` is now `partial` for `WebApplicationFactory<Program>`.)
```

**Step 4.2 · DONE** · `05cd6ac`

```text
Step 4.2 — Registration and login.
Read spec.md §3.2 and §6.
Write integration tests FIRST: POST /api/auth/register with a new email/password/displayName returns
201; a duplicate email returns a conflict; POST /api/auth/login with correct credentials returns
{ accessToken, refreshToken, user } where accessToken is a 15-minute JWT (assert the exp claim, don't
just assert it exists); wrong credentials return 401.
Implement using ASP.NET Core Identity's UserManager/SignInManager (ApplicationUser from chunk 2 step
2.3) inside AuthController. Confirm green tests.
Step 4.1 built the token side: add the 15-minute access-token method to `IJwtTokenService`
(`Cronotune.Application/Auth`, signed with the same `JwtOptions`) and test through `AuthApiFactory`, giving it a
`TestDatabase` connection string via `UseSetting`, since the endpoints now touch the database.
(As built: `IJwtTokenService.IssueUserToken` (typ = "user"); register/login in `AuthController` through
`UserManager`; `AuthApiFactory` takes a `ConnectionString`. Login calls `IRefreshTokenStore.IssueAsync`
(Application/Abstractions, implemented in Infrastructure/Identity) — step 4.3 extends that store with rotate and
revoke, and reuses its hash. Validation attributes on records go on the constructor parameters.)
```

**Step 4.3 · DONE** · `718fcc6`

```text
Step 4.3 — Refresh token rotation.
Read spec.md §3.2 (7-day refresh token, rotated on use, stored hashed) and the refresh_tokens table from
chunk 2 step 2.3.
Write integration tests FIRST: POST /api/auth/refresh with a valid refresh token returns a new
access+refresh pair AND the old refresh token is now rejected if reused (rotation); POST /api/auth/logout
revokes the given refresh token, after which /refresh with it fails.
Implement the refresh/logout actions against IRefreshTokenRepository or similar (add to
Cronotune.Application/Abstractions per the pattern from chunk 2 step 2.5). Store only the hash, never the
raw token, per spec. Confirm green tests.
(As built: no separate repository; `IRefreshTokenStore.ConsumeAsync` revokes atomically and the controller
rotates with Consume then Issue. Tests cover reuse, unknown, expired, logout, and five concurrent refreshes with one
token succeeding exactly once.)
```

**Step 4.4 · DONE** · `72d82a3`

```text
Step 4.4 — JWT bearer middleware wiring.
Read spec.md §6's "All non-auth endpoints require a bearer token (guest or user)" and §7 intro on
SignalR's query-string token requirement (you'll need OnMessageReceived later in chunk 6, but wire the
scheme correctly now so chunk 6 doesn't have to touch auth setup again).
Write an integration test FIRST: add a trivial [Authorize] test endpoint (or reuse one you'll build for
real in chunk 5) and confirm a request with no token gets 401, a request with a guest token succeeds, and
a request with an expired token gets 401.
Implement JWT bearer authentication in Program.cs, validating both guest and registered-user tokens
issued by IJwtTokenService (they should differ only in claims, not in scheme, so one AddJwtBearer
configuration handles both). Confirm green tests.
The signing key, issuer and lifetimes come from `JwtOptions` (read in `Program.cs` since 4.1); validate with the
same key so tokens from `IJwtTokenService` are accepted.

This closes chunk 4. Every endpoint from here on can assume a working [Authorize] and a way to read the
caller's identity (guest GUID or user id) out of the JWT claims.
(As built: no per-controller `[Authorize]` is needed — a fallback policy requires a token everywhere, and `[AllowAnonymous]`
opts out (`AuthController`, OpenAPI). Read the caller with `User.PlayerId()`, `User.DisplayName()` and
`User.IsGuest()` (`Cronotune.Api/ClaimsPrincipalExtensions.cs`). `OnMessageReceived` reads `?access_token=` only under
`/hubs`; tests add a `ProbeController` through `AddApplicationPart`, including one on `/hubs/test-probe`. Chunk 6 still
needs to map the hub itself, and may rely on the fallback policy for it.)
```

### Chunk 5 — Decks & Rooms REST · DONE (3/3)

**Step 5.1 · DONE** · `d3e7bd3`

```text
Step 5.1 — Deck listing.
Read spec.md §6's Decks section — "Never expose deck track listings to clients."
Write integration tests FIRST: GET /api/decks (authorized) returns only active decks (per is_active from
chunk 1/3.4) with { id, name, region, trackCount } — assert the response shape does NOT include a track
list or any track-identifying field; GET /api/decks/{id} returns one deck or 404.
IDeckRepository (step 2.5) returns Deck entities with no count: add one for trackCount, counting only
playable tracks (deezer_id not null, as in step 3.4's threshold) so the number matches what a game can draw.
Implement Cronotune.Api/Controllers/DecksController.cs using IDeckRepository (chunk 2 step 2.5). Confirm
green tests.
(As built: `IDeckRepository.CountPlayableTracksAsync(deckIds)` counts tracks with a Deezer id in one grouped query.
`GET /api/decks/{id}` returns 404 for an inactive deck too, and `region` is the enum name, e.g. "ES". Responses are
`{ id, name, region, trackCount }` only; a test asserts the exact property set. Tests: `Decks/DecksApiTests.cs`.)
```

**Step 5.2 · DONE** · `89b9db6`

```text
Step 5.2 — Room creation.
Read spec.md §4.3 (room_code generation, excluded ambiguous characters — reuse RoomCode.Generate() from
chunk 1 step 1.1, don't reimplement) and §6's Rooms section.
Write integration tests FIRST: POST /api/rooms { deckId, targetCards } returns { roomCode, sessionId }
with a valid, unique 6-character RoomCode; creating a room with a non-existent or inactive deckId returns
a client error, not a 500. Also reject an out-of-range targetCards with a client error: a target of 1 or
less means every player has already won with their starting card (§2.1). The spec sets no range; pick
one (e.g. 2–20, default 10 per §4.3) and document it.
Implement RoomsController's POST action. This needs somewhere to hold the created session before a game
starts — introduce a minimal Application-level IGameSessionStore or reuse the GameSessionRegistry you're
about to build properly in chunk 6 step 6.1 (if you get there first here, that's fine and expected —
build the registry now as a thin in-memory dictionary keyed by room code, and chunk 6 will extend it
rather than replace it). Confirm green tests.
(As built: `targetCards` is 2–20, default 10. The action returns 201, writes a `GameSessionRecord` through
`IGameSessionRepository`, and reserves the same session in the singleton `GameSessionRegistry`; the registry is
the thin live-truth version that step 6.1 will extend. Persistence failure removes the reservation. Unknown and
inactive decks both return 404. Tests create 25 rooms and assert unique valid codes, plus persistence, registry,
authentication, defaulting, and validation.)
```

**Step 5.3 · DONE** · `6a5bf7f`

```text
Step 5.3 — Room join and lobby state.
Read spec.md §6's Rooms section in full, including its [DECIDED] join rules, §4.3's note that lobby seats live in
memory only, and §7.6's idempotent-on-identity note. REST join is the ONLY thing that creates a seat; the hub's
JoinRoom (step 6.2) merely attaches a connection to an existing seat. Keep them separate, but share one
find-or-add-seat method on GameSession. Read CONTEXT.md's Identity id / Player id / Host / Lobby entries first:
`playerId` in every payload from here on is the SEAT id, never the auth identity id.
Domain first, tests first: GamePlayer gains DisplayName (required init) and IsReady (default false).
Write integration tests FIRST:
  - POST /api/rooms/{code}/join returns 200 { sessionId, playerId, hostPlayerId, players[] }; a player is exactly
    { playerId, displayName, turnOrder, isConnected, isReady } (assert the property set)
  - no game_players row is written: seats are not persisted until StartGame (spec §4.3)
  - joining twice with the same identity (guest GUID or user id) returns the same playerId and one seat
  - turnOrder is the join order (0, 1, 2…); a REST-created seat is isConnected = false, isReady = false, except the
    host's seat, which is ready from the moment it is created
  - the host is the identity that CREATED the room: hostPlayerId is null until the creator joins, then their seat id,
    whoever joined first
  - a new identity joining a full room (8 seats) gets 409, and an identity that already holds a seat can still
    re-join the full room; a new identity joining a room whose phase is not Lobby gets 409
  - a non-existent or malformed room code returns 404 (not 400)
  - GET /api/rooms/{code} returns { roomCode, sessionId, status, deck: { id, name, region }, targetCards,
    hostPlayerId, players[] } without the caller having joined; status is "Lobby" / "InProgress" / "Finished" as a name
Implement the join/get actions. Extend the existing Application `GameSession` and `GameSessionRegistry` from step
5.2; do not add another store, and do not touch IGameSessionRepository (no audit writes here). Add:
GameSession.CreatorIdentityId (set by RoomsController.Create from the caller) and HostSeatId (null until the
creator's seat exists, then that seat's id; step 9.4 reassigns it), a Players list capped at
GameSession.MaxPlayers = 8, `GamePhase` {Lobby, BetweenTurns, AwaitingPlacement, Ended} with Phase defaulting to
Lobby (6.1 and 6.3 use the rest), and AddOrFindSeat(identityId, isGuest, displayName). Rename
ClaimsPrincipalExtensions.PlayerId() to IdentityId() (it is the token's sub claim) and update its callers.
The deck name/region for the lobby response comes from IDeckRepository.GetByIdAsync. Confirm green tests.

This closes chunk 5. There is now a full REST path from "nothing" to "in a room's lobby" — manually smoke
test it with the Cronotune.Api.http file (already scaffolded) before moving to the hub.
(As built: `GameSession.TrySeat(identityId, isGuest, displayName, out seat)` is the find-or-add method; it returns
false for a full room or one past `Lobby`, and step 6.2's `JoinRoom` reuses it. `GamePlayer` gained `DisplayName`,
`IsReady` and `IdentityId`; `GamePhase` has all four phases, with `Phase` a plain settable property until 6.3 adds
transitions. The seat list sits behind a plain lock until 6.1 replaces it with the session semaphore, and
`HostSeatId`/`Players` are still read outside it, so a join response is not an atomic snapshot yet.
`Cronotune.Api.http` is now the smoke script (guest, deck, create, join, lobby); it has not been run, because the dev
database has no catalogue rows. A creator who joins after eight others filled the room gets a 409 and is never
host: unlikely, and left as is. `GET` answers 404 if the deck row has vanished. Tests: `Rooms/RoomJoinTests.cs`.)
```

### Chunk 6 — SignalR hub skeleton + live-truth registry · in progress (2/4)

**Step 6.1 · DONE** · commit `992b1eb`

```text
Step 6.1 — GameSessionRegistry with real concurrency control.
Read spec.md §7.4's DECIDED state model in full: a ConcurrentDictionary keyed by room code plus a per-session
SemaphoreSlim so concurrent hub calls for one room serialise. There is no GetOrCreate: sessions are created by
REST with explicit ids, a deck and a creator (step 5.2), so the registry never invents one.
Write unit tests FIRST (Cronotune.Application has no ASP.NET dependency, so they belong in a test project for
Application, or in Cronotune.Api.Tests if none exists):
  - registry.WithSessionAsync(roomCode, work): an unknown room returns "not found" without running work
  - many tasks (e.g. 50) calling WithSessionAsync against the SAME room, each doing an increment-read-write on a
    shared int inside the work, never interleave: the final value is exactly 50
  - Remove(roomCode) while a caller is WAITING for the lock: the waiter gets "not found" and its work does not run
    (Remove sets session.IsRemoved; WithSessionAsync re-checks it after acquiring the semaphore)
  - Remove actually drops the entry (TryGet is false afterwards, and Snapshot() no longer contains it)
  - LastActivityAt is stamped from the injected TimeProvider whenever work runs under the lock
Implement in Cronotune.Application/Game: extend GameSession with a SemaphoreSlim(1, 1), IsRemoved, LastActivityAt,
PhaseDeadline (DateTimeOffset?) and the current round fields (RoundId, RoundNumber, ActivePlayerId, the current
Track, which is NEVER put on the wire before RoundResolved); extend GameSessionRegistry with WithSessionAsync and
Snapshot() (a copy for the scanner to iterate), taking a TimeProvider. Do not introduce a second registry and do not
add GetOrCreate. Step 5.2's TryAdd, TryGet and Remove stay. Confirm green tests.
(As built: tests are in Cronotune.Api.Tests/Game, since Application has no test project. The registry takes a
TimeProvider, registered by AddCronotuneInfrastructure. WithSessionAsync has two overloads: one returns
SessionWorkResult<T>(Found, Value), the other a bool. GameSession.Gate is internal, so the registry is the only way
to take the lock. TryAdd stamps LastActivityAt, so a lobby nobody touches still has an idle clock for step 6.4.
Remove sets IsRemoved before dropping the entry. REST join and lobby GET now run under WithSessionAsync, so the
seat list's private lock is gone and a join response is an atomic snapshot (this closes 5.3's "not atomic yet"
caveat); Players and TrySeat must be called under the room's lock, as the hub in 6.2 will. LastActivityAt is held as
UTC ticks in a long, because the scanner reads it without the lock and a DateTimeOffset read can tear;
PhaseDeadline needs the same treatment when 6.3 starts writing it. A lobby GET counts as activity.)
```

**Step 6.2 · DONE** `[opus]` · commit `b51274d`

```text
Step 6.2 — Hub: JoinRoom, LeaveRoom, SetReady, StartGame.
Read spec.md §7.1 and §7.2 (including PlayerReadyChanged, HostChanged and the GameError code list), §7.3's
[DECIDED] note on stored phases and the draw pile, §4.3's note on writing seats at start, and the JWT-over-query-
string note in §7's intro. The architecture is decided: the hub is THIN. A framework-free
Cronotune.Application/Game/GameCoordinator takes the session lock, mutates GameSession and returns an ordered
IReadOnlyList<GameEvent> (each with an audience: Room or Caller); an Api-layer GameEventBroadcaster maps those
events to SignalR sends. The deadline scanner (6.4) and chunk 9 call the same coordinator, with no hub involved.
Work in this order; this is the biggest step in chunk 6, so commit-ready checkpoints after each:
 1. Domain, tests first: DrawPile — a shuffled queue built from a list of Tracks, Draw(), ReturnToBottom(track).
 2. IDeckRepository.GetPlayableTracksAsync(deckId) (server-side use only; never reaches a client) and
    IGameSessionRepository.StartAsync(session, seats): sets host_player_id, status InProgress, started_at and
    inserts the game_players rows in one transaction. Integration tests against Postgres.
 3. GameCoordinator unit tests, then implementation:
      - JoinRoom needs a seat from REST join (GameError NoSuchSeat otherwise); it attaches the connection, sets
        IsConnected, and returns PlayerJoined (room) / PlayerConnectionChanged. One live connection per seat: the
        session records each seat's current connection id; a newer JoinRoom replaces it and the old connection gets
        GameError SeatTakenOver. A disconnect marks the seat disconnected ONLY if the closing connection id is the
        seat's current one.
      - SetReady is Lobby-only and returns PlayerReadyChanged { playerId, ready }
      - LeaveRoom in a Lobby removes the seat (PlayerLeft); the room is removed from the registry when its last seat
        leaves. During a game LeaveRoom is chunk 9's job: until then return GameError GameAlreadyStarted.
      - A lobby disconnect removes the seat, as §7.6 says.
      - StartGame: GameError NotHost / NotEnoughPlayers (< 2 seats) / PlayersNotReady (any seat disconnected or not
        ready) / DeckTooSmall (fewer playable tracks than players + 10). On success, with the lock held: load and
        shuffle the DrawPile, draw one starting card per seat, then write the audit rows via StartAsync BEFORE any
        in-memory change; if the write throws, return GameError StartFailed and leave the room in Lobby. Then set
        Phase = BetweenTurns with PhaseDeadline = now + 5 s and return GameStarted { players[], turnOrder[],
        hostPlayerId, startingCards[] { playerId, card { title, artist, releaseYear } } }.
 4. Hub integration tests with a real HubConnection against a WebApplicationFactory TestServer (access_token query
    parameter, a JWT from IJwtTokenService): JoinRoom → every connected client gets PlayerJoined; SetReady →
    PlayerReadyChanged; StartGame rejected with the right GameError codes; success → all clients get GameStarted;
    a second connection for the same seat evicts the first; every non-JoinRoom hub method takes room and seat from
    the stored connection mapping (Context.Items), never from a client-supplied id.
Implement Cronotune.Api/Hubs/GameHub.cs and GameEventBroadcaster wired to GameSessionRegistry. Configure
JwtBearerEvents.OnMessageReceived to read access_token from the query string ONLY for paths under /hubs.
Confirm green tests.
(As built: the coordinator PUBLISHES its events through Application's IGameEventPublisher (implemented by
GameEventBroadcaster) while it still holds the room's lock, and also returns them; publishing after the lock would let
two racing calls reach clients in the opposite order. So 6.3's and 6.4's coordinator methods publish the same way, and
the scanner needs no hub. Audiences are Room, Caller and Connection(id); the last is how SeatTakenOver reaches the
evicted socket. The hub joins the SignalR group before attaching and removes the evicted connection afterwards.
GameSession tracks each seat's connection id (Attach/IsAttached/Detach, which also set IsConnected) and gained
RemoveSeat, FindSeat, FindSeatOf and DrawPile. PhaseDeadline is now held as UTC ticks (6.1's caveat). The broadcaster
projects every payload field by field. StartAsync takes the start time from the coordinator. A failed deck load also
gives StartFailed. IsReady is no longer cleared at start, so GameStarted shows everyone ready. When the host's seat
leaves the lobby, HostSeatId is cleared and HostChanged { playerId: null } is sent: per CONTEXT.md the room has no host
until the creator re-joins over REST. A connection that joins a second room first releases its seat in the first. The
JWT query-string hook already existed from 4.4. RoomFull is not a hub code, because REST answers a full room with 409.
The test SignalR client is 10.0.13: 10.0.12's SignalR.Common has GHSA-334f-vvp4-7g6p, which also affects the 10.0.12
server runtime (stateful reconnect, which this hub does not enable); the Dockerfile's floating `aspnet:10.0` tag picks
up the patched runtime on rebuild. Tests: Domain `Entities/DrawPileTests.cs`; Api `Game/GameCoordinatorTests.cs`,
`Hubs/GameHubTests.cs`, `Persistence/GameSessionRepositoryTests.cs`.)
```

**Step 6.3 · DONE** `[opus]` · commit `348f9c3`

```text
Step 6.3 — Round state machine skeleton.
Read spec.md §7.3's state diagram AND its [DECIDED] note, and §2.1's core loop. The session stores four phases
(Lobby, BetweenTurns, AwaitingPlacement, Ended) and one PhaseDeadline. TurnStarted and RoundResolved are EVENTS;
Resolving is not a stored phase because resolution runs to completion under the lock. Read CONTEXT.md's Turn and
Round entries: a skip (step 7.3) keeps the turn's roundId, roundNumber and deadline, and the skipped Track goes to
the bottom of the DrawPile.
This step builds the STRUCTURE without guess/placement logic (that is chunk 7), as a framework-free
RoundStateMachine in Cronotune.Application/Game operating on GameSession, using TurnSequencer (step 1.6) and
WinCondition (step 1.7), and the injected TimeProvider:
  - StartGame leaves the session in BetweenTurns with RoundNumber 0 and a deadline 5 s out (6.2 sets it)
  - BeginTurn(): BetweenTurns → AwaitingPlacement. Picks the active player (the lowest turn_order the first time,
    otherwise TurnSequencer.Next), increments RoundNumber, assigns a new RoundId, draws the Track from the DrawPile
    (kept on the session; never in an event), sets PhaseDeadline = now + 45 s, and returns TurnStarted
    { roundId, activePlayerId, roundNumber, deadlineUtc }
  - EndTurn(awardedCard?): AwaitingPlacement → checks WinCondition.HasWon(activePlayer, targetCards) for the ACTIVE
    player only (not a scan of all players); a win → Ended and a GameEnded event; otherwise → BetweenTurns with
    PhaseDeadline = now + 5 s
Write unit tests FIRST (FakeTimeProvider from Microsoft.Extensions.Time.Testing):
  - BeginTurn picks the lowest turn_order first, sets the 45 s deadline exactly, and returns the right TurnStarted
  - EndTurn without a winner leads to BetweenTurns, and the next BeginTurn picks the next player via TurnSequencer
    (wrapping around)
  - EndTurn WITH a winner leads to Ended and GameEnded, never to another TurnStarted
  - calling a transition from the wrong phase is rejected, not silently ignored
Expose these through GameCoordinator (6.2) as methods returning events. There is no hub-level TurnStarted test in
this step: the first TurnStarted fires when the scanner (6.4) sees the 5 s BetweenTurns deadline pass, so that
test lives in 6.4. Confirm green tests.
(As built: RoundStateMachine takes the TimeProvider and owns TurnDuration (45 s) and BetweenTurnsPause (5 s), which
moved from GameCoordinator. EndTurn takes `bool cardAwarded` instead of a card: the only card a turn can award is the
session's CurrentTrack, which EndTurn adds to the active player's timeline; CurrentTrack is cleared either way.
GameEnded is { winnerId, finalStandings[] { playerId, cards } }, most cards first, then turn order; ranks and the audit
write are 7.4's. A transition from the wrong phase, or BeginTurn after the first turn when the last active seat is
gone, throws InvalidOperationException; the coordinator's BeginTurnAsync/EndTurnAsync let it propagate, so 6.4's
scanner must check due-ness under the lock first (an unknown room returns no events). Both publish with a null caller.
Deck exhaustion, confirmed with 7.4's default: when the DrawPile is empty after a turn that didn't win, EndTurn ends
the game; the most cards wins if one player alone holds them, otherwise winnerId is null.
Tests use the repo's ManualTimeProvider, not FakeTimeProvider. Tests: Api `Game/RoundStateMachineTests.cs` and a
"turns" section in `Game/GameCoordinatorTests.cs`.)
```

**Step 6.4 · DONE** `[opus]` · commit `f5c3495`

```text
Step 6.4 — Deadline scanner background service.
Read spec.md §7.5: "Use a hosted background service scanning for expired deadlines every 500ms, not a Timer per
round." The scanner is the only thing that moves the game forward by time: BetweenTurns → AwaitingPlacement (the 5 s
pause, including before the first turn) and AwaitingPlacement → timeout (45 s).
Write unit tests FIRST for the scanner's decision logic in isolation, as a pure function over (phase, PhaseDeadline,
LastActivityAt, now) using FakeTimeProvider (do not test the 500 ms timing):
  - a BetweenTurns session past its deadline is due for BeginTurn; one before its deadline is not
  - an AwaitingPlacement session past its deadline is due for the auto-submit hook; one before is not
  - a Lobby with no activity for 30 minutes is due for removal; one with a recent LastActivityAt is not
  - a seat that has never attached (still isConnected = false from REST join) for more than 60 s is due for removal
The coordinator RE-CHECKS the same decision inside the session lock, so a placement or join that lands between the
scan and the lock is not overridden: test that a session that stopped being due is left alone.
Implement Cronotune.Api/BackgroundServices/DeadlineScannerService.cs as a BackgroundService (PeriodicTimer, 500 ms)
that calls a public ScanOnceAsync() — tests call that directly after advancing the FakeTimeProvider. Iterate
registry.Snapshot(); catch and log per session so one bad room never stops the loop. The auto-submit hook is a
STUB: on expiry it ends the turn with no card awarded (EndTurnAsync(roomCode, cardAwarded: false)), so turns cycle and the chunk 6 milestone is
visible; step 7.2 replaces its body with the real "after latest card" auto-placement and RoundResolved. A removed
lobby also needs its audit row marked: add IGameSessionRepository.MarkAbandonedAsync(sessionId) and call it.
Register the service in Program.cs. Then the hub-level integration test deferred from 6.3: with a FakeTimeProvider
registered in the WebApplicationFactory, two HubConnections join, ready up and StartGame; after advancing 5 s and
calling ScanOnceAsync, both receive TurnStarted { roundId, activePlayerId, roundNumber, deadlineUtc } with
deadlineUtc exactly now + 45 s; advancing 45 s more and scanning leads to a TurnStarted for the other player.
Confirm the unit tests are green and the hosted service starts without error under WebApplicationFactory.
(Note from 6.3: this stub discards every card, so a long game drains the DrawPile. EndTurn already ends the game with
GameEnded when the pile is empty after a turn, so BeginTurn never draws from an empty pile; test that the scanner leaves
an Ended room alone.)

As built: DeadlineDecision is the pure policy; ProcessDeadlinesAsync re-checks under the room lock without
refreshing LastActivityAt. Each never-attached seat has its own clock, cleared permanently on first attachment;
only lobby seats expire here (in-game grace windows remain chunk 9). Audit abandonment is written before removal
so a failed write can retry; last-seat LeaveRoom and disconnect use the same persistence-before-removal rule.
DeadlineScannerService uses one PeriodicTimer and a fresh DI scope per room, catches
room failures, and exposes ScanOnceAsync. Tests use the existing ManualTimeProvider, as in 6.3. The two-client test
advances the 45 s turn timeout AND the following 5 s pause before expecting the next TurnStarted.

This closes chunk 6. Two browser tabs (or two HubConnections in a manual test) should now be able to join
a room, ready up, start a game, and see a TurnStarted — this is spec §12's Week 5 milestone.
```

### Chunk 7 — Round loop completion · DONE (4/4)

**Step 7.1 · DONE** `[sonnet]` · commit `1e40d7d`

```text
Step 7.1 — SubmitGuess and token award.
Read spec.md §2.3 and §7.1's SubmitGuess row (optional, active player only, before placement).
Write hub integration tests FIRST:
  - the active player submitting a correct title+artist (per GuessMatcher from chunk 1 step 1.8) earns a
    token, broadcast via TokensChanged { playerId, tokens }
  - an oversized guess is rejected at the hub boundary with GameError. GuessMatcher already refuses
    fields over GuessMatcher.MaxGuessLength (200 chars) before normalising, but also cap the SignalR
    maximum receive message size so a huge payload isn't deserialised at all (the default allows ~32KB)
  - a non-active player calling SubmitGuess gets a GameError, not silent failure
  - submitting after placement has already locked is rejected
  - a second SubmitGuess for the same track is rejected (or ignored) and can never award a second token:
    §2.3 grants "one token" per correct naming. Track "already guessed" per drawn track, so a skip (step
    7.3) that draws a fresh track allows one new guess
  - a correct guess while already holding GamePlayer.MaxTokens earns nothing: AwardToken() returns false,
    so no TokensChanged fires and tokens_earned (step 7.4) is not incremented; decide and test whether
    RoundResolved.tokenAwarded reports false in that case (recommended: yes, it reflects what happened)
  - the token is awarded even when the SUBSEQUENT placement turns out wrong (spec §2.3: rewards music
    knowledge regardless of placement outcome) — this needs a test that submits a correct guess then a
    wrong placement and still asserts TokensChanged fired
Implement the SubmitGuess hub method using GuessMatcher.IsCorrect and GamePlayer.AwardToken (chunk 1 steps
1.8/1.9) against the active GameSession. Confirm green tests.
As built: guesses run under the room lock and require AwaitingPlacement, the active attached seat, no placement
lock and time remaining. A valid attempt, even a wrong one, consumes the track's one guess. Assigning CurrentTrack
resets HasGuessedCurrentTrack and TokenAwardedForCurrentTrack (new turns and, later, skips). BeginTurn resets
PlacementLocked. The award flag records AwardToken's actual result, false at the cap; capture it before EndTurn
clears CurrentTrack when building RoundResolved in 7.2. There are no audit/stat writes here; 7.4 must increment
tokens_earned only for actual awards. The hub rejects missing/blank or >200-character fields with InvalidGuess;
the 4096-byte SignalR cap rejects huge messages before deserialisation by closing the sending connection.
Tests: 23 real-hub cases in GameHubGuessTests.cs. Since SubmitPlacement/UseSkipToken are later steps, fixtures
prepare the placement-lock/fresh-track state and EndTurnAsync(cardAwarded: false) verifies that an earned token
survives a turn with no card. Step 7.2 must add the actual wrong-placement → RoundResolved test and use the award
flag (including false at the cap); step 7.3 must exercise fresh-track guessing through UseSkipToken itself.
```

**Step 7.2 · DONE** `[opus]` · commit `22b9cdf`

```text
Step 7.2 — SubmitPlacement, resolution, and the anti-cheat invariant.
Integrate step 7.1's PlacementLocked and TokenAwardedForCurrentTrack state: set the lock on placement, capture the
award flag before EndTurn clears CurrentTrack, and use it for RoundResolved.tokenAwarded. Add hub tests for a
correct guess followed by a wrong placement (token remains) and a correct guess at the cap (tokenAwarded false).
Read spec.md §7.2's RoundResolved row and the bolded invariant right after the event table: "RoundResolved
is the first and only moment the year, title and artist reach the client." Read §9.1 (the threat model)
before writing this step's tests — they should be adversarial, not just happy-path.
Write hub integration tests FIRST:
  - SubmitPlacement by the active player with a legal interval (validated via PlacementValidator, chunk 1
    step 1.5) locks the placement, broadcasts PlacementLocked { playerId, lowerBoundYear, upperBoundYear }
    to the room, then RoundResolved with the track's title/artist/releaseYear and outcome
  - CRITICAL adversarial test: capture every event broadcast from TurnStarted through PlacementLocked
    (i.e. everything BEFORE RoundResolved) and assert none of their serialized payloads contain the
    track's title, artist, or release year in any form. This test is the project's technical argument per
    spec §9 — do not skip it or weaken it to a partial check.
  - a placement submitted by a non-active player is rejected with GameError
  - a malformed payload with lowerBoundYear > upperBoundYear (e.g. { 1992, 1985 }) is rejected with
    GameError and leaves the round untouched. YearInterval's constructor (chunk 1 step 1.2) throws
    ArgumentException on inverted bounds, so the hub must validate or catch before constructing one;
    an uncaught throw here would surface as a hub fault instead of an illegal-claim response
  - the 45s timeout auto-submits "after latest card" (wire the DeadlineScannerService stub hook from
    chunk 6 step 6.4 to actually call this path now) and this auto-submission is broadcast the same way
    a manual one is. Build the claim as new YearInterval(timeline.Cards.LastOrDefault()?.ReleaseYear,
    null): that is always PlacementIntervals()'s last entry, so PlacementValidator judges it legal, and
    on an empty timeline it becomes (null, null), which is also legal
  - PlacementOutcome.Illegal (step 1.5) maps to GameError with the round untouched; only Incorrect and
    Correct may ever appear as RoundResolved's `outcome`
  - after RoundResolved, TimelineChanged fires for the resolving player if they gained a card
Implement SubmitPlacement and the resolution pipeline (PlacementValidator → outcome → card award →
RoundResolved broadcast → 5s pause → next TurnStarted via RoundStateMachine from chunk 6 step 6.3).
Confirm green tests, especially the adversarial one.
As built: SubmitPlacement validates null/inverted requests at the hub and checks the attached active seat, phase,
placement lock and deadline in the coordinator. Illegal intervals produce InvalidPlacement without changing the
round; late or repeated submissions produce PlacementNotAllowed. Manual and timeout submissions share one
room-locked resolution path: PlacementLocked → RoundResolved → TimelineChanged (only on a card award), then
any GameEnded from the existing state machine. The scanner now auto-places after the latest card, including the
empty-timeline (null, null) case; the next turn still waits five seconds. RoundResolved snapshots the actual token
award before EndTurn clears it. The wrong-placement test observes the preserved token through the next host turn.
Tests: 17 new real-hub cases, including correct/incorrect/empty-timeline timeouts and both clients' secrecy checks
for manual and automatic resolution. HubClient records every incoming invocation at the JSON protocol boundary,
including unknown event names; the adversarial scan checks raw and recursively decoded payloads from TurnStarted
through PlacementLocked. Exact public IDs/deadline are exempted to avoid accidental year substrings. A temporary
unregistered-event leak was detected by both secrecy cases, then removed. The old coordinator timeout test now
expects real resolution events. Release backend suite: 435 passing (154 domain, 22 seeder, 259 API); no warnings.
```

**Step 7.3 · DONE** `[sonnet]` · commit `7f3df2a`

```text
Step 7.3 — UseSkipToken.
Assign the fresh draw through CurrentTrack so the per-track guess/award flags reset; preserve the turn's deadline
and placement state. Add a hub test that guesses, skips, then guesses the fresh track once, without a second skip.
Read spec.md §2.3 (skip returns the track to the BOTTOM of the deck, not discarded; at most one skip per
turn even with multiple tokens).
Write hub integration tests FIRST:
  - UseSkipToken by the active player with >= 1 token spends it (TokensChanged fires), the current track
    goes to the bottom of the session's deck order, and a new track begins (assert a fresh AudioReady-
    equivalent signal fires — full audio wiring is chunk 8, so if AudioReady doesn't exist yet, assert
    whatever "new track drawn" signal you have at this point)
  - a second UseSkipToken in the same TURN is rejected even if the player still has tokens. The "already
    skipped" flag passed to GamePlayer.TrySpendTokenToSkip must be scoped to the turn, not to the drawn
    track or a round id: a skip draws a new track within the same turn, so a flag that resets per track
    would let a player holding 3 tokens skip 3 times
  - UseSkipToken with 0 tokens is rejected
  - UseSkipToken by a non-active player is rejected with GameError (§7.1: "Active player")
  - UseSkipToken after the active player's placement has locked is rejected (§7.1: "before placement")
Implement using GamePlayer.TrySpendTokenToSkip (chunk 1 step 1.9) and the session's DrawPile (built in step 6.2:
ReturnToBottom(track), then Draw()). Per the grill decision, a skip keeps the turn's roundId, roundNumber and
PhaseDeadline (the 45 s is NOT extended); only the Track and the audio token change, so assert the deadline is
unchanged after a skip. Confirm green tests.
As built: UseSkipToken runs under the room lock, checks the attached active seat and open placement/deadline,
then uses TrySpendTokenToSkip with session.HasSkippedThisTurn. BeginTurn alone resets the turn-scoped flag.
ReturnToBottom precedes Draw; assigning CurrentTrack resets only the per-track guess/award flags. The turn's
roundId, roundNumber, deadline and placement state stay unchanged. TokensChanged precedes an empty room-wide
TrackDrawn event (temporary until step 8.2 replaces it with AudioReady; never exposes track identity). Refusals
use caller-only SkipNotAllowed or NotYourTurn errors. Guess, skip and placement share IsPlacementOpen.
Tests: 12 real-hub cases cover the bottom-of-pile return, original-deadline resolution, fresh-track guessing and
award-flag reset, next-turn skip reset, insufficient tokens, non-active callers, placement/phase/deadline guards,
and duplicate requests. Full backend suite: 447 passing, 0 warnings/errors; all 68 hub tests pass after review's
shared-eligibility cleanup. Standards review's optional duplication finding addressed; spec review: no findings.
```

**Step 7.4 · DONE** `[opus]` · commit `b3ccc47`

```text
Step 7.4 — Win condition and audit persistence.
Read spec.md §2.1 (10 cards wins) and §4.3 (game_results written once per player at GameEnded — "the
only persisted game-outcome record").
Write hub integration tests FIRST:
  - a player reaching targetCards triggers GameEnded { winnerId, finalStandings[] } instead of another
    TurnStarted (uses WinCondition.HasWon on the active player and RoundStateMachine from chunk 6 step
    6.3); winnerId is that active player
  - finalStandings / final_rank for the non-winners: the spec defines no ranking rule. Rank by cards held
    (descending), with equal counts sharing a rank (standard competition ranking: 1, 2, 2, 4); the winner
    is always rank 1. Record this choice in the commit message and a test
  - GameEnded causes exactly one game_results row per player to be written via IGameResultRepository
    (chunk 2 step 2.5) — assert row count and correct final_rank/cards_at_end/won values against a real
    TestDatabase-backed repository, not a fake, since this is the durability guarantee the whole
    "audit trail" design promises
  - for registered players, user_stats is updated (games_played, games_won, cards_placed, cards_correct,
    tokens_earned); for guests, no user_stats row exists to update and nothing errors
  - deck exhaustion: spec §2.1 draws "a random unplayed track" but never says what happens when none
    remain (wrong cards are discarded, so a long game can drain a deck). Confirmed, and built in 6.3's
    RoundStateMachine.EndTurn: the game ends with GameEnded; winnerId is the player with the most cards if
    unique, otherwise null. Here, give its standings the same ranking rule as above and persist them the
    same way. Test it
IGameResultRepository.SaveResultsAsync (step 2.5) takes FinalStanding records whose PlayerId is the seat's
game_players.id (not a user or guest id), so the game_players rows must already exist when the game ends.
Implement the GameEnded path. Confirm green tests.

This closes chunk 7 — spec §12's Week 6/7 milestone ("first playable round end-to-end" / "full game
completable"). Play a full game manually via two HubConnections or a quick scratch client before moving
on; this is the natural point to also re-run chunk 1's full Domain test suite as a regression check, since
every rule from chunk 1 is now exercised for real.
As built: GameEnded standings now include finalRank, using standard competition ranking (1, 2, 2, 4),
with the winner always first and turn order stabilising ties. Target wins and deck exhaustion share this path.
GamePlayer keeps per-game counts of resolved placements, correct placements and actual token awards; starting
cards and skips do not count as placements, spent tokens stay earned, and guesses at the cap earn nothing.
IGameResultRepository.SaveResultsAsync commits results, Finished status/finished_at and registered-user stats
in one transaction. Stats use atomic increments (including when an identity finishes different rooms at once),
creating a row on the first completed game; guests get no stats. Failed writes retain the final event batch in
live memory for the scanner to retry with a fresh scope; results are saved before events are published.
Tests: GameHubCompletionTests.cs covers real-Postgres results, competition ties, unique/tied exhaustion,
new/existing stats, wrong and timeout placements, spent/capped token awards, transaction rollback and repeated
retry, plus a complete 17-turn game through two HubConnections (10 vs 9 cards). Release backend suite: 452
passing (154 Domain, 22 Tools, 276 Api), zero warnings/errors. Standards/spec reviews: no material findings.
```

### Chunk 8 — Audio proxy & anti-cheat · DONE (3/3)

**Step 8.1 · DONE** `[sonnet]` · commit `dfcb374`

```text
Step 8.1 — Deezer preview URL resolution and caching.
Read spec.md §9.2 and §9.3 (10-minute deezer_id → previewUrl cache) and §8.4 ("what is never stored" —
preview URLs are never persisted to Postgres, only cached in memory).
Write tests FIRST (mock the Deezer HTTP client):
  - resolving a deezerId returns a preview URL from a mocked Deezer track response
  - a second resolution of the same deezerId within 10 minutes does not re-hit the mocked HTTP client
    (assert call count == 1 across two resolutions)
  - after the cache entry's 10-minute expiry (inject a fake clock, don't sleep in a test), a third
    resolution DOES re-hit the client
Implement Cronotune.Infrastructure/ExternalServices/DeezerPreviewResolver.cs using IMemoryCache. Confirm
green tests. Not wired into the round loop yet — that's 8.2.
```

**As built:** `DeezerPreviewResolver.ResolveAsync` resolves the public Deezer track endpoint through a typed
`HttpClient` and shares preview URLs through `IMemoryCache` with absolute ten-minute expiry. Only nonblank
preview URLs are cached; nothing is persisted. Tests use a mocked HTTP handler and a fake cache clock to
verify resolution, reuse, and expiry even after a recent hit. Round-loop wiring remains in 8.2.

Validation: backend build has zero warnings/errors; all 455 backend tests pass (154 Domain, 22 Tools,
279 Api). Standards review: no findings. Spec review: no findings.

**Step 8.2 · DONE** `[opus]` · commits `1c3176f`, `8b47714`

```text
Step 8.2 — Audio token issuance and AudioReady.
Read spec.md §9.2's full sequence diagram and §9.3 (90s absolute expiry on the audio token cache).
Write hub integration tests FIRST:
  - when a round starts (TurnStarted, or immediately after per your chunk 6/7 timing), the server calls
    DeezerPreviewResolver (8.1) and broadcasts AudioReady { audioToken } to the room — and the broadcast
    payload contains ONLY the token, nothing about the track (fold this into the adversarial payload-
    scanning test pattern from step 7.2 — every event up to and including AudioReady is in scope for that
    check)
  - the same audioToken is shared by the whole room for that round, not per-player (spec: "shared by
    every player in the room for one round, not single-use")
Implement an in-memory audioToken cache (GUID → { previewUrl, roundId, sessionId, expiresAt = now+90s })
and wire its issuance into the round-start path from chunk 7 step 7.2's TurnStarted flow. Confirm green
tests.
```

**As built:** `AudioTokenService` resolves previews through the existing resolver and caches opaque GUIDs
with preview URL, round id, session id and an absolute 90-second expiry. Reads do not extend expiry or
consume the credential. The coordinator issues one room-shared `AudioReady { audioToken }` after
`TurnStarted`, and a fresh token on a successful skip, replacing the temporary `TrackDrawn` event.
Resolution stays under the room lock; skips retain their round id and deadline. Missing previews and
provider errors leave the turn playable without audio. Preview HTTP requests time out after five seconds.
The deadline scanner tracks one in-flight task per room and continues its 500 ms ticks while other rooms
resolve previews, so a slow provider cannot hold up unrelated turns. Shutdown drains outstanding work.

Validation: backend build has zero warnings/errors; all 461 backend tests pass (154 Domain, 22 Tools,
285 Api). Hub tests cover shared token payloads, fresh tokens, cache scope/expiry, preview failures and
anti-cheat payload scanning through `AudioReady`, plus a blocked-preview regression for cross-room deadline
handling. Standards review: no findings. Spec review: the cross-room scanner stall was fixed and re-reviewed
with no remaining findings. The streaming endpoint remains step 8.3.

**Step 8.3 · DONE** `[sonnet]` · commit `bca1e15`

```text
Step 8.3 — Streaming proxy endpoint.
Read spec.md §9.2's server GET /api/audio/{token} spec and the explicit warning: "Results.Redirect is the
mistake to avoid... never redirect... stream the bytes."
Write integration tests FIRST:
  - GET /api/audio/{validToken} returns 200, content-type audio/mpeg, and a body (mock the outbound
    Deezer HTTP call; assert the response is NOT a 3xx and has no Location header — this directly tests
    the mistake the spec calls out)
  - GET /api/audio/{expiredOrUnknownToken} returns 404
  - the endpoint requires NO Authorization header (spec §6: "the token is the credential" — an <audio
    src> can't carry headers) — assert an unauthenticated request with a valid token still succeeds,
    which is a deliberate, documented exception to chunk 4's usual [Authorize] rule
Implement Cronotune.Api/Controllers/AudioController.cs, streaming the Deezer response body through
(HttpClient with HttpCompletionOption.ResponseHeadersRead, piped to the response stream — do not buffer
the whole file in memory). Confirm green tests, especially the no-redirect one.

This closes chunk 8. A round should now play actual 30s audio end-to-end in a browser (or curl the token
manually) — check the Network tab shows no cdns-preview-*.dzcdn.net URL anywhere, per spec §9.1's threat
model, as a final manual confirmation alongside the automated adversarial tests from 7.2/8.2.
```

**As built:** `AudioController` exposes anonymous `GET /api/audio/{token}`: the audio token is the
credential. Missing or expired tokens return 404; valid tokens stream Deezer bytes as `audio/mpeg` using
`ResponseHeadersRead` and `CopyToAsync`, with the upstream response kept alive until copying completes.
The endpoint never redirects or forwards upstream headers. Provider connection errors and unsuccessful
upstream responses produce a generic 502, keeping the preview URL out of those responses.

Validation: all 466 Release backend tests pass (154 Domain, 22 Tools, 290 Api), with no build warnings or
errors. Five endpoint tests cover unauthenticated playback, no redirect or CDN URL in response headers,
unknown/expired tokens, repeat playback without extending expiry, incremental streaming and sanitized
connection failures. The streaming test was verified to fail with deliberate whole-response buffering.
A manual HTTP smoke check using a real Deezer preview returned HTTP 200, `audio/mpeg` and 479,827 bytes
through the proxy without authorization or CDN response headers; `ffprobe` confirmed a 29.99-second MP3.
Standards review: no findings. Spec review: no findings.

### Chunk 9 — Reconnect & disconnect handling · DONE (4/4)

**Step 9.1 · DONE** `[sonnet]` · commit `ea5362d`

```text
Step 9.1 — Disconnect marking and turn auto-skip.
Read spec.md §7.6's first two bullets.
Write hub integration tests FIRST:
  - a client disconnecting mid-game (dispose the HubConnection) results in that player's
    is_connected flipping to false, visible to the room via PlayerConnectionChanged, while their seat,
    timeline, and tokens are untouched
  - if the disconnected player is the active player when their 45s placement deadline expires (reuse the
    DeadlineScannerService from chunk 6 step 6.4 / chunk 7 step 7.2's auto-submit path), the turn
    auto-skips exactly as it would for a connected player who simply ran out of time
Implement OnDisconnectedAsync in GameHub updating GameSession/game_players state. Confirm green tests.
```

**As built:** The hub's existing `OnDisconnectedAsync` → `GameCoordinator.DisconnectAsync` path already
marks the live Seat disconnected, retains its Timeline, tokens and turn order, and broadcasts
`PlayerConnectionChanged`. The deadline scanner already uses the same auto-placement path for connected
and disconnected players. No production change or database write was needed: live state remains in memory
per ADR-0001; the `game_players` rows are the audit trail.

Validation: all 471 Release backend tests pass (154 Domain, 22 Tools, 295 Api), with no build warnings or
errors. Five new hub integration cases cover preserved Seat identity, Timeline, tokens and turn order;
the connection event and REST connection flag; no early resolution at 44 seconds; exactly one normal
placement at 45 seconds, including both correct and incorrect outcomes; and the disconnected player's
next turn. Tests were also verified against deliberate failures: omitting disconnect marking fails the
REST connection assertion, and suppressing disconnected auto-placement fails both timeout cases. Both
mutations were restored before the full suite. Reconnect grace expiry and host transfer remain in the
following steps.

**Step 9.2 · DONE** `[opus]` · commit `7a56103`

```text
Step 9.2 — Grace window and removal.
Read spec.md §7.6's grace-window bullet in full (2-minute window; on expiry, remove AND drop their
timeline, no redistribution; if < 2 connected players remain, session becomes Abandoned).
Write tests FIRST for the timer logic in isolation (inject a fake clock/timer abstraction rather than
sleeping 2 real minutes in a test):
  - a disconnected player still absent when the grace window elapses is removed from the session and
    their timeline is dropped (assert the timeline is gone, not redistributed to anyone)
  - if removal brings connected players below 2, session.status becomes Abandoned and a corresponding
    hub broadcast fires (define one if the spec's event table doesn't name it explicitly — GameError or a
    new AbandonedEvent-style message, your call, but be consistent with the existing event-naming
    convention in §7.2)
  - a player who reconnects BEFORE the window elapses cancels the pending removal (this overlaps with
    9.3 — write the test here, wire the actual reconnect behaviour in 9.3)
Implement the grace-window timer (reuse the DeadlineScannerService's polling pattern from 6.4 rather than
inventing a second timing mechanism, if that fits naturally — otherwise justify a second one). Confirm
green tests.
```

**As built:** The existing 500 ms deadline scanner now checks live games even when their turn deadline
is not due. Disconnect starts a per-Seat two-minute clock; attaching clears it. Expiry removes the Seat
and its Timeline without returning cards to the Draw pile or redistributing them, and sends `PlayerLeft`.
The turn cursor retains the removed active Seat's turn order. If that Seat's placement is still open,
its Track is discarded and play continues after the normal pause; an empty Draw pile uses the existing
normal completion path with the remaining Seats' standings.

With fewer than two connected players at removal, live status becomes `Abandoned`, the turn deadline
and mystery Track are cleared, and the audit status is saved before broadcasting `GameEnded` with
`winnerId: null` and empty standings. Abandonment writes no results or stats; failed audit/publication
uses the existing pending-completion retry path. The wire convention is recorded in spec §7.2.
Reconnect timer cancellation is wired through the existing attach path; the caller-only `GameState`
snapshot remains step 9.3, and host transfer on disconnect remains step 9.4.

Validation: all 479 Release backend tests pass (154 Domain, 22 Tools, 303 Api), with no build warnings
or errors. Eight new cases cover the exact grace boundary, Timeline removal without redistribution,
reconnect and a fresh second grace window, removal of the active Seat during/between turns, final-Track
exhaustion, abandonment audit retry, and real hub/REST/Postgres abandonment through the scanner when
no turn deadline is due. Standards review found no issues; spec review found the final-Track exhaustion
edge, which was reproduced with a failing test and fixed before the full regression pass.

**Step 9.3 · DONE** `[opus]` · commit `5d18213`

```text
Step 9.3 — Idempotent reconnect and GameState snapshot.
Read spec.md §7.6's "Same-seat reconnect" bullet and §7.2's GameState row (sent to the reconnecting caller
only; may carry the in-flight audioToken but never the current track's identity).
Write hub integration tests FIRST:
  - a client calling JoinRoom with the SAME identity (guest GUID or user id) as an existing
    game_players seat in an in-progress session re-attaches to that seat: is_connected flips back to
    true, the pending grace-window removal (from 9.2) is cancelled, and NO new player is created (assert
    player count is unchanged and playerId matches the original)
  - the reconnecting caller (and ONLY that caller, not the whole room) receives a GameState snapshot with
    players/turnOrder/tokens/timelines/currentRound and, if a round is mid-flight, the audioToken — but
    the snapshot's serialized payload does not contain the current track's title/artist/year (extend the
    adversarial payload check from step 7.2 to cover this event too)
Implement the reconnect branch of JoinRoom (extending chunk 6 step 6.2's implementation) and the
GameState snapshot builder. Confirm green tests.
```

**As built:** In-progress `JoinRoom` reuses the identity's existing Seat and the existing attach path
restores its connection flag and cancels its grace clock. It publishes `PlayerConnectionChanged` when
needed, without broadcasting another `PlayerJoined`. Each successful in-progress attach, including a
repeated call or Seat takeover, sends `GameState` only to the caller under the room lock.

The snapshot copies players, turn order, host, a `playerId`-keyed token map, and Timeline entries shaped
as `{ playerId, cards[] }`. `currentRound` contains the active player, round number and original deadline
while placement is in flight; otherwise it is null. The session retains the shared opaque audio token,
clears it when the Track changes or resolves, and includes it in the snapshot only for an in-flight
Round (null if the preview is unavailable). The broadcaster projects only these public fields; the
mystery Track never enters the snapshot. Host transfer remains step 9.4.

Validation: all 486 Release backend tests pass (154 Domain, 22 Tools, 310 Api), with no build warnings
or errors. Seven new hub integration cases cover guest and registered identity reuse, preserved Seat
state, grace cancellation, repeated joins, caller-only snapshots, adversarial serialized-payload secrecy,
Seat takeover, pauses before and after a Round, replacement/unavailable audio after a skip, and rejection
after grace removal. The initial reconnect test failed on the missing `GameState` event before the
implementation. Standards review: no findings. Spec review: no findings.

**Step 9.4 · DONE** `[sonnet]` · commit `b024997`

```text
Step 9.4 — Host transfer on disconnect.
Read spec.md §7.6's last bullet: host role transfers to the lowest turn_order connected player.
The host is tracked explicitly (GameSession.HostSeatId, set from the room creator's seat in step 5.3 and sent as
hostPlayerId everywhere), so a transfer must update it and send `HostChanged { playerId }` (spec §7.2).
Write a hub integration test FIRST: when the current host disconnects, the room receives a HostChanged naming
the new host (lowest turn_order among still-connected players — reuse TurnSequencer.NextHost from
chunk 1 step 1.6, don't reimplement the selection logic here), and that new host's subsequent StartGame-
equivalent host-only actions succeed where they'd have failed for a non-host.
Implement the transfer inside OnDisconnectedAsync (extending 9.1). Set the departing host's
IsConnected = false BEFORE calling TurnSequencer.NextHost, otherwise it returns the host who just left.
NextHost returns null when nobody is connected; the "<2 connected → Abandoned" rule stays in step 9.2's
removal logic, not in the sequencer. Confirm green tests.

This closes chunk 9 — spec §12's Week 8 milestone ("playable on phones," where screens lock mid-game).
The full backend MVP is now feature-complete against everything in spec §13's "never cut" and "promoted
to must-have" lists. Run the entire backend test suite (Domain, Infrastructure/Api integration, Tools) as
a full regression pass before starting the frontend chunks.
```

**As built:** `GameCoordinator.PassHost` calls `TurnSequencer.NextHost` after the departing Seat is marked
disconnected (in a game) or removed (in the Lobby) and sends `HostChanged { playerId }` to the room. It
runs on the disconnect path, on a Lobby host leaving, and on grace-window removal of a host. A replaced
connection closing never reaches it. The new Lobby host is marked ready (and `PlayerReadyChanged` is sent
if that changed it), so `StartGame` never waits on them. `hostPlayerId` in the lobby state, `GameStarted`
and `GameState` reads `GameSession.HostSeatId`, so it follows the transfer.

With nobody connected `NextHost` returns null: a Lobby is left without a host (`HostChanged(null)`), while
an in-game host keeps the role with no event. Re-attaching a Seat in a game then hands the role over,
before the `GameState` snapshot, if the host's Seat is still offline. The returning host does not reclaim
the role, and a re-seated creator only becomes host when the room has none. The `game_sessions`
`host_player_id` audit column stays the host at game start. The abandonment rule stays in 9.2's removal.

Validation: all 496 Release backend tests pass (154 Domain, 22 Tools, 320 Api), with no build warnings or
errors. Ten new cases cover the Lobby and in-game hub transfer (including the new host starting the game
where they were refused as a non-host), a non-host disconnect, no connected player, the stale socket, the
creator not reclaiming, and the reconnect hand-over. Standards review: only test naming/shape judgement
calls (a stale test name was renamed). Spec review found that an offline host who kept the role stayed host
after another player connected; that was reproduced with a failing test and fixed before the regression pass.

### Chunk 10 — Frontend foundations (`frontend/client`) · DONE (5/5)

Chunks 10–11 run in parallel with the backend: follow `docs/frontend_plan.md` for their order, extra
steps, and amendments to the prompts below.

**As built:** Chunks 10 and 11 were built on the parallel track in `docs/frontend_plan.md`, which holds
their real order, the three extra steps (F0 SPA baseline, F1 contract module, F2 dev-only fake backend), the
amendments to the prompts below, and the four integration gates (A to D) that reconciled the client with
the real backend. The gates changed several assumptions in these prompts: the client's `playerId` is the
seat id from the REST join, not the auth identity id (10.1, 10.3); the lobby has no ready toggle for the host
(10.5); the hub takes one object per call and a stale second connection is stopped (10.2). Read "Contract
gaps" and the "Found at Gate A/B/C/D" notes there before touching the wire code.

**Step 10.1 · DONE** `[sonnet]` · commit `54b5cef`

```text
Step 10.1 — Auth service, token storage, HTTP interceptor.
Read spec.md §3.1's localStorage persistence note and §10.1's ground rules (standalone, inject(), signals
for state). Read frontend/client/CLAUDE.md's Angular conventions before writing anything — input()/
output()/model(), no NgModule, no ngClass/ngStyle, providedIn: 'root' services.
Write Vitest tests FIRST (frontend/client/src/app/core/auth/auth.service.spec.ts):
  - calling bootstrapGuest() hits POST /api/auth/guest (mock HttpClient) and stores the returned token
  - the token persists across a simulated "page reload" (re-instantiating the service reads localStorage
    and restores state) — wrap localStorage access in a way that's testable and won't throw in a
    private-browsing context (try/catch, per general web-storage hygiene)
  - an HTTP interceptor attaches `Authorization: Bearer <token>` to outgoing requests once a token exists,
    and attaches nothing when it doesn't
Implement core/auth/auth.service.ts (signals for currentToken/currentPlayerId/displayName) and
core/auth/auth.interceptor.ts. Confirm green tests. Nothing calls bootstrapGuest() from a real UI yet —
that's step 10.4.
```

**Step 10.2 · DONE** `[sonnet]` · commit `bac4ca7`

```text
Step 10.2 — SignalR service.
Read spec.md §10.1: "SignalR events arrive as observables; a store adapts them into signals; components
read only signals. Never let a component subscribe to SignalR directly." Read §7's JWT-over-query-string
note — the client must attach the access token the same way.
Write Vitest tests FIRST for core/realtime/signalr.service.ts, mocking @microsoft/signalr's
HubConnection:
  - connect() builds a connection to /hubs/game with accessTokenFactory returning the current auth
    token (from 10.1)
  - each server→client event from spec §7.2 (PlayerJoined, TurnStarted, RoundResolved, etc.) is exposed
    as a typed Observable, not a raw callback
  - a dropped connection triggers SignalR's automatic reconnect (withAutomaticReconnect), and the
    service exposes a connectionState signal/observable components can react to
Implement the service. Confirm green tests. No component uses it yet — that's chunk 11 and the lobby step
below.
```

**Step 10.3 · DONE** `[sonnet]` · commit `6254253`

```text
Step 10.3 — game.store.
Read spec.md §10.2's state/game.store.ts note (signals: roundState, myTimeline, players, tokens,
audioToken).
Write Vitest tests FIRST for state/game.store.ts:
  - subscribing the store to the SignalR service's observables (10.2) and emitting a PlayerJoined event
    updates the players signal
  - emitting TurnStarted updates roundState (activePlayerId, roundNumber, deadlineUtc)
  - emitting TokensChanged for the current player updates the tokens signal
  - emitting RoundResolved for the current player updates myTimeline
  - use fakes/mocks for the SignalR service's observables (e.g. Subjects you push test events through),
    not a real connection
Implement the store using computed()/signals per CLAUDE.md's state-management rules. Confirm green tests.
```

**Step 10.4 · DONE** `[sonnet]` · commit `3ba9ec0`

```text
Step 10.4 — Home feature.
Read spec.md §10.2's home entry and §10.3's routing table (/ → home).
Write a component test FIRST (Vitest + Angular testing utilities) for features/home/:
  - rendering shows "create room" and "join by code" affordances
  - submitting "create room" calls auth.service.bootstrapGuest() (10.1) if no token exists yet, then
    POSTs /api/rooms (mock HttpClient) and navigates to /lobby/:roomCode on success
  - submitting a join code POSTs /api/rooms/{code}/join and navigates to /lobby/:roomCode, or shows an
    inline error on a 404
Implement the standalone home component + route. Confirm green tests. This is the first component wired
to a live route — run `npm start` (already fixed to bind 0.0.0.0 with the allowedHosts fix from earlier
in this session) and manually click through create/join against the real backend from chunks 4–5.
```

**Step 10.5 · DONE** `[sonnet]` · commit `1e18f89`

```text
Step 10.5 — Lobby feature.
Read spec.md §10.2's lobby entry, §10.3's guard (hasSession), and §7.1/§7.2's SetReady/StartGame/
PlayerJoined/GameStarted contract.
Write component tests FIRST for features/lobby/:
  - on init, the component connects the SignalR service (10.2) and calls JoinRoom
  - the player list renders from game.store's players signal (10.3) and updates live when a fake
    PlayerJoined event is pushed through the mocked SignalR service
  - a "ready" toggle calls SetReady over the hub
  - "start game" is visible and enabled only for the host once >= 2 players are ready (mirrors the
    backend's chunk 6 step 6.2 validation — the frontend check is a UX nicety, the backend remains
    authoritative)
  - receiving a GameStarted event navigates to /game/:roomCode
Implement the standalone lobby component, guarded by hasSession per §10.3. Confirm green tests, then
manually verify two browser tabs joining the same room see each other live — spec §12's Week 5 milestone,
frontend side.

This closes chunk 10.
```

### Chunk 11 — Frontend game board · DONE (5/5)

**As built:** See `docs/frontend_plan.md` for the extra steps, the gate reconciliations and what each found.
The ones that changed these prompts: the board rejoins itself on init (REST join for the seat, `JoinRoom`,
rebuild from `GameState`), so `/game/:roomCode` is guarded by `hasSession` only; a skip is read from the
active player's `TokensChanged` (there is no `TurnStarted` and no `roundId` change); the guess needs both
fields and its lock lives in the store; the audio stream is anonymous with an opaque token, so the player
needs no bearer header; results rank by the server's `finalRank` and cope with an abandoned game
(`winnerId: null`, no standings). The 11.5 manual checks are only partly done: the automated smoke runs
against the real backend stood in for the two-tab game, and the real-device drag-drop check, the
locked-phone rejoin and a human two-tab game are still outstanding.

**Step 11.1 · DONE** `[sonnet]` · commit `2d613c9`

```text
Step 11.1 — Timeline component (CDK drag-drop).
Read spec.md §10.4 in full — drop zones are BETWEEN cards, each carrying { lowerBoundYear, upperBoundYear
} directly, so there's no index-to-bounds translation anywhere in the client. Read §14's note: test
drag-drop on a real device early, and provide a tap-to-select fallback.
Write component tests FIRST for features/game/timeline/:
  - given a myTimeline signal value (from game.store, 10.3) with cards [1985, 1992, 2001], the component
    renders drop zones with bounds { null, 1985 }, { 1985, 1992 }, { 1992, 2001 }, { 2001, null } — assert
    these exact bound values, since this is the payload SubmitPlacement needs verbatim
  - dropping onto a zone emits an output with that zone's { lowerBoundYear, upperBoundYear }
  - a tap-to-select interaction (select a zone, then confirm) emits the same payload shape as a drag-drop,
    for the non-drag-drop-capable fallback path
Implement using @angular/cdk/drag-drop per CLAUDE.md conventions (input()/output(), OnPush is already the
v22 default — don't set it explicitly). Confirm green tests. Nothing calls SubmitPlacement with this
output yet — that's 11.5.
```

**Step 11.2 · DONE** `[sonnet]` · commit `910425c`

```text
Step 11.2 — Audio player component.
Read spec.md §10.5 verbatim — it specifies the exact implementation pattern (imperative src/load()/play(),
not a template [src] binding) and the autoplay-gate requirement.
Write component tests FIRST for features/game/audio-player/:
  - given a token input() value, the component sets the underlying <audio> element's src to
    `${apiBase}/api/audio/{token}` and calls load() (spy on the native element)
  - if play() rejects (simulate autoplay block), needsUserGesture becomes true and a "tap to start"
    affordance renders
  - changing the token input to a new value re-triggers src/load/play (new round, new token)
Implement following spec §10.5's code sketch almost verbatim — it's already been designed for you, don't
improvise a different pattern. Confirm green tests.
```

**Step 11.3 · DONE** `[sonnet]` · commit `fe3eaa0`

```text
Step 11.3 — Guess panel.
Read spec.md §7.1's SubmitGuess payload and §2.3's guess-matching context (the matching itself is
server-side via GuessMatcher from chunk 1 step 1.8 — this component only collects and submits input).
Write component tests FIRST for features/game/guess-panel/:
  - title/artist text inputs, a submit output emitting { title, artist }
  - the panel disables/hides once the active player has already submitted a placement for the round (per
    spec §7.1: "before placement") — drive this off a roundPhase-style input, not local state that could
    drift from the server
Implement. Confirm green tests.
```

**Step 11.4 · DONE** `[sonnet]` · commit `1505e5f`

```text
Step 11.4 — Reveal component.
Read spec.md §7.2's RoundResolved payload.
Write component tests FIRST for features/game/reveal/:
  - given a RoundResolved-shaped input (track title/artist/releaseYear, outcome, awardedToPlayerId,
    tokenAwarded), the component renders the revealed track info and a correct/incorrect indicator
  - it does not render anything about the track before that input arrives (guard against accidentally
    wiring an earlier signal into this component that would leak identity client-side ahead of the
    server's own §9 guarantee — this is a UI-layer echo of the backend's anti-cheat invariant, worth its
    own explicit test)
Implement. Confirm green tests.
```

**Step 11.5 · DONE** `[opus]` · commits `5f8b08f`, `cd5a5c3`, `3fe40e1`

```text
Step 11.5 — Game board orchestrator (the integration step).
Read spec.md §10.2's game-board entry ("orchestrator") and §7.3's full round state machine — this
component's job is routing game.store's roundState (10.3) to the right child component from 11.1–11.4 at
the right phase, and wiring their outputs to SignalR service calls (10.2).
Write a component test FIRST that drives the WHOLE round loop through mocked SignalR events, pushed in
sequence through the same fakes used in step 10.3's store tests:
  - TurnStarted → guess-panel and timeline both become interactive, audio-player receives the token once
    AudioReady arrives
  - the timeline's placement output triggers a SubmitPlacement call on the SignalR service
  - RoundResolved arriving swaps the board into showing the reveal component with the resolved data, and
    the timeline output becomes disabled again until the next TurnStarted
  - GameEnded navigates to a results view (build a minimal one now if it doesn't exist yet — a simple
    standings list satisfies spec §7.2's finalStandings payload; a fuller results screen is not required
    by spec §10.2's structure but the route needs SOMEWHERE to land)
Implement features/game/game-board/, wiring child components (11.1–11.4) to game.store and the SignalR
service. Confirm green tests, then play one full game manually in two real browser tabs against the whole
backend (chunks 4–9) — this is spec §12's Week 6/7 milestone, now true end-to-end including the UI, and
the point at which you should do the real-device drag-drop test spec §10.4/§14 calls out explicitly.

This closes chunk 11. The MVP — everything in spec §13's "never cut" and "promoted to must-have" lists —
is now feature-complete on both ends.
```

### Chunk 12 — Deployment & CI hardening · DONE (4/4)

**Step 12.1 · DONE** `[sonnet]` · commit `0f05f81`

```text
Step 12.1 — CI correctness re-check.
Chunk 0 step 1 already fixed the paths in .github/workflows/ci.yml. This step verifies it under real
load: push a branch with all of chunks 1–11's changes and confirm the backend job (restore/build/test
against backend/Cronotune.slnx) and frontend job (npm ci/lint/test/build in frontend/client) both go
green in GitHub Actions, not just locally. Fix anything that only breaks in CI (common culprits: the
integration tests from chunk 2/7 needing the backend job's Postgres service container and
ConnectionStrings__Default env, added in step 2.1 — confirm they actually run there; and
the frontend job's ChromeHeadless flag, which may not apply to Vitest's default test runner — check
`npm run test -- --if-present` actually maps to a real Vitest CLI invocation and fix the script in
frontend/client/package.json if the flags are stale from an older Karma-based scaffold).
```

**Step 12.2 · DONE** `[sonnet]`

Result: both images build and run locally. Two API-image bugs found and fixed: the runtime image has no
`adduser` (now `USER $APP_UID`), and with no `.dockerignore` in the `backend/` context `COPY . .` overwrote
the restored `obj/` with the host's (per-context `.dockerignore` files replace the unused root one). Checked
against the dev Postgres: `GET /api/decks` with a guest token → 200, three decks; without a token → 401. Client:
`/` and `/game/ABC123` return the same index.html, a missing `.js` 404s, `try_files` is in the container's nginx conf.
CI builds images only on `v*` tags, so these Dockerfiles aren't exercised on PRs (a build-only job is a 12.1 option).

```text
Step 12.2 — Production image builds.
Verify (don't just trust chunk 0) that `docker build -f backend/src/Cronotune.Api/Dockerfile backend`
produces a working image: run it locally against the dev container's Postgres network (or a throwaway
container) and confirm `GET /api/decks` (with a valid token) responds. Do the same for
`docker build -f frontend/client/Dockerfile frontend/client` — run the resulting nginx image and confirm
it serves index.html and that refreshing on a deep route like /game/ABC123 doesn't 404 (this is exactly
what frontend/client's nginx.conf's try_files rule is for — confirm it's actually being used, i.e. that
step 0's file-move landed it where the Dockerfile's COPY expects it).
```

**Step 12.3 · DONE** `[sonnet]`

Result: `docs/deployment.md` records the Websockets Support toggle, the read-timeout override, and the Network-tab
check, including what silent long-polling looks like. Written from the repo and from nginx/SignalR behaviour; not
yet verified against the live NPM instance. It also flags that the production client has no `/api` or `/hubs`
proxy, so the API needs its own proxy host and `apiBase` must be set (step 12.4).

```text
Step 12.3 — Nginx Proxy Manager / WebSocket configuration notes.
Read spec.md §11.2 in full — this is flagged as "the gotcha that will cost you an evening." Since this
step is infrastructure configuration on your actual VPS/NPM instance, not code, the deliverable is a
short doc (add a section to docs/, e.g. docs/deployment.md) recording: enable "Websockets Support" on the
API proxy host, raise the proxy read timeout above the idle time between rounds, and the exact browser
Network-tab check (connection type shows "websocket", not "xhr") to verify it's actually working — with a
note on what it looks like when it's silently falling back to long-polling, so future-you recognizes the
failure mode fast.
```

**Step 12.4 · DONE** `[sonnet]`

Result: `Cors__AllowedOrigins` is read eagerly (`Cronotune.Api/CorsOrigins.cs`): comma-separated exact origins, a
trailing slash dropped, and a wildcard or a value with a path stops the host at startup in every environment.
`Deployment/CorsTests` covers allowed and refused origins on REST and the hub's negotiate, and asserts the Production
settings configure no wildcard. Going further than the prompt, so the compose file runs the app unaided (ADR-0009):
the client's nginx proxies `/api` and `/hubs` (one origin, one NPM proxy host, `apiBase` stays `''`); the API migrates
at startup behind `Database__MigrateOnStartup` (`Deployment/MigrateOnStartupTests`) and its healthcheck waits for
that; a `cronotune-seeder` image (built by CI) seeds the three committed decks with `docker compose run --rm seeder`;
`.env.example` lists every variable; `deploy.sh` records the tag in the server's `.env`. Checked locally with
`docker-compose.local.yml`: the stack starts from an empty volume, the seeder makes the same three active decks as
dev, and a scripted two-guest game through `localhost:8080` connects over WebSockets, starts, and streams a preview.

```text
Step 12.4 — Environment and CORS wiring.
Read spec.md §11.3's config table. Confirm every value it lists (ConnectionStrings__Default, Spotify
client id/secret for the seeder only, Jwt__Key/Issuer, Cors__AllowedOrigins) is read from configuration/
environment in the relevant places from earlier chunks (Program.cs, chunk 3's seeder) and NONE of them
are hardcoded or committed. Write an integration test (if one doesn't already exist from chunk 4) that
CORS rejects a request from an origin not in Cors__AllowedOrigins, and — important per spec's explicit
warning — that a wildcard origin is never configured in the Production environment's settings (a config
assertion test, not just a code review note). Update docker-compose.prod.yml / a .env.example file with
every required variable name (no real values) so deployment doesn't rely on tribal knowledge.

This closes chunk 12 — spec §12's Week 11 milestone, "live at a public URL."
```

### Chunk 13 — Stats, history, admin (post-MVP; cut per spec §13 if behind schedule) · not started (0/4)

**Step 13.1 · NEXT UP** `[sonnet]`

```text
Step 13.1 — Stats and history endpoints.
Read spec.md §6's Me section and §3.3 (stats written for registered players only, discarded for guests —
already true as of chunk 7 step 7.4; this step just exposes what's already being written).
Write integration tests FIRST: GET /api/me/stats returns the caller's user_stats for a registered user
and 403 for a guest (per spec, exactly); GET /api/me/history?page= returns paged final standings only
(never per-round detail, consistent with ADR-0001) for the caller's past games.
Implement Cronotune.Api/Controllers/MeController.cs against the repositories from chunk 2. Confirm green
tests.
```

**Step 13.2 · to do** `[sonnet]`

```text
Step 13.2 — Admin track verification endpoints.
Read spec.md §6's Admin section and §3's Admin actor definition (registered user with Admin role).
Write integration tests FIRST: GET /api/admin/tracks?unverified=true is 403 for non-admins, and for
admins returns the paged unverified-tracks query from chunk 2 step 2.5's ITrackRepository; PUT
/api/admin/tracks/{id} updates releaseYear/yearVerified (and re-checks whether the owning deck now clears
the activation threshold from chunk 1 step 1.3); POST /api/admin/decks/{id}/rebuild re-evaluates a deck's
is_active flag.
ITrackRepository.GetUnverifiedAsync(offset, limit) (step 2.5) throws on a negative offset or a limit below 1
and sets no maximum: validate the query parameters and cap the page size in the endpoint.
An admin's year edit or confirmation must set year_source = Manual (and year_verified = true): the seeder's
re-seed only preserves Manual years (step 3.4), so any other edit would be overwritten on the next seed.
The rebuild must count playable tracks only, as seed does.
Implement Cronotune.Api/Controllers/AdminController.cs with an Admin-role policy. Confirm green tests.
```

**Step 13.3 · to do** `[sonnet]`

```text
Step 13.3 — Profile screen (frontend).
Read spec.md §10.2's profile entry and §10.3's isRegistered guard.
Write component tests FIRST for features/profile/: renders stats and paged history from the endpoints in
13.1 (mock HttpClient), and the route is unreachable (guard redirects) for a guest identity.
Implement. Confirm green tests.
```

**Step 13.4 · to do** `[sonnet]`

```text
Step 13.4 — Admin screen (frontend).
Read spec.md §10.2's admin entry and §10.3's isAdmin guard.
Write component tests FIRST for features/admin/: renders the unverified-tracks queue from 13.2, an edit
action calls the PUT endpoint, and the route is unreachable for non-admins.
Implement. Confirm green tests.

This closes chunk 13 and the plan. At this point every endpoint, event, and screen named in spec.md
exists and is tested; what remains is spec §12's Week 12 (memoria, defense rehearsal, playtesting) and
spec §14's remaining open items (the rulebook re-check, and the San Valero rubric check), neither of
which is code.
```
