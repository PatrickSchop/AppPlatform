# client-signals-v1: execution steps

Container plan: [../client-signals-v1.md](../client-signals-v1.md). Progress:
[../client-signals-v1-progress.md](../client-signals-v1-progress.md).

Each step is self-contained and written so that a small model can execute it.

## Rules for every step

1. **Strictly in order.** Each step depends on the steps before it. P02 starts only when P01 confirmed D3.
2. **Read before you edit.** Open every file a task names before changing it. If the code does not
   match what the step describes, stop and report the difference instead of guessing.
3. **Work on branch `client-signals-v1`, never on `main`.** A push to `main` that touches `src/**`,
   `clients/**` or `apps/Management/**` deploys the management app to production
   (`.github/workflows/management-deploy.yaml`). Only P10, which has approval, brings the work to `main`.
4. **Stay in scope.** Do not edit older plans in `.plans/`, `apps/Management/local.settings.json`, or
   anything a step does not name. Never edit `templates/content/tinyapp/WebApp/**` by hand: change
   `starters/angular/**` and run `bash starters/sync-to-template.sh`.
5. **Green before commit.** Run the step's "Verify" commands. All of them must pass.
6. **One commit per step**, with the message given at the end of the step and the attribution line the
   session gives you. Push the branch, then wait for the `CI` run of the pull request
   (`gh run list --branch client-signals-v1`). The step is done when it succeeds.
7. **Update the progress file**: step status, commit hash, test counts, and anything that deviated.
8. **Never weaken a check to make it pass.** Do not delete a failing test, add `as any` outside tests,
   suppress an error or lower a warning level. A step says so when a test must change.
9. **No secrets, keys, tokens, email addresses, or tenant, subscription and object ids** in any
   committed file, prompt or report.

The code in the steps was compiled and tested while the plan was written, except where a step says
otherwise. Copy it as it is. In a `diff` block, lines with `-` go and lines with `+` come; make the change
with your edit tool. Existing C# files may start with a BOM and use CRLF: keep what the file has.

## Standard commands

Run from the repository root `C:\Dev\AppPlatform` in Git Bash.

```bash
# Azurite's table service, needed by the signal tests. Start it once; it stays running.
netstat -an | grep -q "127.0.0.1:10002 .*LISTENING" \
  || (azurite-table --silent --skipApiVersionCheck --location "$(cygpath -w "$(mktemp -d)")" >/dev/null 2>&1 &)

# .NET: build once, then both test projects at the same time
dotnet build AppPlatform.slnx -c Release
(dotnet test tests/Management.Tests -c Release --no-build > /tmp/mgmt.log 2>&1; echo "mgmt exit=$?" >> /tmp/mgmt.log) &
(dotnet test tests/PS.AppPlatform.Tests -c Release --no-build > /tmp/plat.log 2>&1; echo "plat exit=$?" >> /tmp/plat.log) &
wait; grep -hE "Passed!|Failed|exit=" /tmp/mgmt.log /tmp/plat.log

# Client libraries: build, then the tests at the same time
npm run build --prefix clients --workspace @patrickschop/app-client --workspace @patrickschop/app-client-angular --workspace @patrickschop/app-client-react
for p in app-client app-client-angular app-client-react; do
  (cd clients/$p && npm test > /tmp/$p.log 2>&1; echo "$p exit=$?" >> /tmp/$p.log) &
done; wait; grep -hE "Tests |exit=" /tmp/app-client*.log

# one .NET test class / one client test file
dotnet test tests/PS.AppPlatform.Tests --filter FullyQualifiedName~SignalTests
(cd clients/app-client && npx vitest run src/signal-client.test.ts)

# the tinyapp template (needs the client libraries built; takes minutes)
bash templates/test-template.sh
```

If `clients/node_modules` is missing, run `npm ci --prefix clients` first.

Baseline on 2026-12-28 (commit 80c2bcd): build 0 warnings; Management.Tests 97 passed;
PS.AppPlatform.Tests 250 passed, 0 skipped; app-client 82, app-client-angular 56, app-client-react 24
passed. P01b adds one platform test: 251. The .NET counts each step expects were measured on .NET 10 in a scratch copy
with the changes of P01b to P08; the client counts with the changes of P05, P07 and P08.

The template test packs one fixed version until P01b changes that. Before P01b it can test an old package.

## Running SampleApp locally

Used by P05 and P09. Needs LocalDB and a full Azurite (`azurite`, not only `azurite-table`). From P04 on SampleApp
has signals on in development; without Azurite each raised signal logs an error and waiting answers 503.
Not tried while planning: if a command fails, report it.

```bash
dotnet build samples/SampleApp
(cd samples/SampleApp/bin/Debug/net10.0 && DEV_ENVIRONMENT=development dotnet exec SampleApp.dll --migrate)
(cd samples/SampleApp && DEV_ENVIRONMENT=development authentication__enabled=false func start --port 7071 > /tmp/func.log 2>&1) &
curl -s --retry 30 --retry-delay 2 --retry-all-errors http://localhost:7071/api/health   # prints "status":"ok"
```

`authentication__enabled=false` is only for this local run. Stop the host when you are done.

## Steps

| Step | Document | Outcome | Approval |
|---|---|---|---|
| P01 | [step-P01-measure-waits.md](step-P01-measure-waits.md) | Measured cost and behaviour of waiting requests on Y1; D3 confirmed or stopped | **yes**: creates and deletes Azure resources |
| P01b | [step-P01b-dotnet10.md](step-P01b-dotnet10.md) | Everything builds and tests on .NET 10 with matching packages | no |
| P02 | [step-P02-signal-core.md](step-P02-signal-core.md) | Publisher, hub and table transport; off by default, with start-up checks; two hosts signal each other on Azurite | no |
| P03 | [step-P03-wait-endpoint.md](step-P03-wait-endpoint.md) | `GET /api/signals/wait`, scoping tests, the state in `/configuration.json` | no |
| P04 | [step-P04-turn-on.md](step-P04-turn-on.md) | `signalsEnabled` in bicep; the samples turn signals on, the template and the management app leave them off | no |
| P05 | [step-P05-tasks.md](step-P05-tasks.md) | Task reads are pure; clients call `tasks/check`; task changes raise signals | no |
| P06 | [step-P06-remove-timer.md](step-P06-remove-timer.md) | No timer function, package or setting | no |
| P07 | [step-P07-signal-client.md](step-P07-signal-client.md) | `SignalClient` in `app-client` | no |
| P08 | [step-P08-poller-and-wrappers.md](step-P08-poller-and-wrappers.md) | `TaskPoller` on signals; Angular and React wrappers | no |
| P09 | [step-P09-sample-docs-security.md](step-P09-sample-docs-security.md) | Live sample page, `docs/signals.md`, security review | no |
| P10 | [step-P10-release-verify.md](step-P10-release-verify.md) | 0.4.0 released; the checks pass on a deployed app, without a person | given in advance (D10): production deploy, publishing, Azure resources |

## Choices and deviations

Found while reading the code. The steps follow this list; it changes none of D1 to D10.

1. **A branch until P10.** The container plan marks P02 to P09 "no approval", but on `main` a push of
   almost any of them would deploy the management app to production.
2. **A running check no longer blocks the next one, and a free slot is refilled** (P05). `TaskCheckGate`
   was held until all claimed tasks had finished, and the poll of every second picked up what was left in
   the queue. Without that poll and the timer, queued tasks would wait for the slow refresh. For the same
   reason the client also calls `tasks/check` while it sees a queued task, at most every 5 seconds. That is
   one moment more than D6 lists.
3. **A closed tab must not fail a task** (P05). `CheckAsync` passed on the request's cancellation token, so a
   client that left could turn a finished task into "Failed". The check now ignores it.
4. **`createTask` returned `undefined`** (P05): the client read `id`, the server sends `taskId`. Fixed.
5. **Without tenancy, a tenant topic is app-wide and a user topic is refused at host start.** There is no
   tenant or registered user to scope to. The task list is app-wide in that mode too.
6. **A user topic is per user, not per user and tenant.**
7. **The slow refresh pauses while nobody uses the tab**, also when it is visible. Otherwise an open but
   unused tab keeps a serverless database awake. The return of the user refreshes at once. This holds only with
   signals on; with signals off the poller works as it does after P05.
8. **Unknown topics are named in the 400 answer**, so that one wrong topic does not stop the others.
9. **The topic registration and its start-up checks are in P02, not P03.** The plan first named topic
   registration under P03, but also asked P02 to prove every start-up failure, and one of those needs a registered
   topic. P03 uses the registry.
10. **The platform's `tasks` topic is built into the registry** (P05), not registered like an app's topic. Otherwise
    every app with signals off would refuse to start.
11. **A failed write wakes nobody**, not even clients on the same instance, and a table that fails during a wait ends
    the waits of that instance with 503. Signals reach every instance or none.
12. **The live page is SampleApp's own `wwwroot/index.html`** (P09), not the example page of the Angular starter. The
    template is a copy of that starter and has signals off, so a subscription there would throw in every new app.
13. **`templates/test-template.sh` gets a new package version for every run** (P01b). It reused one version, and NuGet
    then restored the package of an earlier run from its cache instead of the one just built.
14. **The tenant filter supports named query filters** (P01b). Entity Framework Core 10 adds them and does not allow a
    filter without a name next to them, so an app with a named filter could not use the platform otherwise.
15. **New Function Apps get `netFrameworkVersion` v10.0 in bicep** (P01b), so that the setting matches the code. Existing
    apps do not need it: one with the value v4.0 runs a .NET 10 build. The setting of the management app stays as it is.
