#!/usr/bin/env bash
# One-off: moves a production stack deployed under an earlier project name into /srv/cronotune, keeping its data.
# Run from YOUR machine, like deploy.sh, before the first deploy under the new name (docs/deployment.md).
#
#   ./deploy/move-stack.sh <old-name>
#
# <old-name> is the old compose project name, which was also its directory (/srv/<old-name>), its Postgres database
# and its Postgres user. The old stack is stopped but left in place, volume included, so it can be started again
# until you remove it.

set -euo pipefail

OLD="${1:?usage: move-stack.sh <old-name>}"
HOST="${DEPLOY_HOST:-willy}"
OLD_DIR="/srv/${OLD}"
NEW_DIR="${DEPLOY_DIR:-/srv/cronotune}"

echo "==> Moving ${HOST}:${OLD_DIR} to ${NEW_DIR}"

ssh "${HOST}" bash -s <<EOF
set -euo pipefail
test -f "${OLD_DIR}/docker-compose.prod.yml" || { echo "no stack in ${OLD_DIR}" >&2; exit 1; }
test ! -e "${NEW_DIR}/docker-compose.prod.yml" || { echo "${NEW_DIR} already has a stack" >&2; exit 1; }
mkdir -p "${NEW_DIR}"
cp "${OLD_DIR}/.env" "${NEW_DIR}/.env"

# The old compose file carries the old project name, so these address the old stack.
docker compose -f "${OLD_DIR}/docker-compose.prod.yml" exec -T db \
    pg_dump -U "${OLD}" -d "${OLD}" --no-owner --no-privileges --format=custom > "${NEW_DIR}/moved.dump"
test -s "${NEW_DIR}/moved.dump"
docker compose -f "${OLD_DIR}/docker-compose.prod.yml" down
EOF

scp docker-compose.prod.yml "${HOST}:${NEW_DIR}/docker-compose.prod.yml"

ssh "${HOST}" bash -s <<EOF
set -euo pipefail
cd "${NEW_DIR}"
# Only the database: api and client wait for the images deploy.sh pulls.
docker compose -f docker-compose.prod.yml up -d --wait db
docker compose -f docker-compose.prod.yml exec -T db \
    pg_restore -U cronotune -d cronotune --no-owner --no-privileges --exit-on-error < moved.dump
EOF

echo "==> Data moved. Next:"
echo "    ./deploy/deploy.sh <tag>   # starts api and client; the API applies the pending migrations"
echo "Once the site works, remove the old stack:"
echo "    ssh ${HOST} 'docker volume rm ${OLD}_pgdata && rm -rf ${OLD_DIR} ${NEW_DIR}/moved.dump'"
echo "To roll back instead: ssh ${HOST} 'cd ${NEW_DIR} && docker compose -f docker-compose.prod.yml down -v && docker compose -f ${OLD_DIR}/docker-compose.prod.yml up -d'"
