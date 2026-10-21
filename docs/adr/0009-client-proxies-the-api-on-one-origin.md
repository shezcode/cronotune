# The client container proxies the API on one origin

In production the browser talks to a single origin. NPM forwards the site to the `client` container, whose nginx
serves the Angular bundle and proxies `/api` and `/hubs` to `api:8080` over the compose stack's internal network.
This mirrors `ng serve` with `proxy.conf.json` in development, so `apiBase` is `''` in every build. Only `client`
joins NPM's network. The API applies its own migrations at startup, and the catalogue is loaded by a one-off
`seeder` container on the internal network.

## Considered Options

- **A second proxy host for the API (`api.<site>`), as spec.md §11.1 first planned.** Rejected: the API origin
  would be baked into the client bundle at build time (one image per domain, rebuilt on a rename). Every request
  would also be cross-origin, so a wrong `Cors__AllowedOrigins` would break SignalR's credentialed negotiate. And
  NPM would need two hosts, two certificates and the WebSocket settings on the right one.
- **Runtime config (`config.json`) for `apiBase`.** Rejected: solves the build-time URL but keeps the CORS and
  two-host problems, and adds a startup fetch.

## Consequences

- The client image assumes a service called `api` on port 8080 (`frontend/client/nginx.conf`). It resolves it per
  request through Docker's DNS, so nginx starts before the API and follows it when it is recreated.
- The WebSocket and read-timeout settings live in two places: NPM's proxy host (docs/deployment.md) and the client
  nginx's `/hubs/` location.
- CORS stays configured (`Cors__AllowedOrigins`, exact origins, `*` refused at startup) but no request needs it today.
