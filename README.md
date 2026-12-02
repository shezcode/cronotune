# Cronotune

A real-time multiplayer music-timeline party game. A 30-second preview plays; you place the song on your own timeline
by release year. Place it right and you keep the card. First to 10 cards wins.

Built as a TFG (final project) for the CFGS Desarrollo de Aplicaciones Web.

## Features

- Online rooms with a shareable code, 2–6 players, server-authoritative rules over SignalR
- Guest play with no sign-up, plus optional accounts with saved stats
- Tokens: name the title and artist to earn one, spend one to skip a track
- Same-seat reconnect within a grace window
- English and Spanish UI
- Audio is proxied through the API with short-lived tokens, so the client never learns the answer early and no audio
  is stored on disk

## Stack

| Part | Tech |
|------|------|
| Client | Angular 22, SignalR client, custom neobrutalist design system |
| API | ASP.NET Core (.NET 10), SignalR, EF Core, JWT auth |
| Database | PostgreSQL |
| Seeder | .NET console tool: Spotify playlist metadata matched to Deezer previews, release years cross-checked against MusicBrainz and Wikidata |
| Deploy | Docker Compose behind Nginx Proxy Manager, images built by GitHub Actions |

```
backend/
  src/Cronotune.Domain           rules engine, entities
  src/Cronotune.Application      game sessions, use cases
  src/Cronotune.Infrastructure   EF Core, Postgres, Deezer audio
  src/Cronotune.Api              HTTP + SignalR hubs
  src/Cronotune.Tools            catalogue seeder (decks in catalogue/*.csv)
  tests/                         xUnit tests, integration tests on throwaway databases
frontend/client/                 Angular app
deploy/                          deploy scripts for the VPS
docs/adr/                        architecture decision records
```

## Run it locally

### With Docker (quickest)

```bash
cp .env.example .env    # fill in POSTGRES_PASSWORD and JWT_KEY (generate commands are in the file)
docker compose -f docker-compose.prod.yml -f docker-compose.local.yml up -d --build
docker compose -f docker-compose.prod.yml -f docker-compose.local.yml run --rm --build seeder
```

Open http://localhost:8080. Tear down with `... down -v`.

### For development

Needs the .NET 10 SDK, Node 22 and Docker (or use the dev container in `.devcontainer/`).

```bash
./dev.sh             # Postgres, API, seeded decks and client; Ctrl+C stops all but Postgres
./dev.sh --no-seed   # same, without reseeding the decks
```

The script runs these steps:

```bash
# Postgres
docker run -d --name cronotune-db -e POSTGRES_USER=cronotune -e POSTGRES_PASSWORD=devonly \
  -e POSTGRES_DB=cronotune -p 127.0.0.1:5434:5432 postgres:16-alpine
export ConnectionStrings__Default="Host=localhost;Port=5434;Database=cronotune;Username=cronotune;Password=devonly"

# API on :5080
cd backend
dotnet build Cronotune.slnx
ASPNETCORE_ENVIRONMENT=Development Database__MigrateOnStartup=true ASPNETCORE_URLS=http://localhost:5080 \
  dotnet run --no-build --no-launch-profile --project src/Cronotune.Api &

# Seed the committed decks
CATALOGUE=src/Cronotune.Tools/catalogue TOOLS="dotnet run --no-build --project src/Cronotune.Tools --" \
  sh src/Cronotune.Tools/seed-catalogue.sh

# Client on :4200 (proxies /api and /hubs to :5080)
cd ../frontend/client && npm ci && npm start
```

Open http://localhost:4200/en/. A game needs two players, so use a second browser profile or a private window.

## Tests

```bash
cd backend && dotnet test Cronotune.slnx
cd frontend/client && npm test -- --watch=false
```

## Docs

- [`spec.md`](spec.md): the full specification and ruleset
- [`CONTEXT.md`](CONTEXT.md): domain vocabulary
- [`docs/adr/`](docs/adr/): architecture decisions
- [`docs/deployment.md`](docs/deployment.md): production runbook

## Disclaimer

Cronotune is an independent student project and is not affiliated with Spotify, Deezer or any commercial music game.
Track metadata comes from public APIs; previews are streamed from Deezer and never stored.

## License

[MIT](LICENSE)
