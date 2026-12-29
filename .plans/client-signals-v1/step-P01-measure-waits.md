# Step P01: measure waiting requests on the Consumption plan

**Depends on:** nothing.
**Container plan:** D3, A2, Steps.
**Approval needed:** yes. It creates a resource group with a storage account and a Function App in the
operator's subscription, and deletes that group at the end.

## Goal

D3 assumes what a waiting request costs and that a closed tab ends its wait. This step measures both on a
real Y1 app, before anything is built on it. It also checks two things that later steps need: that the shared
loop of A2 keeps running next to the requests, and that the `ARRAffinity` cookie identifies an instance (P10).

## Files

| File | Change |
|---|---|
| `.plans/client-signals-v1/spike/app/**` | exists: a small Functions app. Commit it |
| `.plans/client-signals-v1/spike/client/load.mjs` | exists: the load script. Commit it |
| `.plans/client-signals-v1/P01-results.md` | new: the results |
| `.plans/client-signals-v1.md`, `.plans/client-signals-v1-progress.md`, and in `.plans/client-signals-v1/` the README, the steps and `checks/latency.mjs` | commit them with this step if they are not committed yet |

The app has `GET /api/wait` (waits 30 seconds, or until the client leaves) and `GET /api/stats`. Both need
the function key. The app compiles without warnings; it has not been deployed.

## Tasks

### 1. Branch

```bash
git switch -c client-signals-v1
```

### 2. Create and deploy

```bash
RG=signal-spike; LOC=westeurope; SUFFIX=$(date +%m%d%H%M)
APP=signal-spike-$SUFFIX; ST=signalspike$SUFFIX
az group create -n $RG -l $LOC -o none
az storage account create -n $ST -g $RG -l $LOC --sku Standard_LRS -o none
az functionapp create -n $APP -g $RG --storage-account $ST --consumption-plan-location $LOC \
  --os-type Windows --functions-version 4 --runtime dotnet-isolated --runtime-version 9 \
  --disable-app-insights true -o none
az resource update -g $RG -n $APP --resource-type Microsoft.Web/sites --set properties.clientAffinityEnabled=true -o none
(cd .plans/client-signals-v1/spike/app && func azure functionapp publish $APP --dotnet-isolated)
export SPIKE_KEY=$(az functionapp keys list -n $APP -g $RG --query functionKeys.default -o tsv)
BASE=https://$APP.azurewebsites.net
curl -s -H "x-functions-key: $SPIKE_KEY" "$BASE/api/stats"    # prints {"instance":"...","active":0,...}
```

Shell variables do not survive between tool calls: set `RG`, `APP`, `BASE` and `SPIKE_KEY` again in every
call. Never write the key to a file.

### 3. Does a closed tab end its wait?

```bash
node .plans/client-signals-v1/spike/client/load.mjs $BASE abort     # half a minute; 3 minutes when aborts do not arrive
```

Good: 5 rounds print `aborted after` about 5000 ms. Bad: `completed after` about 30000 ms.

### 4. Cost and scale-out

Run these in the background, one after the other. The runs must not overlap, because the metrics are per
minute for the whole app; the pauses keep them apart. Together they take about 27 minutes.

```bash
L=.plans/client-signals-v1/spike/client/load.mjs
node $L $BASE waits 1 5  > /tmp/w1.json;  sleep 180
node $L $BASE waits 10 5 > /tmp/w10.json; sleep 180
node $L $BASE waits 50 5 > /tmp/w50.json; sleep 180
node $L $BASE waits 150 3 > /tmp/w150.json
```

The run with 150 clients is for P10: does the app scale out at that number? By default one instance of a
Consumption app handles 100 requests at a time, so waits also use up that room.

About 5 minutes after the last run, read the billing metrics. Execution units are MB-milliseconds:

```bash
ID=$(az functionapp show -n $APP -g $RG --query id -o tsv)
for f in w1 w10 w50; do
  F=$(cygpath -m /tmp/$f.json)
  S=$(node -p "JSON.parse(require('fs').readFileSync('$F')).startedAt")
  E=$(node -p "new Date(Date.parse(JSON.parse(require('fs').readFileSync('$F')).endedAt)+60000).toISOString()")
  echo "$f $(MSYS_NO_PATHCONV=1 az monitor metrics list --resource "$ID" --metric FunctionExecutionUnits FunctionExecutionCount \
    --interval PT1M --aggregation Total --start-time $S --end-time $E \
    --query "value[].{m:name.value, total:sum(timeseries[0].data[].total)}" -o json | tr -d '\n ')"
done
```

If a total is 0, wait 5 minutes and read again.

### 5. Write `P01-results.md`

Compute per run: `GB-s = FunctionExecutionUnits / 1,024,000` and
`GB-s per client per hour = GB-s / clients / minutes * 60`.

```markdown
# P01 results: waiting requests on the Consumption plan

Measured on <date>, West Europe, Y1, Windows, .NET 9 isolated.

| Clients | Minutes | Executions | GB-s | GB-s per client per hour | Instances | Ping median / max (ms) | Errors |
|---|---|---|---|---|---|---|---|

- **Closed tab:** <the five lines of task 3>.
- **Shared loop:** <ticks and longestGapMs per run>. Expected gap: about 250 to 300 ms.
- **ARRAffinity cookie:** <does each instance have its own single cookie value?>
- **Scale-out:** <number of clients at which a second instance appeared>.
- **Monthly cost of one tab, 176 hours:** <GB-s, and how many such tabs fit in the free 400,000 GB-s>.

**Decision:** <D3 confirmed, or D3 must be revisited and why>.
```

### 6. Decide

D3 is **confirmed** when both hold:

1. in all 5 rounds the wait ended within 7 seconds of its start, so within 2 seconds after the client left;
2. one client costs at most 1,800 GB-s per hour (the 512 MB that D3 assumes), and with 10 and with 50
   clients the cost per client is not higher than with 1.

Otherwise report `NEEDS_USER` with the table and do not start P02. Also report when the longest gap of the
loop is over 1,000 ms (it affects A2) or the cookie does not identify an instance (it affects the check in P10).

### 7. Clean up

List the group first. Delete it only when it holds nothing but this step's resources: the storage account,
the Function App and its plan.

```bash
az resource list -g $RG --query "[].{name:name, type:type}" -o table
az group delete -n $RG --yes
az group exists -n $RG    # prints false
```

## Verify

```bash
grep -c "Decision" .plans/client-signals-v1/P01-results.md    # prints 1
git status --short -- src clients infra                        # prints nothing
```

## Done when

- [ ] `P01-results.md` has all rows and a decision, and no key.
- [ ] The resource group is gone.
- [ ] The branch is pushed, and a draft pull request to `main` titled "Client signals" exists
      (`gh pr create --draft`), so that CI runs for the next steps. Do not merge it.

## Commit

```
P01: measured cost and behaviour of waiting requests on the Consumption plan
```
