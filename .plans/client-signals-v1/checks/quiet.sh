#!/usr/bin/env bash
# Check 7 of step P10: an app nobody uses runs nothing, and its database pauses. Asks Azure only, never the app.
#   bash quiet.sh <since, for example 2027-01-02T10:00:00Z>
# <since> is when the last page closed. Its first 10 minutes do not count: requests may still be ending then.
set -euo pipefail
since="$1"; app="${APP:-signalscheck-api}"; group="${GROUP:-SignalsCheck}"; db="${DB:-signalscheck}"
at() { date -u -d "$1" +%Y-%m-%dT%H:%M:%SZ; }
count() { # total executions between two times, or "none" when Azure has no data at all
  az monitor metrics list --resource "$app" --resource-group "$group" --resource-type Microsoft.Web/sites \
    --metric FunctionExecutionCount --aggregation Total --interval PT1M --start-time "$1" --end-time "$2" \
    --query "value[0].timeseries[].data[].total" -o tsv | tr -d '\r' | awk '{ n++; s += $1 } END { if (n) print s + 0; else print "none" }'
}
before="$(count "$(at "$since - 60 minutes")" "$since")"
from="$(at "$since + 10 minutes")"; now="$(at now)"
minutes=$(( ($(date -d "$now" +%s) - $(date -d "$from" +%s)) / 60 ))
after="$(count "$from" "$now")"
status="$(az sql db show -g ApplicationsShared -s pschop-db -n "$db" --query status -o tsv | tr -d '\r')"
echo "executions in the hour before: $before (more than 0, or the metric proves nothing)"
echo "executions in the $minutes quiet minutes: $after (0; at least 60 minutes)"
echo "database: $status (Paused)"
if [ "$before" != none ] && [ "$before" != 0 ] && [ "$after" = 0 ] && [ "$minutes" -ge 60 ] && [ "$status" = Paused ]
then echo PASSED; else echo FAILED; exit 1; fi
