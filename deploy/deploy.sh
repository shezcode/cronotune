#!/usr/bin/env bash
# Manual deploy. Run from YOUR machine (you are on the tailnet), not from CI
# and not from inside the dev container.
#
#   ./deploy/deploy.sh v0.3.0

set -euo pipefail

TAG="${1:?usage: deploy.sh <tag>}"
HOST="${DEPLOY_HOST:-willy}"
REMOTE_DIR="${DEPLOY_DIR:-/srv/cronotune}"

echo "==> Deploying ${TAG} to ${HOST}:${REMOTE_DIR}"

scp docker-compose.prod.yml "${HOST}:${REMOTE_DIR}/docker-compose.prod.yml"

ssh "${HOST}" bash -s <<EOF
set -euo pipefail
cd "${REMOTE_DIR}"

# Every setting lives in ${REMOTE_DIR}/.env on the server (template: .env.example), never committed.
# TAG is written there rather than exported, so later manual commands (run seeder, a restart) use the
# deployed images instead of falling back to :latest.
test -f .env || { echo ".env missing in ${REMOTE_DIR}: copy .env.example there and fill it in" >&2; exit 1; }
if grep -q '^TAG=' .env; then sed -i 's/^TAG=.*/TAG=${TAG}/' .env; else echo 'TAG=${TAG}' >> .env; fi

# --profile tools also pulls the seeder image, so it matches the tag when it is next run. up -d never starts it.
docker compose -f docker-compose.prod.yml --profile tools pull
docker compose -f docker-compose.prod.yml up -d
docker compose -f docker-compose.prod.yml ps
EOF

echo "==> Done. First deploy, or the catalogue changed? Seed it:"
echo "    ssh ${HOST} 'cd ${REMOTE_DIR} && docker compose -f docker-compose.prod.yml run --rm seeder'"
