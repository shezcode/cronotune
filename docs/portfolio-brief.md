# Cronotune — portfolio writing brief

Purpose: give a writing agent the product context and technical evidence needed to present this project to recruiters and hiring managers. This is source material for portfolio copy, not the final copy itself.

Prepared from the repository on 9 November 2026, at commit `1bd86b8`. Features and limitations below reflect inspected code and configuration; this preparation did not run the app, execute tests, or verify the live deployment.

## Instructions for the writing agent

Write for a reader who first wants to understand the product, then what its engineering demonstrates. Lead with the experience, select two or three substantial technical challenges, and explain the decisions and their consequences in plain language. Use the evidence below to replace generic claims such as “robust,” “scalable,” or “full-stack” with concrete examples.

Produce a short project-card description, a longer portfolio case study, and three concise CV bullets. Adapt the emphasis to the owner's target role. Keep implementation facts separate from personal contribution: the repository demonstrates what exists, but the owner must confirm their role, collaborators, and use of AI assistance before first-person authorship claims are published.

The brief is self-contained. Repository paths are provided for a writer with code access who wants to verify or expand a point. Ask the owner only for missing personal context and publication details listed at the end.

## What the app does

Cronotune is a browser-based, real-time multiplayer music-timeline party game. Players listen to a short music preview and try to place the mystery track in the correct chronological gap in their own timeline. Correct placements earn cards; the goal is to reach the room's target number of cards. Naming the title and artist correctly earns a game token that can be spent to skip a track.

A host creates a room, invites friends with a room code or link, chooses the settings, and starts the game. Players can join as guests without registering, or use an account. Everyone watches the active player's timeline as the game progresses. The title, artist, and release year are revealed when the round resolves.

The game supports groups playing remotely on separate devices and people gathered in one room. The host chooses whether every device plays the preview or only the active player's device does, avoiding several phones playing the same audio together. Each player also controls their own volume.

The product combines music recognition with chronological reasoning. Its correctness depends on both fair multiplayer rules and trustworthy release dates: dating a classic track by a recent remaster would undermine the game.

## Implemented experience

- Guest entry, account registration and login, and retained guest identity for reclaiming a seat after a refresh.
- Room creation and joining, invitations, lobby readiness, and host-controlled deck, turn-duration, target-card, and audio settings.
- Timed turns, chronological placements, title-and-artist guesses, token-based skips, track reveals, and final standings.
- A timeline that supports drag and drop as well as selecting a gap and confirming it, including touch interaction.
- Host pause and resume, reconnect grace periods, host transfer, and returning a finished room to the lobby for another game.
- English and Spanish interface builds, with a language picker.
- A custom visual system with reusable UI primitives, CSS design tokens, strong borders, bright accents, and poster-style typography.
- Catalogue tooling that imports and matches tracks, gathers release-date evidence, evaluates verification rules, applies manual corrections, and seeds PostgreSQL.

The current seed script includes three curated Edition decks: Cronotune Español, Cronotune US, and Cronotune Platinum. Region-based Mix decks combine playable tracks without duplicates. Offered decks require at least 200 playable tracks. These are configuration and catalogue facts, not verified counts from the deployed database.

Evidence: `frontend/client/src/app/features/`, `frontend/client/src/app/app.routes.ts`, `frontend/client/angular.json`, `backend/src/Cronotune.Api/Hubs/GameHub.cs`, `backend/src/Cronotune.Application/Game/`, and `backend/src/Cronotune.Tools/seed-catalogue.sh`.

## Engineering stories worth highlighting

### 1. Keeping a multiplayer game consistent

**Problem:** placements, deadlines, disconnects, and reconnects can arrive while the same room is changing. A client must not decide its own outcome or overwrite another action.

**Approach:** the server owns the live game state. A room registry serializes operations within each room using a semaphore, and an explicit round state machine governs transitions. SignalR carries live events and snapshots to clients; REST handles operations such as authentication and room entry. Server deadlines govern turn progression rather than trusting a browser timer.

Reconnect behavior is part of the model: a durable guest or account identity can reclaim a seat while the live process and grace window permit it. Intentional leaving, temporary disconnection, an empty game, and a host pause have distinct rules.

**What this demonstrates:** concurrency reasoning, explicit state modeling, server authority, and designing behavior for interrupted connections.

**Tradeoff:** live state stays in one server process. Restarting it loses games in progress. Horizontal scaling and crash recovery would require additional coordination and storage. This is a documented choice for short party sessions, not evidence of distributed scale.

Evidence: `backend/src/Cronotune.Application/Game/GameSessionRegistry.cs`, `GameSession.cs`, `RoundStateMachine.cs`, `GameCoordinator.cs`; `backend/src/Cronotune.Api/BackgroundServices/DeadlineScannerService.cs`; `frontend/client/src/app/state/game.store.ts`; ADR-0001.

### 2. Playing audio without giving away the answer

**Problem:** hiding a title on screen is insufficient if the browser receives an identifying preview URL or metadata that a player can inspect.

**Approach:** the server resolves and downloads a Deezer preview, then serves audio through a short-lived, opaque, room-scoped token. Clients receive the track's identity only when the round resolves. Preview bytes are cached temporarily in memory, with a size limit, shared downloads, and prefetching. Replays and multiple listeners can reuse the bytes. External requests have a bounded budget and circuit-breaker protection.

Spotify supplies catalogue metadata offline; players do not need to connect a Spotify account to play. Deezer supplies runtime previews.

**What this demonstrates:** threat modeling, designing API payloads around information boundaries, external-service integration, and controlling repeated upstream work.

**Boundary:** this addresses answer leakage through application data and network inspection. It cannot prevent players from recognizing audio with another tool. Audio availability still depends on Deezer; the project does not provide full-track streaming or permanent audio storage.

Evidence: `backend/src/Cronotune.Api/Controllers/AudioController.cs`; `backend/src/Cronotune.Infrastructure/ExternalServices/`; ADR-0002.

### 3. Making release dates trustworthy enough for gameplay

**Problem:** streaming services often report the date of a compilation or remaster. A technically valid API response can therefore give the game a wrong answer.

**Approach:** an offline C# pipeline matches catalogue entries across providers and gathers year evidence from Spotify, Deezer, MusicBrainz, and Wikidata. Verification requires agreement within a year from two sources, including MusicBrainz or Wikidata, with an earlier conflicting source preventing automatic verification. Manual corrections take precedence. Tracks with uncertain years remain in the catalogue but are excluded from gameplay until verified.

The tools separate provider lookups from evaluating the verification policy, so the rule can be adjusted against saved evidence without repeating all external requests. Region Mix decks grow from imported editions and deduplicate overlapping tracks.

**What this demonstrates:** data-quality engineering, entity matching, provenance, reproducible tooling, and refining a policy after examining real failures.

**Evidence with context:** ADR-0008 records a reduction from 274 tracks awaiting review under the previous policy to 93 under the four-source vote. Those are historical measurements on the then-current catalogue. Its small reviewed and sampled datasets are not a general accuracy benchmark or current production metric.

Evidence: `backend/src/Cronotune.Tools/Commands/`, `Matching/`, `MusicBrainz/`, and `Wikidata/`; `backend/src/Cronotune.Domain/Rules/YearCorrectionPolicy.cs`; ADR-0008 and ADR-0011. Earlier year-policy ADRs are superseded.

### 4. Treating authentication and persistence as more than happy paths

**Approach:** ASP.NET Core Identity handles account passwords and lockout. JWTs identify users and guests. Registered sessions use hashed refresh tokens with rotation, reuse detection, and family revocation. Database locking makes rotation and replay handling atomic within a session family. Authentication endpoints have rate limits.

PostgreSQL stores the catalogue, accounts, session records, final standings, and registered-user statistics. Result persistence is designed to avoid duplicate counting; atomic increments preserve statistics when one identity finishes different rooms concurrently. The database does not reconstruct live timelines or turns.

**What this demonstrates:** session lifecycle design, relational transactions, idempotency, and reasoning about concurrent writes.

Evidence: `backend/src/Cronotune.Api/Controllers/AuthController.cs`; `backend/src/Cronotune.Infrastructure/Identity/RefreshTokenStore.cs`; `backend/src/Cronotune.Infrastructure/Persistence/Repositories/GameResultRepository.cs`.

### 5. Carrying the product through UI, tests, and deployment

**Approach:** Angular standalone components and signals support the interface and game store. Angular CDK supplies interaction primitives while the project owns its visual components. English and Spanish are built with Angular localization. Semantic buttons, placement alternatives, labels, and contrast checks provide concrete accessibility work to discuss; formal accessibility conformance has not been established by this brief.

The backend separates domain rules, application coordination, infrastructure, and API delivery. Tests cover domain logic, catalogue tools, authentication, persistence, audio, and real SignalR interactions. Database integration fixtures use isolated, disposable databases on real PostgreSQL. Frontend tests use Vitest and jsdom.

GitHub Actions builds and tests the application, checks container builds on relevant PRs, and publishes three images on release tags: API, frontend, and seeder. Docker Compose and nginx provide a VPS deployment path with same-origin API and WebSocket proxying. Deployment is script-driven; CI does not automatically deploy to the VPS.

Development inspectors deliberately reveal hidden state to aid play-testing. Server startup guards and frontend build replacement keep those tools confined to Development, with backend tests and a CI production-bundle check protecting the boundary.

**What this demonstrates:** frontend ownership, testing across boundaries, release engineering, and safe developer tooling.

Evidence: `frontend/client/src/app/shared/ui/`, `frontend/client/src/app/dev/`, `backend/tests/`, `.github/workflows/ci.yml`, `docker-compose.prod.yml`, `deploy/`, `docs/deployment.md`, ADR-0003, ADR-0007, ADR-0009, and ADR-0010.

## Technology reference

| Area | Technologies |
|---|---|
| Frontend | Angular 22, TypeScript 6, signals, RxJS, Angular CDK, native CSS custom properties, Angular localization |
| Backend | C#, .NET 10, ASP.NET Core, SignalR, ASP.NET Core Identity, JWT authentication |
| Data | PostgreSQL 16, Entity Framework Core, schema migrations |
| External integrations | Spotify offline curation with OAuth PKCE, Deezer previews, MusicBrainz, Wikidata |
| Tests | xUnit, real PostgreSQL integration fixtures, SignalR hub integration tests, Vitest, jsdom |
| Delivery | Docker, Docker Compose, nginx, GitHub Actions, GitHub Container Registry, VPS deployment scripts |

## Scope boundaries for published copy

- The profile page currently displays a placeholder for stats and match history. Backend result/stat persistence exists; a finished history dashboard does not.
- Chat appears in the domain documentation, but no chat implementation was found in the inspected backend or frontend. Present it as planned until verified in code.
- Admin concepts and catalogue review tooling exist; a complete browser-based administration interface was not established.
- Test files and CI configuration establish testing scope. Use exact passing-test totals, coverage percentages, latency figures, and reliability claims only with fresh measurements.
- Public availability, active users, concurrent-player capacity, uptime, and business impact require separate evidence. A deployment runbook alone does not establish them.
- The game uses third-party preview audio and music metadata. Describe the integration factually; avoid implying provider partnership, ownership of music, or independently verified licensing compliance.

## Suggested portfolio framing

The strongest through-line is building a social game whose fairness depends on state consistency, controlled information disclosure, and reliable source data. The frontend, backend, catalogue tools, and deployment support that same product goal.

For full-stack roles, connect the player's timeline interaction to server validation, real-time updates, and persisted results. For backend roles, emphasize concurrency, state transitions, token rotation, and data verification. For frontend roles, emphasize the custom interface, reactive state, reconnect handling, touch interaction, and localization.

A useful demonstration sequence is: enter as a guest, create a room, join from another device, play a turn, reveal the track, and refresh a device to reclaim its seat. Use a separate Development demonstration if showing the inspector; it is not a public gameplay feature.

## Owner details needed before publication

- Confirm personal responsibilities, collaborators, and how development tools or AI assistance were used. Choose first-person wording that matches that contribution.
- Supply the public demo URL, repository URL, screenshots or a short recording, and target job roles.
- Confirm whether to mention the academic/final-degree-project context, plus the actual project timeline.
- Add any measured usage or performance results, with dates and measurement methods, if available.
- Choose one personally meaningful challenge or decision from the stories above and explain what was learned. This gives the case study a voice the repository alone cannot supply.

The finished copy should leave a reader able to explain the game, name two concrete engineering challenges, and understand the owner's contribution without inferring unverified scale or unfinished features.
