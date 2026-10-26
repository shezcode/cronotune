#!/usr/bin/env bash
# Runs once after the container is created, and again after every rebuild.
# Keep it idempotent — it must be safe to run repeatedly.

set -euo pipefail

echo "==> Installing global npm tooling"
npm install -g \
    @anthropic-ai/claude-code \
    @angular/cli

echo "==> Installing dotnet-ef"
# --tool-path keeps it inside the container rather than in a mounted volume.
dotnet tool install --global dotnet-ef 2>/dev/null || dotnet tool update --global dotnet-ef
echo 'export PATH="$PATH:/home/vscode/.dotnet/tools"' >> ~/.bashrc

echo "==> Restoring .NET packages"
if ls ./*.sln >/dev/null 2>&1; then
    dotnet restore
else
    echo "    (no solution file yet — skipping)"
fi

echo "==> Installing Angular dependencies"
if [ -f ./client/package.json ]; then
    (cd client && npm ci)
else
    echo "    (no client/package.json yet — skipping)"
fi

echo "==> Waiting for Postgres"
for _ in $(seq 1 30); do
    if pg_isready -h db -U cronotune -d cronotune >/dev/null 2>&1; then
        echo "    Postgres is up"
        break
    fi
    sleep 1
done

cat <<'BANNER'

  Dev container ready.

  Next:
    claude                      authenticate Claude Code (first run only)
    dotnet ef database update   apply migrations
    dotnet run --project src/Cronotune.Api
    cd client && ng serve --host 0.0.0.0

  Angular must bind 0.0.0.0, not localhost, or port forwarding will not
  reach it from your host browser.

BANNER
