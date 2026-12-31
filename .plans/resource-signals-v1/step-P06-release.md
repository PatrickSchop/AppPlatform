# Step P06: Release 0.5.0

**Depends on:** P05.
**Container plan:** D1, D2 (management app first), Steps (P06), Verification 1, 3 and 4.
**Delivers:** R9.
**Approval needed:** yes, from the operator, twice at most: the push to `main` (it deploys the management app to production) and
publishing the packages. One answer can cover both. Without it, stop after run 2 and report `NEEDS_USER`.
**Planner:** needed only when a run fails after `main` was pushed: the rollback and the fix depend on what failed.
**Start patch:** none.

## Goal

Version 0.5.0 of the NuGet and npm packages is published. Before that, the management app runs 0.5.0, because apps get team
names from it. An app generated from the published template starts with signals off, as before.

## Who does what

Executors do not commit and do not use `gh`; the publisher does both. An executor run takes at most 15 minutes, one command at
most 10.

| Run | Role | Part | Starts when |
|---|---|---|---|
| 1 | executor | A1, A2 | P05 is done |
| 2 | publisher | A3: commit, push the branch, CI | run 1 is complete |
| 2b | code reviewer | the one final review of the whole plan | CI is green |
| – | **controller** | **asks the operator for approval** | the review has no open `must` |
| 3 | publisher | A4: push to `main`, deployment | approval |
| 4 | executor | A5: is the management app healthy | the deployment ended, also when it failed |
| 5 | publisher | B: release | run 4 printed `HEALTHY` and `404`, and both workflows of run 3 succeeded |
| 6 | executor | C: an app from the published template | the packages are published |
| 7 | status reviewer, then publisher | "Verify"; last commit | run 6 is complete |

A `must` of the final review is repaired by an executor before A4, and CI runs again.

## Context

**Order matters.** An app on 0.5.0 against an older management app gets team ids without names. So the management app is deployed
first, and the packages are published after it is healthy.

**A push to `main` deploys.** `.github/workflows/management-deploy.yaml` runs when `src/**`, `clients/**` or `apps/Management/**`
changed. `.github/workflows/publish.yaml` runs when a GitHub release is published; it takes the version from the tag and publishes
three NuGet and three npm packages.

**Read** (only these):

| File and lines | What for | Tasks |
|---|---|---|
| `docs/versioning.md`, from `## Release History` to the end of the newest release | place and style of the release notes | A1 |
| `git show 1de37cb --stat`, and its diff of the files in the table below | the release commit of 0.4.0 is the pattern | A1 |
| `.plans/client-signals-v1/checks/management-health.sh` (all, 29) | what it checks | A5 |

**Rules that apply here:**

- Never print or save a token, or an object id, tenant id, subscription id or email address.
- Change no app setting, no Azure resource, no database and no Entra registration. Never touch `scratchapp-api`,
  `stockanalysis-api` or their databases.
- Do not change the scripts of `client-signals-v1`.
- `PREV` is the version in `Directory.Build.props` before A1. It is expected to be `0.4.1`. If it is something else than 0.4.0 or
  0.4.1, stop and report.

## Files

| File | Change |
|---|---|
| `Directory.Build.props` | `VersionPrefix` 0.5.0 |
| `package.json` of `clients/app-client`, `clients/app-client-angular`, `clients/app-client-react` | `version` 0.5.0; in the last two also the peer range of `@patrickschop/app-client`: `^0.5.0` |
| `clients/package-lock.json` | through `npm install --prefix clients --package-lock-only` |
| `templates/content/tinyapp/.template.config/template.json` | the `defaultValue` with `PREV` becomes `0.5.0` |
| `templates/content/tinyapp/WebApp/package.json` | through `bash starters/sync-to-template.sh` |
| `docs/versioning.md` | release notes |

## Part A: release commit and `main`

**A1 (executor).** Make the changes above. In `docs/versioning.md`, before the newest release under "Release History":

```markdown
### 0.5.0

Adds team names and signals for one resource. An app that uses neither behaves as before.

**New:**
- `ITenantContext.Teams` and `TenantMembership.Teams` give the user's teams with id and name. `TeamIds` stays what access
  checks use. `Teams` is empty when the management app is older than 0.5.0: update that first
  ([multi-tenancy.md](multi-tenancy.md)).
- A signal topic can belong to one resource, also for people who are not signed in: `SignalScope.Resource`,
  `ISignalResourceResolver` and `GET /api/signals/anonymous/wait` ([signals.md](signals.md)).
- `SignalClient`: headers per subscription, `anonymous` and `keepAlive()`. A topic that the server refuses is no longer asked
  for, until it is subscribed again.

**When you update:**
- Every app gets the function `GetAnonymousSignals`. Without a resource topic that allows anonymous clients it refuses every
  request. If your app has a test that lists its anonymous functions, add it.
- `PlatformSignals` has a new member, `keepAlive()`. A test fake with that type needs it.
- Update the NuGet and npm packages together.
```

**A2 (executor).** Run the commands under "Verify", block 1. All must pass.

**A3 (publisher).** Commit with the message at the end of this step, push the branch and wait for the `CI` run. Stage files by
name; files outside this plan stay out.

**A4 (publisher, after approval).** First write down the deployment to go back to.

```bash
gh run list --workflow management-deploy.yaml --branch main --status success --limit 1 --json databaseId,headSha,createdAt
# put databaseId and headSha in the report as OLD_RUN and OLD_SHA
git fetch origin && git merge-base --is-ancestor origin/main resource-signals-v1 && echo ok    # ok
git push origin resource-signals-v1:main
gh run list --branch main --commit "$(git rev-parse resource-signals-v1)" --json databaseId,workflowName,event,status    # after some seconds: CI and Deploy Management, event "push"
gh run watch <id of Deploy Management> --exit-status
gh run watch <id of CI> --exit-status
```

The two `watch` commands may run at the same time. If one reaches the command limit, run it again. If the second command does
not print `ok`, someone changed `main`: do not push, report it. If a workflow fails, report the failing job and its last lines;
run 4 follows in either case.

**A5 (executor).** Both only read.

```bash
bash .plans/client-signals-v1/checks/management-health.sh 0.5.0      # last line: HEALTHY
curl -s -m 40 -o /dev/null -w '%{http_code}\n' "https://psmanagement-api.azurewebsites.net/api/signals/anonymous/wait?topic=tasks:"    # 404: signals are off there
```

**Team names in the membership answer cannot be read from outside**: `GET /api/registry/v1/applications/{key}/users/{oid}/memberships`
answers only the managed identity of the app itself (`RegistryCallers.CheckMembershipLookup`). Do not work around that. The
evidence is that the deployed version is 0.5.0, together with the tests of P01 on the same commit: `MembershipQueryTests` (the
query gives the names), `RegistryEndpointTests` (the JSON of the endpoint holds them and can be read back) and
`ManagementApiTenantDirectoryTests` (an app reads them). This is Verification 3 of the container plan. The first app that shows team names from
production is Presentation Polls. Write this in the progress file as an open point.

**When A5 fails:** publish nothing. Run `management-health.sh <PREV>`. `HEALTHY` means that nothing was replaced: the planner reads
the workflow failure and plans a fix. Otherwise:

### Rollback

The plan changes no table and no setting of the management app, so deploying the old version again is enough.

```bash
gh run rerun <OLD_RUN> && sleep 10 && gh run watch <OLD_RUN> --exit-status
```

GitHub refuses this for a run older than 30 days. Then:

```bash
git push origin <OLD_SHA>:refs/heads/rollback-management
gh workflow run management-deploy.yaml --ref rollback-management && sleep 10
gh run list --workflow management-deploy.yaml --branch rollback-management --limit 1 --json databaseId
gh run watch <that id> --exit-status
git push origin --delete rollback-management
```

Then `management-health.sh <PREV>` again. `HEALTHY`: record it, and the planner plans a fix; the version stays 0.5.0, because it was
not published. `UNHEALTHY`: stop and ask the operator.

## Part B: publish (publisher)

Only after run 4 passed. This cannot be undone.

```bash
git fetch origin && [ "$(git rev-parse origin/main)" = "<SHA pushed in run 3>" ] && echo same    # same; otherwise stop
gh release create v0.5.0 --target <SHA pushed in run 3> --title "0.5.0" --notes "Team names, and signals for one resource, also without sign-in. See docs/versioning.md."
gh run list --workflow publish.yaml --event release --limit 1 --json databaseId,status,displayTitle,createdAt    # after some seconds: 0.5.0, created just now
gh run watch <id> --exit-status
```

If the workflow fails after some packages were published, delete nothing and do not run it again: `npm publish` fails on a version
that exists. Report which packages exist; the planner decides.

## Part C: an app from the published template (executor)

It proves that a new app without signals starts as before. It runs only on this machine.

```bash
npm view @patrickschop/app-client@0.5.0 version --registry https://npm.pkg.github.com    # 0.5.0
W="$(cygpath -m "$LOCALAPPDATA")/Temp/release050"    # set it again in every command; must not exist yet, otherwise use another name
mkdir "$W" && dotnet new install PS.AppPlatform.Templates@0.5.0 --debug:custom-hive "$W/hive"
dotnet new tinyapp -n Check050 -o "$W/app" --tenancy none --frontend none --platform-version 0.5.0 --skipRestore true --debug:custom-hive "$W/hive"
```

1. In `$W/app/nuget.config`, delete the element `<packageSourceCredentials>` with everything in it: its placeholders hide the
   sign-in of this machine for the source `github`.
2. Create the empty database that `database:connectionString` in `appsettings.development.json` names (expected `Check050`) on
   `(localdb)\.`. If it exists already, stop and report: do not use it.
3. `dotnet build`, migrate and start as the generated `README.md` says, on port 7071 with `authentication__enabled=false` in the
   environment of the host only. Azurite must run (ports 10000 to 10002).
4. These must show:

   ```bash
   curl -s --retry 30 --retry-delay 2 --retry-all-errors http://localhost:7071/api/health    # "status":"ok" and version 0.5.0
   curl -s http://localhost:7071/configuration.json | grep -o '"signals":{[^}]*}'    # "signals":{"enabled":false}
   curl -s -w ' %{http_code}\n' 'http://localhost:7071/api/signals/wait?topic=tasks:'              # signals_disabled 404
   curl -s -w ' %{http_code}\n' 'http://localhost:7071/api/signals/anonymous/wait?topic=tasks:'    # signals_disabled 404
   ```

5. Stop the host, drop the database `Check050` that you created, and delete `$W` after listing it.

A failure here is a defect in a published version: published packages stay, and the fix becomes 0.5.1. Report it; the operator
decides.

## Risks

- **The 0.4.1 fixes** may have changed the template and its test (files that start with a dot). Follow the code as it is; the files
  in the table above stay the only product files of this step.
- **`management-health.sh` was written for 0.4.0.** Its checks (health with version, front page 200, the wait endpoint 401 without a
  token, signals off) also hold for 0.5.0. The version in `/api/health` starts with `0.5.0.`; if only that text differs, report the
  answer instead of judging it unhealthy.
- **The rollback was not tried** while planning, because trying it deploys.

## Verify

Block 1, before the release commit (A2):

```bash
dotnet build AppPlatform.slnx -c Release
dotnet test tests/Management.Tests -c Release --no-build
dotnet test tests/PS.AppPlatform.Tests -c Release --no-build
npm run build --prefix clients --workspace @patrickschop/app-client --workspace @patrickschop/app-client-angular --workspace @patrickschop/app-client-react
npm test --prefix clients --workspace @patrickschop/app-client
npm test --prefix clients --workspace @patrickschop/app-client-angular
npm test --prefix clients --workspace @patrickschop/app-client-react
bash templates/test-template.sh
git diff --stat
```

After the two builds, the five test runs do not depend on each other and may run at the same time. Run the template test after
them, in the background with its output in a file: it takes minutes.

Block 2, at the end (run 7):

```bash
gh release view v0.5.0 --json tagName,isDraft --jq '"\(.tagName) \(.isDraft)"'    # v0.5.0 false
gh run list --workflow publish.yaml --event release --limit 1 --json conclusion --jq '.[0].conclusion'    # success
bash .plans/client-signals-v1/checks/management-health.sh 0.5.0    # HEALTHY
```

**Expected:** block 1: 0 warnings, the test counts of P05, the template test exits 0, and `git diff --stat` lists of the product
files only those under "Files". Block 2: as shown.

## Done when

- [ ] The operator approved the push to `main` and the release, and the progress file says when.
- [ ] CI is green on `main`, including the tests on Azurite.
- [ ] The management app is `HEALTHY` on 0.5.0, before the packages were published.
- [ ] Three NuGet and three npm packages exist at 0.5.0.
- [ ] An app from the published template starts with signals off, and both wait endpoints answer 404 `signals_disabled`.
- [ ] The database and the folder of part C are gone.
- [ ] The progress file names the open point on team names from production.

## Commit

```
P06: release 0.5.0
```
