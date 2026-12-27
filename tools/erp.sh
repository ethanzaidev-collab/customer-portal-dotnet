#!/bin/sh
# Plays the ERP's part in the demo. Order numbers are in the portal.
#   tools/erp.sh mode down         normal, slow, error, down, cut, webpage
#   tools/erp.sh ship 12400102     ship what has not left yet
#   tools/erp.sh delay 12400105 6  move the confirmed dates by so many days
#   tools/erp.sh cancel 12400105 10
set -e
base="http://127.0.0.1:${ERP_PORT:-8351}/stand-in"
case "$1" in
  mode) curl -sS -X POST "$base/mode/$2" ;;
  ship) curl -sS -X POST "$base/orders/$2/ship" ;;
  delay) curl -sS -X POST "$base/orders/$2/delay/$3" ;;
  cancel) curl -sS -X POST "$base/orders/$2/cancel/$3" ;;
  *) sed -n '2,7p' "$0"; exit 1 ;;
esac
