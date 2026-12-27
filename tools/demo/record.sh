#!/bin/sh
# Starts a fresh copy of the system with its normal settings next to a running demo, records a take and removes the copy again.
# PYTHON must be one with Playwright; build.py needs imageio-ffmpeg as well, and sheet.py Pillow.
set -e
cd "$(dirname "$0")/../.."
[ -n "$1" ] || { echo "usage: tools/demo/record.sh var/takes/take1"; exit 1; }
export PORTAL_PORT=8355 ERP_PORT=8356 DB_PORT=8357
dc() { docker compose -f compose.yaml -f compose.e2e.yaml "$@"; }
trap 'dc down -v >/dev/null 2>&1' EXIT
dc down -v >/dev/null 2>&1
dc up --build --wait >/dev/null 2>&1
"${PYTHON:-python3}" tools/demo/record.py "$1"
