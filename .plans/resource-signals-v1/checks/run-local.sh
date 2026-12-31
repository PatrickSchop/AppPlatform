#!/usr/bin/env bash
# Checks the resource signals of the sample on a host that already runs.
#   bash .plans/resource-signals-v1/checks/run-local.sh [base url]
# The access token comes from Azure CLI and goes only into the environment of the node process.
# Neither the token nor the audience is printed.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(cd "$here/../../.." && pwd)"
settings="$root/samples/MultiTenantSample/local.settings.json"
base="${1:-http://localhost:7071}"

[ -f "$settings" ] || { echo "no $settings"; exit 2; }

audience="$(node -e '
const fs = require("fs");
const s = JSON.parse(fs.readFileSync(process.argv[1], "utf8"));
process.stdout.write(s.Values["authentication__azureEntraId__additionalAudiences__0"] || "");
' "$settings")"
[ -n "$audience" ] || { echo "no API audience in local.settings.json"; exit 2; }

APP_TOKEN="$(az account get-access-token --resource "$audience" --query accessToken -o tsv 2>/dev/null | tr -d '\r\n')" || true
[ -n "$APP_TOKEN" ] || { echo "az gave no token"; exit 2; }
export APP_TOKEN

exec node "$here/resource-signals.mjs" "$base"
