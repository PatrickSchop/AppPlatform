# Step P10: release 0.4.0 and verify on a deployed app

**Depends on:** P09.
**Container plan:** D8, D9, D10, Steps (P10), Verification.
**Approval:** given in advance (D10) for exactly what this document describes. No part needs a person.

## Goal

Version 0.4.0 of the NuGet and npm packages is published, and an app generated from the published template
passes the checks of the container plan. The management app runs 0.4.0 with signals off.

## Who does what

Executors do not commit and do not use `gh`; the publisher does both. This step therefore needs the publisher several
times, not once at the end. Plan the runs in this order. An executor run takes at most 15 minutes, one command at most 10:

| Run | Role | Part | Starts when |
|---|---|---|---|
| 1 | executor | A1, A2 | P09 is done |
| 2 | publisher | A3: commit, push the branch, CI | run 1 is complete |
| 2b | executor | the self-test of C3 against the final client, before anything is deployed | run 2 is complete and CI is green |
| 2c | code reviewer | the one final code review of the whole plan (`runs/FINAL/`); no second one follows after run 11 | run 2b passed |
| 3 | publisher | A4: push to `main`, deployment | the review has no open `must` |
| 4 | executor | A5: is the management app healthy; check 8 | the deployment ended, also when it failed |
| 5 | publisher | B: release | run 4 printed `HEALTHY`, 0 tables and `PASSED`, and both workflows of run 3 succeeded on `main` |
| 6 | executor | C1 to C3: generate and build the app | the packages are published |
| 7 | executor | C4 to C8: Azure, settings, deployment | run 6 is complete |
| 8 | executor | checks 1 to 5 | run 7 is complete |
| 9 | executor | check 6, and the start of check 7 | run 8 is complete |
| – | **controller** | **waits 90 minutes** (check 7) | run 9 is complete |
| wait-a, b, c | executor, status reviewer, publisher | repair T1 to T3 as 0.4.1 on the branch `fix-0.4.1`; no `az`, no `curl`, no call to the app | during the wait |
| 10a | executor | check 7 | the wait is over |
| 10b | executor | proof of T3: `--migrate` with the repair against the verification database | 10a `PASSED` |
| 10c | executor | part D | 10b is complete |
| 11 | status reviewer, then publisher | "Verify"; last commit | run 10 is complete |

The final review comes before A4 (planner, 2026-12-29): a `must` found there costs one commit, after the release it
costs a 0.4.1 and a second deployment. A `must` is repaired by an executor, CI runs again, and a status reviewer checks
only the repair. A product change after B is reviewed as part of 0.4.1.

Runs 6 and 7 found three defects outside the signals code (T1 to T3, see the progress file). The repair stays off
`client-signals-v1`, because the last push of run 11 brings that branch to `main`. D10 does not cover 0.4.1: pushing
`fix-0.4.1` to `main` and the release `v0.4.1` need the operator's approval.

If run 4 finds the management app unhealthy, "Rollback" comes next, and nothing is published.

## Rules for every run

- Work in Git Bash from the repository root, unless a command says otherwise.
- Never print or save a token, an object id, a tenant id, a subscription id or an email address. The scripts in
  `.plans/client-signals-v1/checks/` keep them out of their output: use the scripts, and do not repeat their inner `az`
  commands by hand. Give every `az` command that creates or changes something `-o none`.
- Never touch `scratchapp-api`, `stockanalysis-api` or their databases. Change no Entra app registration.
- Do not change the app settings of `psmanagement-api`. `backgroundTasks__checkSchedule` stays there although 0.4.0 does
  not use it: the timer of 0.3.0 needs it, and a rollback brings that version back.
- Set these at the start of every shell command that uses them, because variables do not survive between commands. Both
  tenant ids are made up.

  ```bash
  B=https://signalscheck-api.azurewebsites.net
  T1=11111111-1111-1111-1111-111111111111; T2=22222222-2222-2222-2222-222222222222
  K=.plans/client-signals-v1/checks
  W="$(cygpath -m "$LOCALAPPDATA")/Temp/signalscheck"      # the generated app, outside the repository
  ```

### The check scripts

All are in `.plans/client-signals-v1/checks/`. Do not change them during a run. If one does not fit the finished code,
report what differs.

| Script | Does |
|---|---|
| `management-health.sh <version>` | is the management app healthy on that version |
| `app-settings.sh` | writes sign-in settings and the config directory to the verification app |
| `sql/` | connects to a database with the `az` sign-in and creates the user of the app |
| `run.sh <script> ...` | runs one of the next three with a fresh token |
| `latency.mjs`, `tenants.mjs`, `browser.mjs` | checks 1 to 6 and 8 |
| `quiet.sh <since>` | check 7 |
| `app/CheckApp.cs` | copied into the verification app: the 20-second task, and a header that names the instance |
| `self-test.mjs` | tests `latency.mjs`, `tenants.mjs` and `browser.mjs` against a fake server |

`browser.mjs` opens the deployed front-end in headless Chrome. It removes the `auth` section from `/configuration.json`
on its way to the page, so no sign-in starts, and adds the token to the page's API requests. Everything else on the page
is what was deployed.

## Files

| File | Change |
|---|---|
| `Directory.Build.props` | `VersionPrefix` 0.4.0 |
| `package.json` of `clients/app-client`, `clients/app-client-angular` and `clients/app-client-react` | `version` 0.4.0; in the last two also the peer range of `@patrickschop/app-client`: `^0.4.0` |
| `clients/package-lock.json` | through `npm install --prefix clients --package-lock-only` |
| `templates/content/tinyapp/.template.config/template.json` | the `defaultValue` `0.3.0` becomes `0.4.0` |
| `templates/content/tinyapp/WebApp/package.json` | through `bash starters/sync-to-template.sh` |
| `docs/versioning.md` | release notes |
| `docs/signals.md` | three additions, see A1 |

Commit b40bd56 did the same for 0.3.0; `git show b40bd56` is the pattern.

## Part A: release commit and `main`

**A1 (executor).** Make the changes above. In `docs/versioning.md`, before `### 0.3.0`:

```markdown
### 0.4.0

Adds signals: a front-end hears within about a second that something changed ([signals.md](signals.md)). They are
off by default, and an app that does not use them gets no table.

**Breaking:**
- The packages need .NET 10 and Entity Framework Core 10. Set `TargetFramework` to `net10.0`, and raise pinned 9.x
  versions of Entity Framework Core and `Microsoft.AspNetCore.Authentication.JwtBearer` to 10.0.16 or later.
- `GET /api/tasks*` no longer runs tasks; `POST /api/tasks/check` does. The 0.4.0 clients call it. A front-end
  on an older client package never starts its tasks, so update the NuGet and npm packages together.
- The task timer (`ScheduledTaskCheck`) is gone. Tasks run only while someone uses the app. Remove the package
  `Microsoft.Azure.Functions.Worker.Extensions.Timer`, unless the app has its own timer, and the setting
  `backgroundTasks__checkSchedule`.

**Also changed:**
- When the server refuses the selected tenant, the client reads the user's tenants again, with a growing pause between
  tries. `onErrorCode` of `ApiClient` gets the request headers as a third argument.
- `MultiTenantSample` no longer lists `CheckTasks` under `authentication:anonymousFunctions`. Remove it from an app that
  copied it: the client sends its token.

**To turn signals on in an existing app:** before you deploy code that registers a topic, add two app settings:
`signals__enabled` = `true` and `signals__tableServiceUri` = `https://<app>storage.table.core.windows.net`. The app
creates the table itself. Deploying `infra/app.bicep` again with `signalsEnabled=true` also works, but it replaces all
app settings: pass the app's own parameters, and set again every setting that was added by hand.

An app does not start when it registers a topic while signals are off, or when signals are on with a missing or invalid
storage setting or table name. The error names the setting.
```

In `docs/signals.md`, in three table rows:
- `| Azure | ...`, at the end of the second cell: ` For an existing app, set these two settings by hand instead: deploying the bicep again replaces all app settings.`
- `tableServiceUri`, at the end of the last cell: `; not together with connectionString`
- `tableName`, at the end of the last cell: `; not tables, which Azure reserves`

**A2 (executor).** Run the .NET block, the client block and `bash templates/test-template.sh` (the last one in the
background, with its output in a file). All must pass, with the test counts of P09. Then:

```bash
git diff --stat      # of the product files, only those in the table above
grep -rn '0\.3\.0' Directory.Build.props clients/*/package.json templates/content/tinyapp/.template.config templates/content/tinyapp/WebApp/package.json    # prints nothing
```

**A3 (publisher).** Commit with the message `P10: release 0.4.0`, push the branch and wait for the `CI` run of the pull
request, as in every step. Stage files by name; `.plans/writer-skill-review.md` stays out.

**A4 (publisher).** First write down the deployment to go back to. Then bring the commits to `main` without a merge
commit. The push deploys the management app to production.

```bash
gh run list --workflow management-deploy.yaml --branch main --status success --limit 1 --json databaseId,headSha,createdAt
# put databaseId and headSha in the report as OLD_RUN and OLD_SHA
git fetch origin && git merge-base --is-ancestor origin/main client-signals-v1 && echo ok    # ok
gh api repos/PatrickSchop/AppPlatform/environments/prod --jq '[.protection_rules[].type]'    # must not contain "required_reviewers"
git push origin client-signals-v1:main
gh run list --branch main --commit "$(git rev-parse HEAD)" --json databaseId,workflowName,event,status    # after some seconds: CI and Deploy Management, both event "push"
gh run watch <id of Deploy Management> --exit-status
gh run watch <id of CI> --exit-status
```

If `prod` has required reviewers, do not push: `NEEDS_USER`. If `gh run watch` reaches the command limit, run it again;
the template job alone may take 20 minutes.

If the second command does not print `ok`, someone changed `main`: do not push. Report it; the planner has the branch
rebased and CI repeated. If a workflow fails, report the failing job and its last lines. Run 4 follows in either case,
because a deployment that failed half-way may or may not have replaced the app.

**A5 (executor).** The first command tries for up to 5 minutes. The other two are check 8. All three only read.

```bash
bash $K/management-health.sh 0.4.0      # last line: HEALTHY
T=$(az storage table list --account-name psmanagementstorage --auth-mode login --query "[].name" -o tsv) && echo "tables named signals: $(echo "$T" | tr -d '\r' | grep -cx signals)"    # 0; no line at all means the command failed
node $K/browser.mjs management https://psmanagement-api.azurewebsites.net      # about 100 seconds; last line: PASSED
```

`browser.mjs management` runs the deployed front-end but answers its API requests itself: the `az` user need not be a
registered user of the management app, and no request reaches the production API. It proves that the task list is read
every 30 seconds and that nothing calls `signals/wait`.

If the second command prints no count, the `az` user may lack a data role. Use this management read instead, and do not
type or print the subscription id (`az` fills it in):

```bash
T=$(az rest --method get --url "/subscriptions/{subscriptionId}/resourceGroups/Management/providers/Microsoft.Storage/storageAccounts/psmanagementstorage/tableServices/default/tables?api-version=2023-01-01" --query "value[].name" -o tsv) && echo "tables named signals: $(echo "$T" | tr -d '\r' | grep -cx signals)"    # 0
```

No count from either: `BLOCKED`; do not assume 0.

- `UNHEALTHY`, or `FAILED` from the browser: do not publish. First run `management-health.sh 0.3.0`, which tells whether
  the old version still runs. If it prints `HEALTHY`, nothing was replaced: no rollback; the planner reads the failure of
  the workflow and plans a fix on the branch. Otherwise go to "Rollback".
- The workflow failed, but the app is healthy on 0.4.0: do not publish until the planner has read the failure.

### Rollback

It deploys the previous version again, back-end and front-end, with the workflow that deployed it before. The plan
changes no table and no setting of the management app, so nothing else has to go back. `main` keeps the new commits;
nothing deploys them until the next push that touches the app.

1. **Publisher:** repeat the old deployment. `OLD_RUN` and `OLD_SHA` are in the report of run 3.

   ```bash
   gh run rerun <OLD_RUN> && sleep 10 && gh run watch <OLD_RUN> --exit-status
   ```

   GitHub refuses this for a run older than 30 days. Then start the workflow on the old commit instead:

   ```bash
   git push origin <OLD_SHA>:refs/heads/rollback-0.3.0
   gh workflow run management-deploy.yaml --ref rollback-0.3.0 && sleep 10
   gh run list --workflow management-deploy.yaml --branch rollback-0.3.0 --limit 1 --json databaseId
   gh run watch <that id> --exit-status
   git push origin --delete rollback-0.3.0
   ```

2. **Executor:** `bash .plans/client-signals-v1/checks/management-health.sh 0.3.0`.
   - `HEALTHY`: record it in the progress file. The planner plans a fix on the branch, and P10 starts again at run 1.
     0.4.0 has not been published, so the version stays 0.4.0. Keep the first `OLD_RUN` and `OLD_SHA`.
   - `UNHEALTHY`: **stop and ask the user** (D10). Report the last answer of the script and the ids of both runs.

Step 1 was not tried while planning, because trying it deploys.

## Part B: publish (publisher)

Only after run 4 passed completely. This cannot be undone.

```bash
git fetch origin && [ "$(git rev-parse origin/main)" = "<SHA pushed in run 3>" ] && echo same    # same; otherwise stop
gh release create v0.4.0 --target <SHA pushed in run 3> --title "0.4.0" --notes "Needs .NET 10. Signals; reading tasks no longer runs them; no task timer. See docs/versioning.md."
gh run list --workflow publish.yaml --event release --limit 1 --json databaseId,status,displayTitle,createdAt      # after some seconds: 0.4.0, created just now
gh run watch <id> --exit-status      # success
```

If the workflow fails after some packages were pushed, do not delete anything. The NuGet push skips packages that exist,
but `npm publish` does not. Report which packages exist; the planner decides.

## Part C: the verification app (executor)

It runs with `DEV_ENVIRONMENT=development` and the `config` tenant directory, so it needs no entry in the production
registry.

**C1. Generate** from the published packages, with a template folder of its own so that the machine keeps no
template. `$W` must not exist yet; if an earlier attempt left it, use another name in all runs.

```bash
npm view @patrickschop/app-client@0.4.0 version --registry https://npm.pkg.github.com      # 0.4.0
ls "$W" 2>/dev/null | head      # prints nothing
mkdir -p "$W"
dotnet new install PS.AppPlatform.Templates@0.4.0 --debug:custom-hive "$W/hive"
dotnet new tinyapp -n SignalsCheck -o "$W/app" --tenancy multi --frontend angular --azure-app-name signalscheck \
  --platform-version 0.4.0 --skipRestore true --debug:custom-hive "$W/hive"
```

In `$W/app/nuget.config`, delete the element `<packageSourceCredentials>` with everything in it. It holds placeholders
that hide the working sign-in of this machine for the source `github`.

**C2. Turn signals on** by following the section "Signals (off by default)" of the generated `README.md`, items 2, 3, 4
and 6, for the topic `items`. If the text is not enough to do this, that is a finding: record it, and use the code here.
The result must be:

- `Api/Topics.cs`:

  ```csharp
  using PS.AppPlatform.Signals;

  namespace SignalsCheck.Api;

  public static class Topics
  {
      public static readonly SignalTopic Items = new("items", SignalScope.Tenant);
  }
  ```

- `AppServiceBuilder.cs`: `using PS.AppPlatform.Signals;`, and `services.AddSignalTopic(Topics.Items);` after
  `services.AddScoped<ItemsEndpoints>();`.
- `Api/ItemsEndpoints.cs`: `using PS.AppPlatform.Signals;`, the constructor parameter `ISignalPublisher signals`, and in
  `CreateAsync`, after `SaveChangesAsync`: `await signals.RaiseAsync(Topics.Items, ct);`.
- `WebApp/src/app/pages/example/example.component.ts`: `onServerSignal` in the import from
  `@patrickschop/app-client-angular`, and before `async ngOnInit()`:

  ```typescript
  constructor() {
    onServerSignal('items', () => void this.ngOnInit());
  }
  ```

Then add what only the checks need:

- `cp $K/app/CheckApp.cs "$W/app/"`
- `AppServiceBuilder.cs`, in `RegisterBackgroundTasks`: `tasks.AddBackgroundTask<SlowTaskHandler>("wordcount");`, the task
  type the example page starts.
- `Program.cs`: `builder.ConfigureFunctionsWebApplication().UsePlatform()` gets `.UseMiddleware<CheckInstanceMiddleware>()`
  behind it.

`CheckInstanceMiddleware` puts a random id, made up when the instance starts, in the header `X-Check-Instance`. Azure
sends no `ARRAffinity` cookie on this plan (`P01-results.md`), so this is how check 1 tells instances apart.

**C3. Build,** both at the same time, and pack without the development settings: these point to LocalDB and Azurite, and
a `signals:connectionString` next to `signals__tableServiceUri` stops the host.

```bash
(cd "$W/app" && dotnet publish -c Release -o "$W/publish" > "$W/publish.log" 2>&1; echo "publish exit=$?") &
(cd "$W/app/WebApp" && npm install > "$W/npm.log" 2>&1 && npm run build >> "$W/npm.log" 2>&1; echo "web exit=$?") &
wait      # both exit=0
rm "$W/publish/appsettings.development.json"
(cd "$W/publish" && /c/Windows/System32/tar.exe -a -c -f ../app.zip * .azurefunctions)
/c/Windows/System32/tar.exe -tf "$W/app.zip" | tr -d '\r' | grep -cxE "host.json|functions.metadata|SignalsCheck.dll"      # 3
ls "$W/app/WebApp/dist/WebApp/browser/index.html"
grep '"version"' "$W"/app/WebApp/node_modules/@patrickschop/app-client*/package.json      # 0.4.0, twice
```

Then test the check scripts against this front-end. The self-test takes about a minute and uses no Azure:

```bash
(npm ci --prefix clients && npm run build --prefix clients --workspace @patrickschop/app-client --workspace @patrickschop/app-client-angular \
  && npm ci --prefix apps/Management/WebApp && npm run build --prefix apps/Management/WebApp) > "$W/management.log" 2>&1; echo "exit=$?"      # exit=0
node $K/self-test.mjs "$W/app/WebApp/dist/WebApp/browser" apps/Management/WebApp/dist/WebApp/browser      # last line: all 13 cases as expected
```

**C4. Provision.** The name must be free: `az group exists -n SignalsCheck` prints `false`, and
`az sql db list -g ApplicationsShared -s pschop-db --query "[].name" -o tsv` does not list `signalscheck`. If one exists
and the progress file does not say that an earlier run of P10 created it, stop and report `NEEDS_USER`.

```bash
az group create -n SignalsCheck -l westeurope -o none
az deployment group create -g SignalsCheck -n app --template-file infra/app.bicep \
  --parameters appName=signalscheck sqlFreeOffer=true signalsEnabled=true -o none; echo "exit=$?"      # exit=0
```

The free offer has room: on 2026-12-29 the shared server, the only one in the subscription, had three free databases, and
the offer allows ten. If the deployment still fails with an error about the free offer or its limit, repeat the second
command with `sqlSkuName=GP_S_Gen5_1` in place of `sqlFreeOffer=true`. That database costs money while it is awake, also
pauses after 60 minutes, and is deleted in part D. Any other error: report it.

**C5. Database user.** The `az` user is the Entra admin of the server, and could connect from this machine on 2026-12-29.

```bash
dotnet run --project $K/sql -- pschop-db signalscheck id-signalscheck
# connected; may create users: yes; roles of the identity: db_datareader, db_datawriter, db_ddladmin
```

Only if it prints `FAILED (error 40615)`, the firewall does not know this machine's address. Open it for this address,
run the command again, and delete the rule in part D:

```bash
IP=$(curl -s https://api.ipify.org); az sql server firewall-rule create -g ApplicationsShared -s pschop-db -n signalscheck --start-ip-address "$IP" --end-ip-address "$IP" -o none
```

**C6. App settings.** `bash $K/app-settings.sh` prints `settings written`. It also sets
`AZURE_FUNCTIONS_ENVIRONMENT=Staging`: without it Azure runs the app as `Production`, where the config directory refuses to
start, whatever `DEV_ENVIRONMENT` says.

**C7. Migrate, then deploy.** Exit code 3 of the migration means the database is not ready: wait 20 seconds and repeat, at
most 8 times.

```bash
(cd "$W/publish" && database__connectionString="Server=tcp:pschop-db.database.windows.net,1433;Database=signalscheck;Encrypt=True;" \
  database__useManagedIdentity=true azureIdentity__type=azureCli dotnet exec SignalsCheck.dll --migrate > "$W/migrate.log" 2>&1; echo "exit=$?")      # exit=0
az functionapp deployment source config-zip -g SignalsCheck -n signalscheck-api --src "$W/app.zip" -o none 2>/dev/null; echo "exit=$?"      # exit=0
az storage blob upload-batch --account-name signalscheckstorage --auth-mode key --destination web-signalscheck \
  --source "$W/app/WebApp/dist/WebApp/browser" --overwrite -o none 2>/dev/null; echo "exit=$?"      # exit=0
```

`--auth-mode key` is needed: the `az` user is owner of the subscription, which gives the right to read the account key but
not to write blobs directly. `az` reads the key itself and does not print it.

**C8. Does it run?**

```bash
curl -s --retry 20 --retry-delay 10 --retry-all-errors --fail $B/api/health      # "status":"ok","version":"0.4.0.0"
curl -s -o /dev/null -D - $B/api/health | grep -i x-check-instance               # an id of 8 characters
curl -s $B/configuration.json | grep -o '"signals":{[^}]*}'                       # "signals":{"enabled":true}
curl -s -o /dev/null -w "%{http_code}\n" $B/                                      # 200
```

If the health check keeps failing, count the functions with
`az functionapp function list -g SignalsCheck -n signalscheck-api --query "length(@)"` (more than 0), and check the names,
never the values, of the app settings: `az functionapp config appsettings list ... --query "[].name" -o tsv`.

### Checks

Every script prints what it saw and ends with `PASSED` or `FAILED`. Copy these lines to the report.

| # | Check | Command | Time | Passes when |
|---|---|---|---|---|
| 1 | Two instances | `bash $K/run.sh latency.mjs $B $T1 10` | 2 to 8 min | at least 95 of 100 changes arrive within 1 second at a client on **another** instance |
| 2 | Progress | `bash $K/run.sh browser.mjs progress $B $T1` | 30 s | the page shows at least 5 percentages between 0 and 100 |
| 3, 4 | Other tenant, made-up tenant | `bash $K/run.sh tenants.mjs $B $T1 $T2` | 35 s | a wait in T2 ends with 204 while T1 changes; a made-up tenant gets 403 `tenant_forbidden` |
| 5 | Idle tab | `bash $K/run.sh browser.mjs idle $B $T2` | 6 min | waiting stops 5 minutes after the last activity; items, tasks and the wait are requested within 2 seconds of the return |
| 6 | Left task | `bash $K/run.sh browser.mjs left $B $T1` | 3 min | the task is still `New` after 2 minutes, and completes once a page opens |
| 7 | Nothing runs unused | see below | 90 min | no executions, and the database is `Paused` |
| 8 | Management, signals off | done in A5 | | no `signals` table; tasks read by polling; no call to the wait endpoint |

**Run 8:** check 1 first, alone. Then checks 2, 3 and 4, and 5, all at the same time in the background, each with its
output in a file under `$W`. They do not disturb each other: only T1 changes, and the idle page is in T2. If check 1 took
so long that check 5 does not fit in the 15 minutes, the planner gives check 5 a run of its own.

- **Check 1** proves the two instances itself: each answer carries the id of the instance that gave it, and a try counts
  only when the waiting client's answer has another id than the answer to the change. P01 saw 10 clients spread over
  5 instances. If it ends with `Only … tries crossed instances`, run it once more with 20 clients.
- A script that prints `az gave no token` or `HTTP 401` says nothing about signals: solve that first.

**Run 9:** check 6, alone. A page open in any tenant would start the task. When it has passed, all pages are closed.
Record the time for check 7, in the report too:

```bash
mkdir -p .plans/client-signals-v1/runs/P10
date -u +%Y-%m-%dT%H:%M:%SZ | tee .plans/client-signals-v1/runs/P10/quiet-since.txt
```

**Check 7: the controller waits, no sub-agent.** An executor run is too short. The controller starts this with
`run_in_background: true` and `timeout: 6000000`, and goes on when it is notified:

```bash
sleep 5400
```

During this time nobody may call the app, not even its health endpoint, which opens the database. The controller starts no
other run of P10. The database pauses after 60 minutes without connections; the rest is margin for requests that were
still ending and for metrics that arrive late.

**Run 10** starts with the result. It asks Azure, not the app:

```bash
bash $K/quiet.sh "$(cat .plans/client-signals-v1/runs/P10/quiet-since.txt)"      # last line: PASSED
```

If only the database is still `Online`, or a count is `none`, the controller waits 30 minutes more (`sleep 1800`) and
run 10 is repeated once. Executions above 0 are a failed check.

**If a check fails,** record its output and do not clean up yet. The planner decides whether the check or the product is
wrong. Published packages stay; a fix of the product becomes 0.4.1, through parts A to C again. When the attempt limit is
reached: do part D, then report `NEEDS_USER`.

## Part D: clean up (executor)

List first. The group must hold only what `infra/app.bicep` creates: one identity, one storage account, one plan and one
Function App. The database must have been created by C4. If anything else is there, stop and report `NEEDS_USER`.

```bash
az resource list -g SignalsCheck --query "[].{name:name, type:type}" -o table
az sql db show -g ApplicationsShared -s pschop-db -n signalscheck --query "{name:name, created:creationDate}" -o table
```

Then delete exactly these. The last line is only for a firewall rule made in C5:

```bash
az sql db delete -g ApplicationsShared -s pschop-db -n signalscheck --yes -o none
az group delete -n SignalsCheck --yes      # takes some minutes
az sql server firewall-rule delete -g ApplicationsShared -s pschop-db -n signalscheck -o none
```

Delete the folder `$W`. Record the eight results in the progress file and set the status of the container plan to
complete. Write no ids.

## Verify

Status reviewer:

```bash
az group exists -n SignalsCheck      # false
az sql db list -g ApplicationsShared -s pschop-db --query "[?name=='signalscheck'].name" -o tsv      # nothing
az sql server firewall-rule list -g ApplicationsShared -s pschop-db --query "[?name=='signalscheck'].name" -o tsv      # nothing
bash .plans/client-signals-v1/checks/management-health.sh 0.4.0      # HEALTHY
```

**Publisher,** last: commit `.plans/` on the branch and bring it to `main`. This push touches only `.plans/`, so it
deploys nothing.

```bash
git push origin client-signals-v1 && git push origin client-signals-v1:main
git fetch origin && git diff --stat origin/main      # prints nothing
```

## Done when

- [x] 0.4.0 is on GitHub Packages, NuGet and npm.
- [x] The management app is healthy on the new version.
- [x] All eight checks passed and are recorded.
- [x] The verification app, its database, and a firewall rule if there was one, are gone.

## Commits

```
P10: release 0.4.0
```

and after part D:

```
P10: client-signals-v1 complete; deployed verification recorded
```
