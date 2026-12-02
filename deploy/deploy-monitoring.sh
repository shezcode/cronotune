#!/usr/bin/env bash
# Deploys the monitoring stack (monitoring/, #168). Run from YOUR machine, on the tailnet, like deploy.sh.
# Independent of the app: it never touches /srv/cronotune or restarts the app's containers.
#
#   ./deploy/deploy-monitoring.sh

set -euo pipefail

HOST="${DEPLOY_HOST:-willy}"
REMOTE_DIR="${MONITORING_DIR:-/srv/cronotune-monitoring}"

echo "==> Deploying monitoring to ${HOST}:${REMOTE_DIR}"

ssh "${HOST}" "mkdir -p '${REMOTE_DIR}' && rm -rf '${REMOTE_DIR}/grafana' '${REMOTE_DIR}/loki' '${REMOTE_DIR}/alloy' '${REMOTE_DIR}/prometheus'"
scp -r monitoring/docker-compose.yml monitoring/grafana monitoring/loki monitoring/alloy monitoring/prometheus "${HOST}:${REMOTE_DIR}/"

ssh "${HOST}" bash -s <<REMOTE
set -euo pipefail
cd "${REMOTE_DIR}"
test -f .env || { echo ".env missing in ${REMOTE_DIR}: copy monitoring/.env.example there and fill it in" >&2; exit 1; }
docker compose pull
# Provisioning files are read at startup, so restart even when the image is unchanged.
docker compose up -d --force-recreate
docker compose ps
REMOTE
