#!/usr/bin/env bash
# Runs Cronotune in development mode: Postgres (Docker) → API on :5080 → decks seeded → client on :4200 (EN) and
# :4201 (ES). Ctrl+C stops the API and client; Postgres keeps running so its data survives the next start.
#
#   ./dev.sh             start everything
#   ./dev.sh --no-seed   skip seeding the committed decks (they are already in the database)
#
# Reset the database with: docker rm -f cronotune-db
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DB_CONTAINER="${DB_CONTAINER:-cronotune-db}"
DB_PORT="${DB_PORT:-5434}"
export ConnectionStrings__Default="Host=localhost;Port=$DB_PORT;Database=cronotune;Username=cronotune;Password=devonly"

SEED=1
[[ "${1:-}" == "--no-seed" ]] && SEED=0

say() { printf '\033[1;36m[dev]\033[0m %s\n' "$*"; }
die() { printf '\033[1;31m[dev]\033[0m %s\n' "$*" >&2; exit 1; }
port_open() { (exec 3<>"/dev/tcp/127.0.0.1/$1") 2>/dev/null; }

for tool in docker dotnet npm curl; do
  command -v "$tool" >/dev/null || die "$tool is not installed."
done
for port in 5080 4200 4201; do
  port_open "$port" && die "Port $port is already in use. Stop whatever is on it first."
done

# Postgres. Anything already listening on the port is assumed to be a dev database with the same credentials.
if port_open "$DB_PORT"; then
  say "Using the Postgres already on :$DB_PORT."
else
  if docker container inspect "$DB_CONTAINER" >/dev/null 2>&1; then
    say "Starting Postgres ($DB_CONTAINER)..."
    docker start "$DB_CONTAINER" >/dev/null
  else
    say "Creating Postgres ($DB_CONTAINER) on :$DB_PORT..."
    docker run -d --name "$DB_CONTAINER" -e POSTGRES_USER=cronotune -e POSTGRES_PASSWORD=devonly \
      -e POSTGRES_DB=cronotune -p "127.0.0.1:$DB_PORT:5432" postgres:16-alpine >/dev/null
  fi
  timeout 30 bash -c "until docker exec $DB_CONTAINER pg_isready -U cronotune -q; do sleep 1; done" \
    || die "Postgres did not become ready."
fi

# From here on, Ctrl+C or any failure stops every process this script started.
trap 'trap - EXIT INT TERM; say "Stopping..."; kill 0 2>/dev/null' EXIT INT TERM

say "Building the backend..."
(cd "$ROOT/backend" && dotnet build Cronotune.slnx -v q -nologo) || die "Backend build failed."

say "Starting the API on :5080..."
(cd "$ROOT/backend" && ASPNETCORE_ENVIRONMENT=Development Database__MigrateOnStartup=true \
  ASPNETCORE_URLS=http://localhost:5080 exec dotnet run --no-build --no-launch-profile --project src/Cronotune.Api) \
  2>&1 | sed -u 's/^/[api] /' &
timeout 90 bash -c 'until curl -s -o /dev/null http://localhost:5080/; do sleep 1; done' \
  || die "The API did not start. See the [api] lines above."

if (( SEED )); then
  say "Seeding the committed decks..."
  (cd "$ROOT/backend" && CATALOGUE=src/Cronotune.Tools/catalogue \
    TOOLS="dotnet run --no-build --project src/Cronotune.Tools --" sh src/Cronotune.Tools/seed-catalogue.sh) \
    || die "Seeding failed."
fi

if [[ ! -d "$ROOT/frontend/client/node_modules" ]]; then
  say "Installing client packages..."
  (cd "$ROOT/frontend/client" && npm ci)
fi

say "Starting the client..."
(cd "$ROOT/frontend/client" && exec npm start) 2>&1 | sed -u 's/^/[web] /' &
timeout 180 bash -c 'until curl -sf -o /dev/null http://localhost:4200/en/; do sleep 2; done' \
  || die "The client did not start. See the [web] lines above."

say "Ready: http://localhost:4200/en/ (Spanish: http://localhost:4200/es/). Ctrl+C to stop."
wait
