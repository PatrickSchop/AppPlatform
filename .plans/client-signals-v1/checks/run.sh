#!/usr/bin/env bash
# Runs one check of step P10 with a fresh access token. The token goes only into the environment of that one process.
#   bash run.sh latency.mjs <base url> <tenant 1> 10
#   bash run.sh browser.mjs progress <base url> <tenant 1>
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
script="$1"; shift
audience="$(curl -sS --fail --retry 5 --retry-delay 5 --retry-all-errors https://psmanagement-api.azurewebsites.net/configuration.json \
  | grep -oE 'api://[0-9a-f-]{36}' | head -1)"
[ -n "$audience" ] || { echo "no API audience in the configuration of the management app"; exit 2; }
APP_TOKEN="$(az account get-access-token --resource "$audience" --query accessToken -o tsv 2>/dev/null | tr -d '\r\n')" || true
[ -n "$APP_TOKEN" ] || { echo "az gave no token for the API"; exit 2; }
export APP_TOKEN
exec node "$here/$script" "$@"
