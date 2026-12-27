#!/bin/sh
# Browser tests against a fresh copy of the whole system on ports 8355 to 8357. Needs Docker, Node 22 and Google Chrome.
set -e
cd "$(dirname "$0")"
export PORTAL_PORT=8355 ERP_PORT=8356 DB_PORT=8357 SYNC_EVERY_SECONDS=1 STALE_AFTER_SECONDS=4
dc() { docker compose -f compose.yaml -f compose.e2e.yaml "$@"; }
trap 'dc down -v >/dev/null 2>&1' EXIT
trap 'exit 130' INT TERM
dc down -v >/dev/null 2>&1
dc up --build --wait --quiet-pull >/dev/null
# In a subshell: the cleanup needs the compose files of this folder.
(
  cd web
  [ -d node_modules ] || npm ci --no-fund --no-audit
  npx playwright test "$@"
)
