# Deployment notes

The stack is `docker-compose.prod.yml` (api, client, db) behind Nginx Proxy Manager (NPM) on the VPS; see
spec.md §11. This file records the parts that live in NPM's UI rather than in the repo.

## Proxy hosts

| Proxy host | Forward to | Websockets Support |
|---|---|---|
| Client, e.g. `hitster.example.com` | `client:80` | not needed |
| API, e.g. `api.hitster.example.com` | `api:8080` | **required** |

Both containers sit on the NPM network, so NPM reaches them by service name. The compose file names that network
`npm_default` but marks the name "VERIFY" (`docker network ls`); the API listens on 8080 (`ASPNETCORE_URLS` in its Dockerfile).

The client container serves static files only and does not proxy `/api` or `/hubs`, so the browser must reach the
API on its own origin: `apiBase` in `frontend/client/src/environments/environment.production.ts`, which is
still `''` and gets set with the CORS wiring.

## SignalR through NPM (the WebSocket gotcha)

**NPM does not forward WebSocket upgrades unless told to.** Without that, SignalR doesn't fail loudly: the client
tries WebSockets, then Server-Sent Events, then long polling, and the game "works" while being slower and fragile.
Some setups fail outright instead.

### 1. Enable Websockets Support

NPM → Hosts → Proxy Hosts → edit the **API** host → Details tab → toggle **Websockets Support** on → Save.

This makes NPM send `Upgrade` / `Connection` headers and use HTTP/1.1 to the upstream. The hub lives at
`/hubs/game`, so the toggle has to be on the host that serves that path.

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

If you see that, the cause is almost always step 1 (toggle off, or toggled on a different proxy host than the one
serving `/hubs/game`). Re-check the toggle, save, and reload the page so the client negotiates the transport again.

_Not yet checked against the live NPM instance: written from how nginx, NPM and SignalR behave. Do the browser check on first deploy and correct this file if anything differs._
