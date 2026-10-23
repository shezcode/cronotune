# Deployment notes

The stack is `docker-compose.prod.yml` (api, client, db, plus a one-off seeder) behind Nginx Proxy Manager (NPM) on
the VPS; see spec.md §11 and ADR-0009. This file is the runbook, and records the parts that live in NPM's UI rather
than in the repo.

## How the pieces connect

```
browser ──https──> NPM ──> client:80 (nginx) ──┬── static Angular bundle
                                               ├── /api/*  ──> api:8080
                                               └── /hubs/* ──> api:8080 (WebSocket)
                                                   api ──> db:5432 (internal network only)
```

Only `client` is on NPM's network. Its nginx (`frontend/client/nginx.conf`) proxies `/api` and `/hubs` to the API,
the same way `ng serve` does with `proxy.conf.json` in development. The browser sees one origin, so `apiBase` is `''`,
the images carry no URL, and NPM needs a single proxy host. `Cors__AllowedOrigins` is still read (step 12.4), but
only matters if the API is ever exposed on another origin.

The API rate-limits per client IP (spec.md §6), and learns that IP from `X-Forwarded-For`: NPM writes the browser's
address, the client nginx appends NPM's. It believes the header only from Docker's default address pools
(`ForwardedHeaders:KnownNetworks` in `appsettings.json`). If `docker network inspect` shows NPM's or the internal
network on another range, set `ForwardedHeaders__KnownNetworks` on `api`, or every visitor shares one rate-limit
bucket.

The API applies pending EF migrations at startup (`Database__MigrateOnStartup`); its healthcheck passes once Kestrel
listens, which is after migrating.

## First deploy

On the VPS (`willy`), once:

1. **Images.** CI pushes `hitster-api`, `hitster-client` and `hitster-seeder` to GHCR only for a `v*` tag, so push
   one from your machine: `git tag v0.1.0 && git push origin v0.1.0`, then wait for the three "Build and push image" jobs.
   New GHCR packages are private: either make each one public (GitHub → Packages → package settings), or on the VPS run
   `docker login ghcr.io -u shezcode` with a classic token that has only `read:packages`.
2. **Directory and settings.** `mkdir -p /srv/hitster`, copy `.env.example` there as `.env` and fill it in.
   Generate secrets with the commands in the file. `NPM_NETWORK` is NPM's network: `docker network ls`, usually
   `<npm-folder>_default`.
3. **Start.** From your machine: `./deploy/deploy.sh v0.1.0` (copies the compose file, records the tag in `.env`,
   pulls, starts). `docker compose -f docker-compose.prod.yml ps` should show `api` as `healthy`.
4. **Catalogue.** On the VPS, in `/srv/hitster`: `docker compose -f docker-compose.prod.yml run --rm seeder`. It seeds
   the three committed decks with the reviewed years (`backend/src/Hitster.Tools/seed-catalogue.sh`) and prints one
   line per deck; all three should say `Active`. Re-running is safe.
5. **NPM.** Add the proxy host below, then do the browser check in "Verify it is actually a WebSocket".

## Updating

`./deploy/deploy.sh v0.2.0` after CI has pushed that tag. If the catalogue CSVs changed, run the seeder again (step 4).
Schema changes need nothing: the API migrates when it starts. Postgres data lives in the `hitster_pgdata` volume, which
`down` keeps (and `down -v` deletes).

## Proxy host

| Proxy host | Forward to | Websockets Support | Advanced |
|---|---|---|---|
| e.g. `hitster.example.com`, scheme `http` | `client` port `80` | **required** | read timeout (below) |

Request a Let's Encrypt certificate on the SSL tab and enable Force SSL. Set `CORS_ORIGINS` and `JWT_ISSUER` in `.env`
to match this hostname.

## Trying the production stack locally

`docker-compose.local.yml` builds the three images from the working tree and publishes the client on
`http://localhost:8080` in place of NPM (commands in its header). Use it to check a Dockerfile, nginx or compose
change before tagging.

## SignalR through NPM (the WebSocket gotcha)

**NPM does not forward WebSocket upgrades unless told to.** Without that, SignalR doesn't fail loudly: the client
tries WebSockets, then Server-Sent Events, then long polling, and the game "works" while being slower and fragile.
Some setups fail outright instead.

### 1. Enable Websockets Support

NPM → Hosts → Proxy Hosts → edit the site's host → Details tab → toggle **Websockets Support** on → Save.

This makes NPM send `Upgrade` / `Connection` headers and use HTTP/1.1 to the upstream. The hub lives at
`/hubs/game`, served through the client host, so the toggle goes on that one host. The second hop (client nginx →
api) already forwards upgrades and has the long timeouts, in `frontend/client/nginx.conf`.

### 2. Raise the proxy read timeout

nginx closes a proxied connection after `proxy_read_timeout` (default 60 s) without bytes from the upstream. In the
same proxy host → **Advanced** tab → Custom Nginx Configuration:

```nginx
proxy_read_timeout 3600s;
proxy_send_timeout 3600s;
```

Pick something well above the longest quiet gap in a game: a player sitting in the Lobby, or a table idle between
rounds. A turn deadline is 45 s, but the Lobby can sit for minutes.

Why it matters even though SignalR pings: with its defaults (this repo doesn't override them — only
`MaximumReceiveMessageSize` is set in `Program.cs`) the server sends a keep-alive ping every 15 s, which resets the
timer on a healthy WebSocket. But a long-polling fallback holds each request open for up to ~90 s, which the default 60 s
timeout kills, and any stall in pings lets the connection die. The raised timeout covers both.

### 3. Verify it is actually a WebSocket

1. Open the client in a browser, DevTools → **Network** tab, tick **Preserve log**, then join or create a room.
2. Filter by **WS** (or search `hubs/game`).
3. Expect:
   - one `POST …/hubs/game/negotiate?negotiateVersion=1` — type `fetch`/`xhr`. This is normal and always happens.
   - one `GET …/hubs/game?id=…` with Status **101 Switching Protocols**, type **websocket**. Open it and the
     **Messages** tab shows the hub frames (pings, `TurnStarted`, …) arriving live.

**Silent long-polling looks like this:**

- the WS filter is empty, or shows a red/failed `hubs/game` entry (console: `WebSocket connection to
  'wss://…/hubs/game…' failed`);
- instead, a stream of `GET …/hubs/game?id=…` requests with status 200, type `fetch`/`xhr`, each one pending for a long time
  (up to ~90 s) and then immediately replaced by the next; sent messages show up as separate `POST …/hubs/game?id=…`
  requests;
- or one long-lived request of type `eventsource` (Server-Sent Events fallback);
- in play: events land a beat late, and (long-polling only) requests are cut at the 60 s mark if the timeout wasn't raised.

If you see that, the cause is almost always step 1 (toggle off on the site's proxy host). Re-check the toggle, save, and reload the page so the client negotiates the transport again.

_Not yet checked against the live NPM instance: written from how nginx, NPM and SignalR behave. Do the browser check on first deploy and correct this file if anything differs._
