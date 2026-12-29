#!/usr/bin/env bash
# Is the management app healthy on this version? Reads three public addresses; tries for up to 5 minutes, because the
# app starts cold and its database may be paused.
#   bash management-health.sh 0.4.0     after the deployment of P10
#   bash management-health.sh 0.3.0     after a rollback
set -uo pipefail
version="$1"
base=https://psmanagement-api.azurewebsites.net
end=$((SECONDS + 300))
while :; do
  health="$(curl -s -m 30 "$base/api/health")"
  if [[ "$health" == *'"status":"ok"'* && "$health" == *"\"version\":\"$version."* && "$health" == *'"database":"ok"'* ]]; then break; fi
  if [ $SECONDS -ge $end ]; then echo "last answer: ${health:0:200}"; echo "UNHEALTHY"; exit 1; fi
  sleep 10
done
echo "health: $health"
bad=0
page="$(curl -s -m 30 -o /dev/null -w '%{http_code}' "$base/")"
[ "$page" = 200 ] || bad=1
echo "front page: HTTP $page (200)"
if [ "$version" != 0.3.0 ]; then
  wait="$(curl -s -m 40 -o /dev/null -w '%{http_code}' "$base/api/signals/wait?topic=tasks:")"
  [ "$wait" = 401 ] || bad=1
  echo "wait endpoint without a token: HTTP $wait (401)"
  signals="$(curl -s -m 30 "$base/configuration.json" | grep -oE '"signals":\{[^}]*\}')"
  [ "$signals" = '"signals":{"enabled":false}' ] || bad=1
  echo "configuration: ${signals:-no signals section} (\"signals\":{\"enabled\":false})"
fi
[ $bad = 0 ] && echo "HEALTHY" || { echo "UNHEALTHY"; exit 1; }
