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

1. **Images.** CI pushes `cronotune-api`, `cronotune-client` and `cronotune-seeder` to GHCR only for a `v*` tag, so push
   one from your machine: `git tag v0.1.0 && git push origin v0.1.0`, then wait for the three "Build and push image" jobs.
   New GHCR packages are private: either make each one public (GitHub → Packages → package settings), or on the VPS run
   `docker login ghcr.io -u shezcode` with a classic token that has only `read:packages`.
2. **Directory and settings.** `mkdir -p /srv/cronotune`, copy `.env.example` there as `.env` and fill it in.
   Generate secrets with the commands in the file. `NPM_NETWORK` is NPM's network: `docker network ls`, usually
   `<npm-folder>_default`.
3. **Start.** From your machine: `./deploy/deploy.sh v0.1.0` (copies the compose file, records the tag in `.env`,
   pulls, starts). `docker compose -f docker-compose.prod.yml ps` should show `api` as `healthy`.
4. **Catalogue.** On the VPS, in `/srv/cronotune`: `docker compose -f docker-compose.prod.yml run --rm seeder`. It seeds
   the three committed decks with the reviewed years (`backend/src/Cronotune.Tools/seed-catalogue.sh`) and prints one
   line per deck; all three should say `Active`. Re-running is safe.
5. **NPM.** Add the proxy host below, then do the browser check in "Verify it is actually a WebSocket".

## Updating

`./deploy/deploy.sh v0.2.0` after CI has pushed that tag. If the catalogue CSVs changed, run the seeder again (step 4).
Schema changes need nothing: the API migrates when it starts. Postgres data lives in the `cronotune_pgdata` volume, which
`down` keeps (and `down -v` deletes).

## Moving a stack from its earlier name (one-off)

A stack first deployed under an earlier project name keeps that name in its directory, compose project, volume and
Postgres database and user, so a plain `deploy.sh` would start an empty `cronotune` database next to it. Move it
once, keeping its data:

1. **Images.** Push a `v*` tag and wait for the `cronotune-*` images, as in step 1 of "First deploy". They are new
   GHCR packages, so make them public again or keep the VPS logged in.
2. **Move.** From your machine: `./deploy/move-stack.sh <old-name>`. It copies `.env` to `/srv/cronotune`, dumps the
   old database, stops the old stack (keeping its volume), starts the new `db` and restores the dump into it.
3. **Deploy.** `./deploy/deploy.sh <tag>`. The API applies the pending migrations, which also renames the decks.
   NPM needs no change: it forwards to the `client` alias, which the project name doesn't affect.
4. **Clean up.** Once the site works, run the `docker volume rm` the script printed. Until then the old stack can
   be started again from its directory.

Players are signed out once, because the browser keys were renamed with the app.

## Proxy host

| Proxy host | Forward to | Websockets Support | Advanced |
|---|---|---|---|
| e.g. `cronotune.example.com`, scheme `http` | `client` port `80` | **required** | read timeout (below) |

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

## Monitoring

A separate stack in `monitoring/` (#168, #169, #170): Grafana with the "Games and outcomes" dashboard, read from the
Audit trail in Postgres, the API's logs, which Alloy ships to Loki, and the "Live activity" dashboard, from the gauges
Prometheus scrapes off the API. It runs as its own compose project in
`/srv/cronotune-monitoring`, so `deploy.sh` never restarts it and `deploy-monitoring.sh` never touches the app.
Datasource and dashboard are provisioned from `monitoring/grafana/`, so they come back on their own if the Grafana
volume is wiped. Edit them in the repo, not in the UI: the dashboard is read-only in Grafana.

```
you (tailnet) ──> <VPS tailnet IP>:3000 ──> grafana ──> db:5432 as grafana_reader (cronotune_internal network)
                                                   ├──> loki:3100 <── alloy <── Docker socket (api container's output)
                                                   └──> prometheus:9090 ──> api:9091/metrics (cronotune_internal network)
```

Loki and Alloy are on the monitoring stack's own network and are not published. Alloy mounts the Docker socket
read-only, which still amounts to root on the VPS: never publish Alloy's port. Prometheus is not published either; it
joins `cronotune_internal` only to scrape the API.

The API serves `/metrics` only on its port 9091 (opened in its Dockerfile), never on 8080, the port the client's nginx
proxies `/api` and `/hubs` to; a request for `/metrics` on 8080 is refused (`MetricsTests`). No compose file publishes
9091 and nothing proxies it, so only containers on `cronotune_internal` reach it. The API checks the port the
connection arrived on, not the Host header. Do not add a `ports:` entry or an NPM
proxy host for it.

Grafana is published only on the VPS's tailnet address, the same way Portainer is, and is not on NPM's network. Do
not add an NPM proxy host for it.

### First deploy

1. **Settings.** On the VPS: `mkdir -p /srv/cronotune-monitoring`, copy `monitoring/.env.example` there as `.env` and fill
   it in. `GRAFANA_BIND` is the output of `tailscale ip -4`. Never use `0.0.0.0`: that publishes Grafana to the internet.
2. **Read-only role.** Grafana connects as `grafana_reader`, which can read `game_sessions`, `game_players`,
   `game_results` and the `id`, `name` and `region` of `decks`, and nothing else (no `users`, no tokens). Its sessions
   are read-only. From your machine, with the app stack running, create it using the password from the monitoring `.env`:

   ```bash
   ssh willy 'set -a; . /srv/cronotune-monitoring/.env; cd /srv/cronotune &&
     docker compose -f docker-compose.prod.yml exec -T db \
       psql -v ON_ERROR_STOP=1 -U cronotune -d cronotune -v password="$GRAFANA_DB_PASSWORD"' \
     < monitoring/grafana-reader.sql
   ```

   It is safe to re-run. Run it again after changing `GRAFANA_DB_PASSWORD`, and after restoring the database from a dump
   that was taken without roles.
3. **Start.** From your machine: `./deploy/deploy-monitoring.sh`.
4. **Check.** Open `http://<VPS tailnet IP>:3000` and sign in as `admin` with `GRAFANA_ADMIN_PASSWORD`. Go to
   Dashboards → Cronotune → Games and outcomes; the "API logs" panel at the bottom should show the API's startup
   lines (deploy the app with `deploy.sh` first if it predates #169: older images do not write JSON). To confirm the
   role is limited, this should print `permission denied for table users`:

   ```bash
   ssh willy 'set -a; . /srv/cronotune-monitoring/.env; cd /srv/cronotune &&
     docker compose -f docker-compose.prod.yml exec -T -e PGPASSWORD="$GRAFANA_DB_PASSWORD" db \
       psql -h localhost -U grafana_reader -d cronotune -c "select count(*) from users"'
   ```

   Dashboards → Cronotune → Live activity should show "API scrape" as Up (deploy the app first if it predates #170:
   older images have no port 9091).

### Updating and operating

- **Dashboard or datasource changes.** Run `./deploy/deploy-monitoring.sh` again. It recreates Grafana so the
  provisioning files are read again.
- **Admin password.** `GRAFANA_ADMIN_PASSWORD` is only read when the Grafana volume is empty. To change it later, run
  `docker compose exec grafana grafana cli admin reset-admin-password <new>` in `/srv/cronotune-monitoring`, then
  update `.env`.
- **Dependency on the app network.** Grafana joins `cronotune_internal`, which `docker compose ... up -d` on the app
  keeps in place, and so does Prometheus. `down` on the app stack removes that network: afterwards, run
  `docker compose up -d --force-recreate` in `/srv/cronotune-monitoring` to reattach Grafana and Prometheus.
- **What the dashboard shows.** It counts a game once it starts. A room that closed in the Lobby is counted only under
  "Rooms never started". A Solo game is recognised by its Bot seat (`Cronobot`) and has no Final standings. Per-Round
  detail is never stored (ADR-0001), so the dashboard has none.
- **API logs.** Outside Development the API writes one JSON object per line (`LogLevel`, `Category`, `Message`,
  `Exception`, and the message's fields under `State`, such as `State.RoomCode`). Alloy keeps only the `api` service
  of the `APP_PROJECT` compose project, labels each line with `level` (`unknown` if it is not JSON) and attaches the
  room code as `room_code` metadata. On the dashboard, pick levels in "Log level" and type a room code, or its first
  letters, in "Room code". Only lines logged with a room code match a room: an unhandled error or a failed audio
  fetch has none, so search those by time with the field empty. In Explore, the same query is
  `{service_name="cronotune-api", level="Error"} | room_code="ABCDEF"`; add `| json` to filter on any other field.
- **Retention.** Loki keeps 14 days (`retention_period` in `monitoring/loki/config.yaml`); its compactor deletes
  older chunks. Alloy reads the container's log from Docker, so lines written while Alloy was down are shipped when it
  comes back, as long as Docker still has them.
- **What the logs may contain.** Display names and room codes may appear. Access and refresh tokens and Audio tokens
  must not: request logging (which would write the SignalR handshake's `access_token` query string) stays at Warning
  in `appsettings.json`, and SQL parameter values are never logged. Nor must the Track of a Round before it resolves:
  HttpClient's request lines (the Deezer URL holds the track's id) stay at Warning too. Check new log calls against
  this before adding them.
- **Live activity.** Prometheus scrapes `api:9091/metrics` every 15 s and keeps 90 days
  (`--storage.tsdb.retention.time` in `monitoring/docker-compose.yml`). The gauges are `cronotune_rooms{phase}`
  (`lobby`, `in_game`, `paused`) and `cronotune_connected_seats`. They are read from the live sessions in memory at each
  scrape, so an API restart, which drops every live room, takes them to zero. An Ended room waiting to close is in no
  phase, though its connected Seats still count; a Bot seat never counts. Counters (#171), counted from the GameEvent
  stream as it is published: `cronotune_games_started_total`, `cronotune_games_ended_total{outcome}` (`finished`,
  `abandoned`), `cronotune_rounds_resolved_total{outcome}` (`correct`, `incorrect`), `cronotune_skips_total`,
  `cronotune_deadline_placements_total` and `cronotune_game_errors_total{code}` (`GameErrorCodes`). Visitor counters
  (#172), unlabelled: `cronotune_guests_created_total`, `cronotune_logins_total` (successful logins only),
  `cronotune_registrations_total` and `cronotune_rooms_created_total`. They restart at
  zero with the API; the panels use `increase()`, which allows for that. Per-game detail stays in Postgres. Labels stay low-cardinality enums: never add
  a player, room code or Track as a label. If "API scrape" shows Down, the gauges are stale, not zero: check that the
  API is up and that Prometheus is still on `cronotune_internal` (see the app-network point above, which applies to
  Prometheus as well as Grafana).
- **Trying it locally.** Run the app stack with `docker-compose.local.yml` (network `cronotune-local_internal`) and set
  `APP_NETWORK` to that network (Grafana and Prometheus both join it), `APP_PROJECT=cronotune-local` and
  `GRAFANA_BIND=127.0.0.1` in `monitoring/.env`.
  Then run `grafana-reader.sql` against that `db` and `docker compose up -d` in `monitoring/`.
