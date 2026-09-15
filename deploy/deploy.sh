#!/usr/bin/env bash
# Manual deploy. Run from YOUR machine (you are on the tailnet), not from CI
# and not from inside the dev container.
#
#   ./deploy/deploy.sh v0.3.0

set -euo pipefail

TAG="${1:?usage: deploy.sh <tag>}"
HOST="${DEPLOY_HOST:-willy}"
REMOTE_DIR="${DEPLOY_DIR:-/srv/hitster}"

echo "==> Deploying ${TAG} to ${HOST}:${REMOTE_DIR}"

scp docker-compose.prod.yml "${HOST}:${REMOTE_DIR}/docker-compose.prod.yml"

ssh "${HOST}" bash -s <<EOF
set -euo pipefail
cd "${REMOTE_DIR}"

# TAG is read by docker-compose.prod.yml. The rest of the variables live in
# ${REMOTE_DIR}/.env on the server and are never committed.
export TAG="${TAG}"

docker compose -f docker-compose.prod.yml pull
docker compose -f docker-compose.prod.yml up -d
docker compose -f docker-compose.prod.yml ps
EOF

echo "==> Done"
