# Frontend Plan — parallel track

> Companion to `docs/prompt_plan.md`. Another agent is building the backend (chunks 3–9) at the same
> time. This file lets the frontend (chunks 10–11) start now, without waiting for a real API. It sets the
> order, adds three steps the prompt plan doesn't have (F0–F2), and amends existing prompts. The prompts
> themselves stay in `prompt_plan.md` §4: run each one as written, plus its amendments below.

## How the parallel track works

The REST and SignalR **contract** in `spec.md` §6 and §7 is frozen, so the frontend codes against the
contract, not against a running server. Everything below the contract is replaced by a **fake**: mocked
`HttpClient` and a fake hub connection in Vitest, and a dev-only fake backend (step F2) so the app can be
clicked through in a browser and on a phone. Talking to the real backend waits for **integration
gates** (the end of this file), each opened by a finished backend chunk.

Ground rules for working alongside the backend agent:

- Work in a git worktree on branch `frontend`. The backend agent commits to `main` in the main checkout,
  so a shared working tree would mix their changes with yours.
- Touch only `frontend/client/` and this file. Leave `docs/prompt_plan.md` alone: the backend agent
  updates it every step, and edits from both sides would conflict. Track progress in the checklist below.
  The `prompt_plan.md` checklist gets ticked when `frontend` merges.
- Where the contract doesn't settle a detail, pick the default from **Contract gaps** below, write it in
  `contract.ts` with a `// PROVISIONAL:` comment, and keep going. Each gate reconciles them.
- Each step is built test-first, like the backend: Vitest red, then green, then refactor. A step is done
  when its tests pass, `npm test -- --watch=false` and `npm run build` are green in `frontend/client`, and
  the work is committed on `frontend`.

## Checklist

- [x] F0 SPA baseline
- [x] F1 Contract module
- [x] 10.1 Auth service, token storage, HTTP interceptor
- [x] 10.2 SignalR service
- [x] 10.3 game.store
- [x] F2 Fake backend
- [x] 10.4 Home feature
- [x] 10.5 Lobby feature
- [x] 11.1 Timeline component
- [x] 11.2 Audio player component
- [x] 11.3 Guess panel
- [x] 11.4 Reveal component
- [x] 11.5 Game board orchestrator
- [x] Gate A
- [x] Gate B
- [x] Gate C
- [x] Gate D

(Each gate opens when its backend chunks land. All four have; the parallel track is closed, see "Integration gates".)

Not on this track: login/registration (cut-list item 4, spec §13) and the profile and admin screens
(13.3, 13.4), whose response shapes the spec doesn't define. Build them after the backend endpoints exist.

## Steps

### F0 — SPA baseline (new)

The scaffold was generated with SSR (`outputMode: "server"`, a prerender-everything server route,
`server.ts`, Express). The production image doesn't use any of it: `frontend/client/Dockerfile` copies
`dist/cronotune-client/browser` into plain nginx. SSR also gets in the way: `localStorage`, SignalR and
`<audio>` don't exist on the server, and `/lobby/:roomCode` can't be prerendered without a parameter
list. Make the client a pure single-page app:

- Remove SSR: `server.ts`, `main.server.ts`, `app.config.server.ts`, `app.routes.server.ts`, the
  `server`/`ssr`/`outputMode` build options, `provideClientHydration()`, the `serve:ssr` script, and the
  `@angular/ssr`, `@angular/platform-server`, `express` and `@types/express` packages.
- Replace the placeholder `app.html` with a shell holding `<router-outlet />`, and update `app.spec.ts`.
- Add `provideHttpClient(withInterceptors([]))`; 10.1 adds its interceptor to that list.
- Add an `API_BASE` injection token holding the API origin (spec §10.5's sketch calls it
  `environment.apiBase`). In development it is `''`, and `proxy.conf.json` forwards `/api` and `/hubs`
  (with `ws: true`) to `http://localhost:5080`, the API port forwarded by `.devcontainer/devcontainer.json`.
  Production gets the real origin through a build-time file replacement; step 12.4 sets the value.

Done when `npm run build` writes `dist/cronotune-client/browser/index.html` (the path the Dockerfile copies),
no SSR file or package remains, and `npm start` serves the empty shell.

### F1 — Contract module (new)

Write `src/app/core/api/contract.ts`: one TypeScript type per request and response in spec §6's Auth,
Decks and Rooms sections, one per payload in §7.1 and §7.2, and string constants for every hub method and
event name. This file is the frontend's **single source of truth** for the wire: services, store, fake
and tests all import from it, so a gate's reconciliation is a one-file edit.

Done when every row of §6 Auth/Decks/Rooms and every row of §7.1 and §7.2 has a type, and every entry
under **Contract gaps** that the file touches carries a `// PROVISIONAL:` comment. There's no behaviour
to test; the compiler and the next steps check it.

### 10.1 — Auth service, token storage, HTTP interceptor

Run the prompt as written, with these amendments:

- Guests only. Persist `{ token, playerId, displayName }` together, since `playerId` is how the store
  recognises "me" in events.
- On restore, decode the JWT's `exp` and discard an expired token (guest tokens last 12 h, spec §3.1), so
  the next action bootstraps a fresh guest instead of failing with 401.
- The interceptor attaches the header only to requests under `API_BASE`.

### 10.2 — SignalR service

Run the prompt as written, with these amendments:

- Put a **seam** in front of `@microsoft/signalr`: an injectable factory that returns the connection. Tests
  and the F2 fake provide their own connection through it, which is simpler than module-mocking the
  library.
- Expose the §7.1 client→server methods as typed `invoke` wrappers too (`joinRoom`, `setReady`,
  `submitPlacement`, …), so nothing outside the service names a hub method.
- The hub URL is `${API_BASE}/hubs/game`; `accessTokenFactory` reads the token from 10.1.
- After an automatic reconnect, call `JoinRoom` again for the current room: that is how a seat is
  reclaimed and how the `GameState` snapshot is triggered (spec §7.6).

### 10.3 — game.store

Run the prompt as written, with these amendments:

- `myTimeline` comes from `GameStarted.startingCards`, `TimelineChanged` and `GameState`, never from
  `RoundResolved`, which carries no cards. (The prompt's last bullet says otherwise; the §7.2 payloads win.)
- Handle every §7.2 event, not just the four the prompt tests. `GameState` replaces the whole projection;
  `TimelineChanged` replaces one player's timeline. The server wins every disagreement (spec §7.4).
- The store never computes correctness or the winner. Expose derived signals the components need:
  `isMyTurn`, `phase` (lobby, awaiting placement, placement locked, revealed, ended), `amHost`,
  `skippedThisTurn`, `lastReveal`.

### F2 — Fake backend (new)

A dev-only fake so the app runs end-to-end in a browser before the backend exists, and so the real-device
drag-drop test (spec §10.4, §14) happens now rather than in week 8.

- Lives in `src/app/dev/fake-backend/`: an HTTP interceptor answering the §6 Auth, Decks and Rooms
  endpoints, and a fake connection plugged in through 10.2's seam that replays the §7.2 events.
- Enabled only by a `fake` build configuration (`ng serve --configuration fake`) via a file replacement,
  so nothing from `dev/` ends up in a production bundle.
- One room, the local player plus one bot opponent, a fixed list of about 15 tracks with years, the
  default target of 10 cards, and the real timings (45 s placement, 5 s between rounds). A placement is
  correct when the year falls inside the interval; that is all the rules logic it needs.
- Audio is out of scope: `AudioReady` sends a token, the stream 404s, and the player must cope.
- Keep it honest to the contract: types from `contract.ts`, and no track identity in any event before
  `RoundResolved`.

Done when one Vitest test drives a whole fake game through the store to `GameEnded`, and
`ng serve --configuration fake` shows the empty shell with no errors (screens arrive in the next steps).

### 10.4 — Home feature

Run the prompt as written, with these amendments:

- `POST /api/rooms` sends only `targetCards: 10`: the room starts on the default deck and the host picks
  the deck in the lobby (`SetDeck`), as §10.2 has it. (The deck picker first lived here, while `deckId` was
  required.)
- `POST /api/rooms` returns no `playerId`, so the creator then joins with `POST /api/rooms/{code}/join`
  like everyone else.
- The manual click-through against the real backend moves to Gate A. Click through against F2 instead.

### 10.5 — Lobby feature

Run the prompt as written, with these amendments:

- `hasSession` passes when 10.1 holds a token; otherwise it redirects to `/`. The lobby always calls
  `JoinRoom` on init, which is idempotent, so a page refresh rebuilds the lobby from the server.
- Put spec §10.5's "tap to start" audio gate here, so the browser has seen a gesture before round one.
- Ready state and the host are both contract gaps; use the defaults below.
- The two-tab check moves to Gate B. Check against F2 now.

### 11.1 — Timeline component

Run the prompt as written, with these amendments:

- Mirror `Timeline.PlacementIntervals()` in `backend/src/Cronotune.Domain/Entities/Timeline.cs` exactly:
  N cards give N+1 zones, one per gap, including a `{ 1990, 1990 }` zone between two 1990 cards. Any
  other zone set produces claims the server rejects as illegal.
- Once it renders under F2, run the real-device check: `npm start -- --configuration fake`, open it from a
  phone on the same network, and try both drag and tap-to-select. Record the result in the commit message.

### 11.2 — Audio player component

Run the prompt as written; build the URL from `API_BASE` instead of `environment.apiBase`. A failed load
(F2's 404, an expired token) shows a quiet "audio unavailable" state and leaves the round playable.

### 11.3 — Guess panel

Run the prompt as written, plus the skip action, which no other step covers: a "skip" button calling
`UseSkipToken`, enabled only when `isMyTurn`, tokens ≥ 1, `!skippedThisTurn` and before placement (spec
§2.3, §7.1).

### 11.4 — Reveal component

Run the prompt as written.

### 11.5 — Game board orchestrator

Run the prompt as written, with these amendments:

- The `/game/:roomCode` guard is `hasSession` only. A refreshed tab has an empty store, so the board calls
  `JoinRoom` on init and rebuilds from `GameState`; a `gameInProgress` guard would bounce it to home.
- Add the countdown (`shared/`, driven by `TurnStarted.deadlineUtc`, spec §2.4) and show `GameError`
  messages to the player, e.g. in a snackbar. No earlier step builds either.
- The full manual game moves to Gate C; play one against F2 now.

## Contract gaps

The spec leaves these open. Use the default, mark it `// PROVISIONAL:` in `contract.ts`, and settle it at
the gate shown, against the backend's C# DTOs and hub.

| Gap | Default | Settled at |
|---|---|---|
| Shape of a player in `players[]` (join response, `GameStarted`, `GameState`, lobby state) | `{ playerId, displayName, turnOrder, isConnected, isReady }` | A → **settled:** the default is exact. A REST-joined seat has `isConnected: false` until its owner attaches over the hub; the creator's seat starts `isReady: true` |
| Lobby state from `GET /api/rooms/{code}` | `{ roomCode, sessionId, status, deck: { id, name, region }, targetCards, players[] }` | A → **settled:** the default plus `hostPlayerId: Guid?`. 404 for an unknown or malformed code. Readable without a seat; the client still re-joins over REST on refresh, since only the join response says which seat is mine |
| Enum values on the wire (`region`, `status`, `outcome`) | strings: `"EN"`, `"Lobby"`, `"Correct"` / `"Incorrect"` | A → **settled:** strings as defaulted. `region` `EN`/`ES`; `status` `Lobby`/`InProgress`/`Finished`/`Abandoned`; `outcome` `Correct`/`Incorrect` (`Illegal` is rejected with `GameError` and never resolves a round). JSON is camelCase, Guids are strings |
| Hub method arguments | one object per call, as §7.1's payload column shows: `invoke('JoinRoom', { roomCode })` | B → **settled:** the default is exact. `JoinRoom(JoinRoomRequest)`, `SetReady`, `SubmitGuess`, `SubmitPlacement` each take one camelCase object; `LeaveRoom`, `StartGame`, `UseSkipToken` take none. A positional argument makes the server throw "an error on the server" |
| Ready-state broadcast (§7.2 names none; prompt 6.2 leaves it to the backend) | a `PlayerReadyChanged { playerId, ready }` event (adopted by the backend, now in spec §7.2) | B → **settled:** the default is exact, sent to the whole room (sender included). The host is ready from seating, so the host's `SetReady` is a silent no-op with no event; the lobby hides the host's ready toggle |
| Two live connections for one seat (two tabs, or a stale socket) | the newer `JoinRoom` wins; the old connection receives `GameError` code `SeatTakenOver` and must not reconnect on its own | B → **settled:** the newer `JoinRoom` wins as defaulted (lobby and game). The old connection gets `GameError { code: "SeatTakenOver" }`, leaves the room group (no more room events) and stays **open**; its later calls get the same error. The newer connection gets `PlayerJoined` in the lobby, or `GameState` in a game. `SignalrService` stops the old socket and forgets the room on that code |
| Who the host is (no event names one; prompt 9.4 adds a transfer broadcast) | the connected player with the lowest `turnOrder`, derived in the store (spec §7.6's rule). **Backend decision (grill, chunk 5–6):** the server sends an explicit `hostPlayerId: PlayerId \| null` on the join response, the lobby state, `GameStarted` and `GameState`, and step 9.4 adds `HostChanged { playerId }`. At Gate A, replace the derivation with that field | A (field), D (`HostChanged`) → **field settled at A:** the store holds `hostPlayerId` from `applyJoin` / `GameStarted` / `GameState`. **`HostChanged` settled at D:** `{ playerId: Guid? }` as typed, now in `HubEvent` and the store, which sets the host from it. It follows a host's `PlayerLeft` or disconnect in the same batch, and a kept in-game host's handover when someone attaches; `null` only for a lobby host who left with nobody connected. The old host does not get the role back on return (seen live: no second event, and the snapshot names the new host) |
| Card shape (`startingCards[]`, `TimelineChanged.cards[]`, `GameState.timelines[]`) | `{ title, artist, releaseYear }`; `startingCards` as `{ playerId, card }[]` | B → **settled:** the default is exact, in all four places; `turnOrder` is `PlayerId[]`, `timelines` is `{ playerId, cards }[]`, and open placement ends are JSON `null` in `SubmitPlacement` and `PlacementLocked` |
| `GameState.tokens` | `{ playerId, tokens }[]` | D (seen at A) → **settled early at B** (the store threw on the real snapshot): `tokens` is an object keyed by seat id, `{ "<id>": 0 }`, and `currentRound` is `null` between turns and before the first turn (the store keeps no round and phase `revealed`) |
| `GameError.code` values | free strings; show `message` to the player and branch on no codes | C → **settled:** 15 fixed codes, now `GameErrorCode` in `contract.ts`: `SkipNotAllowed`, `PlacementNotAllowed`, `InvalidPlacement`, `InvalidGuess`, `GuessNotAllowed`, `GuessAlreadySubmitted`, `NotYourTurn`, `NotHost`, `NotEnoughPlayers`, `PlayersNotReady`, `NoSuchSeat`, `GameAlreadyStarted`, `SeatTakenOver`, `StartFailed`, `DeckTooSmall`. Sent to the calling connection only (the takeover notice to the evicted one). The client still shows `message` and branches only on `SeatTakenOver`. `RoomFull` is a REST 409, never a hub code |
| Session abandoned (prompt 9.2 leaves the event to the backend) | handle a `GameEnded` with `winnerId: null`; add an event at Gate D if the backend defines one | D → **settled:** read at C and seen live at D. After the 2-minute grace the server sends `PlayerLeft` for each removed seat and then `GameEnded { winnerId: null, finalStandings: [] }` (no separate event), and `GET /api/rooms/{code}` answers `status: "Abandoned"`. The store exposes it as `abandoned` and the results view says the game was abandoned, not that it ended in a tie |
| What a `GameState` snapshot can say: `currentRound` fields, and whether the caller already guessed, skipped or placed (§7.2 lists none of the last three) | `currentRound: { activePlayerId, roundNumber, deadlineUtc }` plus an optional `audioToken`; the client resets its guess and skip memory on a snapshot (provisional store markers) | D → **settled:** exactly those three round fields, **no `roundId`** (dropped from the store's `RoundState`; nothing used it), and `audioToken` is the key with `null` between turns. A placement cannot be pending (a placement locks and resolves in one batch, so a non-null round is always open). A guess and a skip are **not** in the snapshot and the server will not add them; it answers a repeat with `GuessAlreadySubmitted` / `SkipNotAllowed`, which the store reads. See "Found at Gate D" |

### Found at Gate A (beyond the table)

- **Seat id is not the identity id.** `POST /api/auth/guest` returns the identity id; every `playerId` in
  room and hub payloads is a per-room seat id (CONTEXT.md, Player id). The store now takes `myPlayerId`
  from the join response (`applyJoin`), not from `AuthService`. The lobby and board re-join over REST
  (idempotent) when the store has no seat, so a refreshed tab learns its seat, roster and host.
- **Gate D inputs seen on the wire:** `GameEnded.finalStandings[]` is `{ playerId, cards, finalRank }`
  (the contract assumes `cardCount`); `GameState.tokens` is a keyed object (above).
- Smoke-checked against the real API: guest, decks, create (201 + `Location`), join, lobby state, and hub
  `PlayerJoined`, `PlayerReadyChanged`, `GameStarted` and `GameState` with `hostPlayerId`.

### Found at Gate B (beyond the table)

- **Smoke-checked against the real hub** (two guests, throwaway database): every §7.1 method and §7.2
  event name matches the contract exactly (case-sensitive), and every payload field name is camelCase as
  typed. Seen on the wire: `PlayerJoined`, `PlayerConnectionChanged`, `PlayerReadyChanged`,
  `GameStarted`, `TurnStarted`, `PlacementLocked`, `RoundResolved`, `TimelineChanged`, `GameState`,
  `GameError`. Read from the C# but not seen: `PlayerLeft`, `AudioReady` (the smoke deck has no real
  Deezer ids), `TokensChanged`, `GameEnded`, `HostChanged`.
- **`JoinRoom` also emits `PlayerConnectionChanged`** after `PlayerJoined` when the seat was not yet
  connected; in a lobby a repeat `JoinRoom` (a takeover) re-sends `PlayerJoined` to the whole room. The
  store's `upsertPlayer` already tolerates both.
- **Host's ready state.** The real host is ready from seating; the lobby no longer offers the host a
  toggle, and the F2 fake seats the host ready (so its old "needs ready" rejection is gone).
- **Still open for later gates:** `HostChanged` is not in `HubEvent` yet (D). The F2 fake's `GameError`
  codes (`NotReady`, `RoomNotFound`, `InvalidState`, ...) differ from the server's (`PlayersNotReady`,
  `NoSuchSeat`, `GameAlreadyStarted`, ...); nothing branches on them, so align them at C when the
  remaining codes are known.

### Found at Gate C (beyond the table)

- **A skip is reported by `TokensChanged`, then `AudioReady`.** `UseSkipToken` spends a token
  (`TokensChanged { playerId, tokens }`, one fewer), draws a new track and, if its preview resolves, sends
  `AudioReady` with a fresh token. There is no `TurnStarted`, and the `roundId` stays. The store now reads
  the active player's token count dropping mid-turn as the skip (`skippedThisTurn`) and drops the old audio
  token at once, since `AudioReady` is absent when the new track has no preview. The old inference ("a second
  `AudioReady` is a skip") is gone. The skip resets the guess for the new track (the server clears it with
  the track), so a guess can follow a skip.
- **Token award flow.** A guess sends nothing, right or wrong (issue #80: an early `TokensChanged` gave the
  answer away). A correct guess earns its token when the round resolves: `RoundResolved.tokenAwarded` is
  `true` and `TokensChanged` follows it in the same batch, so the skip button's count rises once, at the
  reveal. At the cap of 3 nothing is granted, no `TokensChanged` is sent and `tokenAwarded` is `false`. A
  skip forfeits a correct guess on the skipped track, and a token earned in a turn cannot fund that turn's
  skip. One guess per track (`GuessAlreadySubmitted`) and both `title` and
  `artist` must be non-blank, at most 200 characters, or the hub answers `InvalidGuess`. The guess panel now
  needs both fields (it accepted either), caps the fields at 200 and locks after one guess until a skip.
  The lock is client-side only: a rejected guess leaves it locked for the turn, and a reconnect forgets it
  (Gate D with the `GameState` snapshot).
- **Resolution batch** is `PlacementLocked`, `RoundResolved`, `TimelineChanged` (only when the card is
  awarded), then `GameEnded` if the game is over, all in one publish. `RoundResolved` carries
  `{ roundId, track, outcome, awardedToPlayerId, tokenAwarded }` as typed; `outcome` is only
  `Correct`/`Incorrect`. An illegal interval is `InvalidPlacement` and resolves nothing; so is an inverted one
  (checked before any turn check).
- **Audio.** `AudioReady { audioToken }` follows `TurnStarted` in the same batch, and again after a skip.
  `GET /api/audio/{token}` is `[AllowAnonymous]` by design: an `<audio src>` cannot send a bearer header, so
  the opaque 90 s GUID is the credential. No contract problem, backend untouched. The response is `audio/mpeg`
  streamed through the API with no `Location` header and no upstream header; unknown or expired tokens are
  404, provider failure is 502 (the player's quiet "audio unavailable" state covers both). A track with no
  Deezer id, or a Deezer outage, produces no `AudioReady` at all (a silent but playable round). The
  discarded track's old token stays valid until its 90 s are up; harmless, since only the room holds it.
- **`GameEnded`.** `finalStandings[]` is `{ playerId, cards, finalRank }` (the contract assumed `cardCount`),
  winner first, then most cards, competition ranking (1, 2, 2, 4). `winnerId` is the first seat to reach the
  target, the single leader when the pile runs out, and `null` for a tied lead or an abandoned game
  (`finalStandings: []`). After a placement it directly follows `TimelineChanged`; after a grace expiry
  (abandoned game, empty pile) no `RoundResolved` precedes it. The results view ranks by `finalRank` and
  shows it.
- **F2 fake aligned** to the server: the error codes above, the token granted and announced at the reveal
  (at guess time until #80),
  the skip sequence and its reset, `InvalidGuess`/`GuessAlreadySubmitted`, an inverted interval, ranked
  standings with a tie for the lead giving `winnerId: null`, and `GameEnded` straight after the resolve that
  empties the pile. Not modelled: the abandoned game and a silent (no-`AudioReady`) round.
- **Automated smoke run** (substitute for the two-tab manual check; script kept out of the repo): API on port
  5080 over a throwaway database seeded with 15 real Deezer tracks, two guests playing to `GameEnded` with a
  target of 3 through the SignalR client. It covered a correct guess, a skip, a wrong guess, a duplicate
  guess, an out-of-turn and an illegal placement, a correct and an incorrect placement, and a win. It
  fetched `/api/audio/{token}` with no `Authorization` header: 200, `audio/mpeg`, about 480 KB, byte-identical
  to the Deezer preview, no redirect and no `dzcdn.net`/`deezer` in any header or event. Each in-flight
  track was identified from its audio. Every event on both connections was swept: no title, artist, year,
  `track` key or URL appeared before its `RoundResolved`, and the skipped track never appeared at all
  (spec §9.1). Every event's key set matched `contract.ts` exactly. Not exercised: `GameState` mid-round,
  `HostChanged`, `PlayerLeft` (Gate D).
- **Still open for Gate D:** `HostChanged` and the `GameState` gaps (no `roundId`, and the snapshot cannot say
  whether a guess, skip or placement already happened; the two `PROVISIONAL (Gate D)` markers in the
  store).

### Found at Gate D (beyond the table)

- **A snapshot is for any non-lobby phase and has no phase.** `JoinRoom` answers a seated caller with
  `GameState` whenever the session is not a lobby: mid-turn, between turns, and also after the game ended or
  was abandoned (the session stays in the registry). Order on the wire for a returning seat:
  `PlayerConnectionChanged { isConnected: true }` (if it was marked offline), a `HostChanged` handover if the
  host had kept the role with nobody else connected, then `GameState` to the caller only. The snapshot's
  `currentRound` carries the live deadline, so a countdown resumes where it was, and `audioToken` is the same
  GUID `AudioReady` sent. No track identity appears outside `timelines` (a sweep for every seeded title and
  artist, `track`, `releaseYear` and `dzcdn`; the timelines held only the dealt starting cards).
- **Guess and skip memory.** The snapshot cannot say whether the caller already guessed or skipped, and a
  server change was not warranted: the server stays authoritative and answers a repeat with
  `GuessAlreadySubmitted` or `SkipNotAllowed` (both seen live after a reconnect). The store now owns the
  guess lock (`guessSubmitted`, it moved out of the guess panel): it survives a reconnect inside the same
  tab on the same turn (a snapshot of the same `activePlayerId` and `roundNumber` keeps `skippedThisTurn` and
  `guessSubmitted`; another turn clears them), a refreshed tab learns it from the refusal, and
  `InvalidGuess` reopens it, as does a `SubmitGuess` call that rejects (the socket was down, so the server
  never saw it; the server reports refusals as `GameError`, never by throwing). A rejected
  `SubmitPlacement` likewise re-enables the timeline, and the board shows "Reconnecting…" while SignalR
  retries. `SkipNotAllowed` on my open turn while I hold a token marks the skip as spent.
  Known cost: a refreshed tab shows the guess and skip open until the player tries once.
- **Grace removal.** The scanner removes a seat 120 s after its disconnect (seen at 121 s). `PlayerLeft`
  makes the store drop the player, its timeline, tokens and place in the turn order. If it was the active
  player's seat there is no `RoundResolved`: the server drops the track and starts the next turn after the
  usual pause (the next `TurnStarted` skipped the removed seat), so the store clears the round and the audio
  token and waits. A removed seat cannot come back: REST join answers 409 and a hub `JoinRoom` answers
  `GameError NoSuchSeat`. With fewer than two connected seats left, the same batch ends with `GameEnded
  { winnerId: null, finalStandings: [] }`.
- **A reconnect into a game that already ended.** The snapshot cannot tell (no phase) and the server resends
  no result, so a returning tab would sit on a between-turns board forever. The board now asks `GET
  /api/rooms/{code}` after a snapshot taken between turns with no live reveal behind it; `Finished` or
  `Abandoned` sends the store to `ended` (abandoned: the known result; finished: no standings, the results
  view says they are not available). A snapshot or that lookup never overwrites a result `GameEnded` already
  delivered.
- **Reconnect flow in the client.** SignalR's automatic reconnect (about 2 minutes of retries, matching the
  grace window) re-calls `JoinRoom` for the current room. New: when the retries give up (a phone locked
  through the whole window), the service opens a fresh connection and re-joins when the tab becomes visible
  again, and tries once more at the next visibility change if the server is still unreachable. A deliberate
  disconnect, leaving the room or a `SeatTakenOver` cancels it. A refreshed `/game/:roomCode` tab re-joins
  over REST (idempotent: same seat id, same host) for its seat, then `JoinRoom`, then rebuilds from
  `GameState`; its old socket, if still open, gets `SeatTakenOver`. Not covered: a tab that stays visible
  while the retries give up is not retried on a timer (by then the seat has usually been removed anyway).
- **F2 fake aligned:** `audioToken: null` between turns, `PlayerConnectionChanged` before the snapshot on a
  returning seat, a dropped connection marks the human offline, and `expireGrace(playerId)` plays the
  server's grace expiry in its order (`PlayerLeft`, `HostChanged` when the host went, then the abandoned
  `GameEnded`). It is a test and dev trigger only; the single human plus bot room cannot lose a seat and
  continue, so the "turn dropped" branch is covered by the store tests alone.
- **Automated smoke run** (substitute for the manual check; scripts kept out of the repo): API on port 5080
  over a throwaway database seeded with 15 real tracks (dropped afterwards; the dev database was not
  touched), three guests through the SignalR client. Reconnect scenario, 23 checks: a non-active seat
  dropped and came back with `PlayerConnectionChanged` false then true and a `GameState` matching
  `contract.ts` key for key (same seat id, the live deadline and `audioToken`, three dealt cards, tokens a
  keyed object, no `roundId`, no track identity); a refreshed active player (REST re-join idempotent, stale
  socket got `SeatTakenOver`, a second guess refused `GuessAlreadySubmitted`, a skip with no token
  `SkipNotAllowed`); the host dropped and `HostChanged { playerId }` named the next seat, and the returning
  host did not reclaim it; a snapshot between turns had `currentRound: null` and `audioToken: null`, and the
  next `TurnStarted` still followed. Grace scenarios, 9 checks, run with real 2-minute waits: one seat dropped
  while the others idled (`PlayerLeft` at 121 s while it was that seat's turn, no `RoundResolved`, the next
  `TurnStarted` named a remaining seat, a later snapshot had no trace of it, REST join 409, hub `NoSuchSeat`);
  two seats dropped (both `PlayerLeft`, then `GameEnded { winnerId: null, finalStandings: [] }`, room status
  `Abandoned`). Not exercised: `HostChanged { playerId: null }` (a lobby host leaving with nobody connected)
  and the lobby handover with its `PlayerReadyChanged`.
- **Backend untouched.** No contract bug turned up; every Gate D row was a client-side gap.
- **Outstanding, human-only** (not done here): the phone check (a real phone with its screen locked through
  a turn, rejoining and resyncing), the real-device drag-drop and tap check of 11.1 (spec §10.4, §14), and one
  human click-through of a full game in two browser tabs.

## Integration gates

A gate opens when its backend chunks are DONE in `docs/prompt_plan.md`'s progress table. At each gate,
in order: merge `main` into `frontend`; settle that gate's rows in **Contract gaps** by reading the
backend's controllers, DTOs and hub; update `contract.ts`, the F2 fake and any affected tests; then run
the manual check against the real backend (`npm start` with the API on port 5080).

| Gate | Opens after backend chunks | Manual check |
|---|---|---|
| A | 4, 5 | Create a room and join it by code from home (prompt 10.4's click-through) |
| B | 6 | Two tabs join one lobby, see each other, ready up, and start (prompt 10.5) |
| C | 7, 8 | A full game in two tabs with real audio; the Network tab shows no `dzcdn.net` URL and no track identity before `RoundResolved` (spec §9.1) |
| D | 9 | Refreshing mid-game reclaims the seat; a phone with its screen locked through a turn rejoins and resyncs |

Gate D closes the parallel track. **Closed:** `frontend` was merged into `main` earlier (PR #7, commit
`15cb0b3`), and Gates A to D were then done on `main` directly, one settle commit and one record commit each.
Chunks 10 and 11 are ticked in `docs/prompt_plan.md`. What is left is the human-only manual checks listed
under "Found at Gate D".
