---
name: run-cronotune
description: Build, run, and drive Cronotune (ASP.NET API + Postgres + Angular client). Use when asked to start or run the app, seed decks, play a game end-to-end, take a screenshot of a page, check a UI change in the real app, or run the backend/frontend tests.
---

Cronotune is a multiplayer song-timeline game: a .NET 10 API (`backend/`) with SignalR, Postgres, and an Angular 22
client (`frontend/client/`). Start Postgres → API → `npm start`, then drive the browser with
`.claude/skills/run-cronotune/driver.mjs`, a stdin line driver over Playwright + the installed Chrome. It can run
several isolated players (`as p1`, `as p2`), since a game needs at least 2.

All paths are relative to the repo root.

## Prerequisites

Already on this host: `dotnet` 10 SDK, Node 22 (nvm), Docker, `pg_isready`/`psql`, `jq`, Google Chrome at
`/usr/bin/google-chrome`. The driver needs only `playwright-core`, installed **outside the repo** (no lockfile churn):

```bash
mkdir -p ~/.cache/cronotune-pw && (cd ~/.cache/cronotune-pw && npm i --silent playwright-core)
```

## Start the stack

```bash
mkdir -p /tmp/cronotune-run
# 1. Throwaway Postgres on 5434 (5432 and 5433 are taken by other things on this host).
docker run -d --name cronotune-run-db -e POSTGRES_USER=cronotune -e POSTGRES_PASSWORD=devonly \
  -e POSTGRES_DB=cronotune -p 127.0.0.1:5434:5432 postgres:16-alpine
timeout 30 bash -c 'until pg_isready -h localhost -p 5434 -q; do sleep 1; done'
export ConnectionStrings__Default="Host=localhost;Port=5434;Database=cronotune;Username=cronotune;Password=devonly"

# 2. API on :5080 (the port proxy.conf.json expects), migrating on startup.
(cd backend && dotnet build Cronotune.slnx -v q)
(cd backend && ASPNETCORE_ENVIRONMENT=Development Database__MigrateOnStartup=true ASPNETCORE_URLS=http://localhost:5080 \
  exec dotnet run --no-build --no-launch-profile --project src/Cronotune.Api) > /tmp/cronotune-run/api.log 2>&1 &
timeout 90 bash -c 'until curl -s -o /dev/null http://localhost:5080/; do sleep 1; done'

# 3. Seed the three committed decks (~6 s, idempotent). Without this, "Create room" 404s.
(cd backend && CATALOGUE=src/Cronotune.Tools/catalogue TOOLS="dotnet run --no-build --project src/Cronotune.Tools --" \
  sh src/Cronotune.Tools/seed-catalogue.sh)

# 4. Client: EN on :4200 (proxies /api and /hubs to :5080), ES on :4201 behind :4200/es/.
(cd frontend/client && exec npm start) > /tmp/cronotune-run/client.log 2>&1 &
timeout 180 bash -c 'until curl -sf -o /dev/null http://localhost:4200/en/ && curl -sf -o /dev/null http://localhost:4201/es/; do sleep 2; done'
```

API smoke without a browser (every API route needs a token, even `/api/decks`):

```bash
T=$(curl -s -XPOST localhost:5080/api/auth/guest | jq -r .token)
curl -s localhost:5080/api/decks -H "Authorization: Bearer $T"
curl -s -XPOST localhost:5080/api/rooms -H "Authorization: Bearer $T" -H 'content-type: application/json' -d '{"targetCards":10}'
```

## Drive it (agent path)

Pipe commands to the driver. This is the verified full flow: host creates a room, a second player joins and readies
up, the host starts, and p1 places a card and sees the reveal.

```bash
node .claude/skills/run-cronotune/driver.mjs <<'EOF'
nav /en/play
click text=Create room
wait-url /lobby/
room
as p2
nav /en/play
fill input $ROOM
click text=Join room
wait-url /lobby/
click [data-testid=ready]
as p1
click text=Start game
wait-url /game/
wait-for text=Pick a spot on your timeline
sleep 1000
click [data-testid=zone]
click text=Place card here
wait-for [data-testid=outcome]
eval document.querySelector('[data-testid=outcome]').dataset.outcome
screenshot turn1-reveal
errors
EOF
```

Each line prints `ok <player>> <cmd>` or `ERR <player>> <cmd>: <reason>`. Failed steps don't stop the run, so scan
for `ERR`. Screenshots (full page) go to `/tmp/cronotune-shots/<name>.png`. **Open them with Read and look.**

| command | does |
|---|---|
| `as <name>` | switch to (or create) player `<name>`: separate browser context, so a separate guest. Starts as `p1`. |
| `nav <path>` | go to `BASE_URL` + path (`/` redirects to `/en/`) |
| `click <sel>` / `fill <sel> <text>` / `press <key>` | Playwright locator: CSS or `text=...` |
| `wait-for <sel>` / `wait-url <substr>` | wait up to 15 s |
| `room` | store the room code from the current URL; later lines substitute `$ROOM` |
| `text <sel>` / `url` / `eval <js>` | print what the page shows |
| `screenshot [name]` / `errors` | full-page PNG / console errors + page errors for this player |
| `sleep <ms>` / `quit` | |

Env: `BASE_URL` (default `http://localhost:4200`), `SHOTS_DIR`, `CHROME`, `PW_DIR`. For step-by-step use, run it in
tmux (`tmux new -d -s drv 'node .claude/skills/run-cronotune/driver.mjs'`, `send-keys`, `capture-pane`).

Useful selectors: lobby `[data-testid=ready]`, game `[data-testid=zone]` / `[data-testid=confirm]` /
`[data-testid=outcome]` (reveal; `data-outcome` = `Correct`/`Incorrect`/...) / `[data-testid=card]` /
`[data-testid=placed-gap]` / `[data-testid=pause]`.

## Stop

```bash
lsof -ti:4200,4201,5080 -sTCP:LISTEN | xargs -r kill
docker rm -f cronotune-run-db
```

## Test

```bash
(cd backend && ConnectionStrings__Default="Host=localhost;Port=5434;Database=cronotune;Username=cronotune;Password=devonly" dotnet test Cronotune.slnx --no-build)
(cd frontend/client && npm test -- --watch=false)
```

Backend: 166 Domain + 34 Tools + 499 Api pass. The Api tests create and drop their own databases on that server, so
the Postgres container must be up. Frontend: 621 Vitest tests across 46 files, under jsdom with no browser.

## Gotchas

- **Redirect the whole background group.** `(cd x && nohup cmd > log &)` keeps the caller's stdout open, and the
  agent's Bash call hangs until the 10-minute timeout. Use `(cd x && exec cmd) > log 2>&1 &`, as above.

- **Dev mode is on.** In Development, the API enables `DevMode` and the `development` client build shows the
  "Dev mode: play-test panel" under the board: the upcoming mystery tracks, server phase, deadlines and hub traffic.
  That's handy for asserting state, but it's not what players see. Production builds (`npm run build`) must not
  contain it (see AGENTS.md).
- **API port.** `launchSettings.json` binds :5287, but the client proxy targets :5080. Always pass
  `--no-launch-profile` and `ASPNETCORE_URLS=http://localhost:5080`.
- **Nothing starts without a 2nd ready player.** With one player, the host's button stays disabled and reads
  "Start when everyone's ready". Every non-host must click `[data-testid=ready]`, and then the label becomes "Start game".
- **The join button's label changes.** It says "Enter the room code" while the input is empty and "Join room" after
  `fill`. Clicking the old label times out.
- **Turn order is join order**, so the host (`p1`) always takes the first turn. p2 has no `[data-testid=confirm]` on
  round 1.
- **The first zone click can be lost.** Clicking `[data-testid=zone]` the moment "Pick a spot" appears sometimes doesn't
  select it, because the board is still re-rendering into the round. `sleep 1000` first, or check that the confirm
  button reads "Place card here".
- **Chrome needs `--no-sandbox`** on this host (AppArmor). The driver already passes it, along with
  `--autoplay-policy=no-user-gesture-required` so previews play headless.
- **Deezer preview audio** is fetched live from the API. With no network, the turn still runs but no audio plays.

## Troubleshooting

- **`curl /api/decks` → 401**: every route needs a token. Get one from `POST /api/auth/guest` (`.token`).
- **`locator.click: Timeout 15000ms exceeded` on `text=Start game`**: p2 hasn't readied up. See Gotchas.
- **`wait-for [data-testid=placed-gap]` times out after a placement**: `placed-gap` only renders for an *incorrect* or
  *locked* card. A correct one just joins the timeline. Wait on `[data-testid=outcome]`, which appears on every
  reveal (for a few seconds, before the next round starts).
- **`text=Place card here` times out**: the zone click was lost (see Gotchas). Add `sleep 1000` before it.
