# Step P10: release 0.4.0 and verify on a deployed app

**Depends on:** P09.
**Container plan:** D8, Steps (P10), Verification.
**Approval needed:** yes, separately for each of these:

1. bringing the branch to `main`, which deploys the management app to production;
2. publishing the packages, which cannot be undone;
3. creating a verification app in Azure (Function App, storage account, a database on the shared SQL server),
   with a redirect URI in the shared SPA registration;
4. deleting all of that at the end.

The operator must sign in for part C.

## Goal

Version 0.4.0 of the NuGet and npm packages is published, and an app generated from the published template
passes the checks of the container plan. The management app runs 0.4.0 with signals off.

## Files

| File | Change |
|---|---|
| `Directory.Build.props` | `VersionPrefix` 0.4.0 |
| `package.json` of `clients/app-client`, `clients/app-client-angular` and `clients/app-client-react` | `version` 0.4.0; in the last two also the peer range of `@patrickschop/app-client`: `^0.4.0` |
| `clients/package-lock.json` | through `npm install --prefix clients --package-lock-only` |
| `templates/content/tinyapp/.template.config/template.json` | the `defaultValue` `0.3.0` becomes `0.4.0` |
| `templates/content/tinyapp/WebApp/package.json` | through `bash starters/sync-to-template.sh` |
| `docs/versioning.md` | release notes |

Commit b40bd56 did the same for 0.3.0; `git show b40bd56` is the pattern.

## Part A: release commit and `main`

**A1.** Make the changes above. In `docs/versioning.md`, before `### 0.3.0`:

```markdown
### 0.4.0

Adds signals: a front-end hears within about a second that something changed ([signals.md](signals.md)). They are
off by default, so an app that does not use them needs no change and gets no table.

**Breaking:**
- `GET /api/tasks*` no longer runs tasks; `POST /api/tasks/check` does. The 0.4.0 clients call it. A front-end
  on an older client package never starts its tasks, so update the NuGet and npm packages together.
- The task timer (`ScheduledTaskCheck`) is gone. Tasks run only while someone uses the app. Remove the package
  `Microsoft.Azure.Functions.Worker.Extensions.Timer`, unless the app has its own timer, and the setting
  `backgroundTasks__checkSchedule`.

**To turn signals on in an existing app:** deploy `infra/app.bicep` again with the app's own parameters plus
`signalsEnabled=true`, before the code that registers a topic. An app that registers a topic while signals are off, or
has them on without a storage setting, does not start; the error names the setting.
```

**A2.** Run the .NET block, the client block and `bash templates/test-template.sh`. All must pass. Commit, push
the branch and wait for CI.

**A3. Approval 1.** Bring the commits to `main` without a merge commit, and wait for both workflows:

```bash
git fetch origin && git merge-base --is-ancestor origin/main client-signals-v1 && echo ok    # prints ok; if not, rebase the branch and wait for CI again
git push origin client-signals-v1:main
gh run list --commit $(git rev-parse HEAD)     # CI and Deploy Management: success
curl -s https://psmanagement-api.azurewebsites.net/api/health     # status ok; retry for a minute
curl -s -o /dev/null -w "%{http_code}\n" "https://psmanagement-api.azurewebsites.net/api/signals/wait?topic=tasks:"   # 401
curl -s https://psmanagement-api.azurewebsites.net/configuration.json | grep -o '"signals":{[^}]*}'     # "signals":{"enabled":false}
```

If the management app is not healthy, report it at once and do not publish.

**A4. The management app with signals off** (check 8 below). It only reads. List the tables of its storage account;
if the sign-in may not list them, the operator does it in the portal:

```bash
T=$(az storage table list --account-name psmanagementstorage --auth-mode login --query "[].name" -o tsv) && echo "$T" | grep -cx signals    # prints 0; an error instead of a number is no result
```

The operator opens the management app with the network tab open and leaves it visible for 2 minutes: `api/tasks` is
read about every 30 seconds, and no request goes to `api/signals/wait`.

## Part B: publish

**Approval 2.**

```bash
gh release create v0.4.0 --target main --title "0.4.0" --notes "Signals; reading tasks no longer runs them; no task timer. See docs/versioning.md."
gh run list --workflow publish.yaml --limit 1      # success
npm view @patrickschop/app-client@0.4.0 version --registry https://npm.pkg.github.com     # prints 0.4.0
```

## Part C: the verification app

**Approval 3.** Generate the app outside the repository, from the published packages. It runs with
`DEV_ENVIRONMENT=development` and the `config` tenant directory, so it needs no entry in the production
registry. `docs/provisioning.md` has the details of each action; the choices are:

1. Generate:

   ```bash
   dotnet new install PS.AppPlatform.Templates@0.4.0
   dotnet new tinyapp -n SignalsCheck --tenancy multi --frontend angular --azure-app-name signalscheck --platform-version 0.4.0
   ```

2. Turn signals on by following the section "Signals (off by default)" of the generated `README.md`, items 1 to 4
   and 6, for the topic `items`: `Api/Topics.cs`, the registration in `AppServiceBuilder.cs`, the raise in
   `ItemsEndpoints.CreateAsync`, and in `WebApp/src/app/pages/example/example.component.ts` a constructor with
   `onServerSignal('items', () => void this.ngOnInit())`. If the text is not enough to do this, that is a
   finding: record it.
3. Add `Tasks/SlowTaskHandler.cs`, with the shape of `samples/SampleApp/Tasks/WordCountTaskHandler.cs` but without
   a database: for `i` from 1 to 20, `await Task.Delay(1000, ct)` and `await context.UpdateProgressAsync(i * 5)`;
   then `await context.CompleteAsync()`. Register it as `wordcount`, the task type the example page starts.
4. Provision: resource group `SignalsCheck`, and `infra/app.bicep` with
   `appName=signalscheck sqlFreeOffer=true signalsEnabled=true`.
   If the free offer has no room, use `sqlSkuName=GP_S_Gen5_1` instead: it pauses too, but it costs money while
   it runs. Create the database user (provisioning, step 3).
5. App settings: `DEV_ENVIRONMENT=development`, `tenancy__directory=config`, the sign-in settings of
   `docs/auth-setup.md`, and the directory in the shape of the generated `appsettings.development.json`, written
   as `tenancy__devDirectory__tenants__0__id` and so on: two tenants, and one user with the role `editor` in both.
   The operator enters their own oid and tid. Write no id to a file.
6. Migrate and publish. Delete `appsettings.development.json` from the publish output before deploying it: it points
   to LocalDB and Azurite, and a `signals:connectionString` next to `signals__tableServiceUri` stops the host. Upload `WebApp/dist/WebApp/browser` to the container `web-signalscheck`.
7. The operator adds the redirect URI `https://signalscheck-api.azurewebsites.net` to the SPA registration.
8. Make the affinity cookie available for check 1:
   `az resource update -g SignalsCheck -n signalscheck-api --resource-type Microsoft.Web/sites --set properties.clientAffinityEnabled=true`

### Checks

`T1` and `T2` are the two tenant ids. The token comes from
`az account get-access-token --resource api://<API client id> --query accessToken -o tsv`.

| # | Check | How | Pass |
|---|---|---|---|
| 1 | Two instances | `APP_TOKEN=<token> node .plans/client-signals-v1/checks/latency.mjs https://signalscheck-api.azurewebsites.net <T1> <clients>`, with the number under "Scale-out" in `P01-results.md` | prints `PASSED`: at least 95 of 100 within 1 second |
| 2 | Progress | Operator: example page, "Start background task" | the top bar moves during the 20 seconds, not only at the end |
| 3 | Other tenant | wait for `items` with `X-Tenant-Id: <T2>` and its current version; meanwhile add an item in T1 | 204 after 30 seconds |
| 4 | Forged tenant | the same wait with a random GUID as tenant | 403 `tenant_forbidden` |
| 5 | Idle tab | Operator: network tab open, do not touch the page for 6 minutes, then move the mouse | the waiting request ends after 5 minutes; list and tasks are read at once on return |
| 6 | Left task | close all tabs; create a task with `POST /api/tasks` (`{"taskType":"wordcount","taskData":{}}`) and send no check; after 2 minutes `GET /api/tasks/<id>` says `New`; the operator opens the app | the task runs and ends as Completed |
| 7 | Nothing runs unused | close all tabs, wait 75 minutes; read `FunctionExecutionCount` of the last 60 minutes with `az monitor metrics list`, and `az sql db show -g ApplicationsShared -s pschop-db -n signalscheck --query status` | 0 executions; `Paused` |
| 8 | Management, signals off | done in A4 | no `signals` table; the task list is still read by polling; no call to the wait endpoint |

During check 7 nobody may call the app, not even its health endpoint, which opens the database.

If a check fails, record it and report `NEEDS_USER`. Published packages stay; a fix becomes 0.4.1.

## Part D: clean up

**Approval 4.** List first, then delete only what part C created:

```bash
az resource list -g SignalsCheck --query "[].{name:name, type:type}" -o table
az sql db show -g ApplicationsShared -s pschop-db -n signalscheck --query "{name:name, created:creationDate}"
az sql db delete -g ApplicationsShared -s pschop-db -n signalscheck --yes
az group delete -n SignalsCheck --yes
```

The operator removes the redirect URI. Record the eight results in the progress file, set the status of the
container plan to complete, and commit both to `main`. That commit touches only `.plans/` and deploys nothing.

## Verify

```bash
az group exists -n SignalsCheck     # prints false
git diff --stat origin/main         # prints nothing
```

## Done when

- [ ] 0.4.0 is on GitHub Packages, NuGet and npm.
- [ ] The management app is healthy on the new version.
- [ ] All eight checks passed and are recorded.
- [ ] The verification app, its database and its redirect URI are gone.

## Commit

```
P10: release 0.4.0
```

and after part D:

```
P10: client-signals-v1 complete; deployed verification recorded
```
