#!/bin/sh
# Starts a fresh copy of the system next to a running demo, takes the pictures and removes it again.
set -e
cd "$(dirname "$0")/.."
export PORTAL_PORT=8355 ERP_PORT=8356 DB_PORT=8357 SYNC_EVERY_SECONDS=3 STALE_AFTER_SECONDS=20
dc() { docker compose -f compose.yaml -f compose.e2e.yaml "$@"; }
trap 'dc down -v >/dev/null 2>&1' EXIT
dc down -v >/dev/null 2>&1
dc up --build --wait >/dev/null 2>&1
mkdir -p "${1:-docs/images}"
node tools/screenshots.mjs "${1:-docs/images}"
