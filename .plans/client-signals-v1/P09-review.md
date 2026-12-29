# P09: security review

The review of the branch `client-signals-v1` against `main`, of the signal part and of the changes of
this plan. The questions are those of the step document (P09, task 4). The evidence is a `file:line`
of the branch as it stands now; every line was opened again while this review was written.

The findings of the review round (`runs/P09/03-security.report.md`) were F1, F2 and F3. All three are
fixed in this plan; the fixes and their tests are in "Findings and fixes" below.

## The eleven questions

| # | Question | Verdict | Evidence |
|---|---|---|---|
| 1 | Can a request influence the tenant or user part of a `SignalKey`? | OK | Only the topic name and the version come from the query (`src/PS.AppPlatform/Endpoints/SignalEndpoints.cs:36-44`). The tenant and the user come from the request context (`src/PS.AppPlatform/Endpoints/SignalEndpoints.cs:57-67`). A forged `X-Tenant-Id` must match a membership, or the request is refused (`src/PS.AppPlatform/Tenancy/TenantResolver.cs:73-88`). |
| 2 | Is a missing tenant or user always "nobody", never "everybody"? | OK | `SignalKey.Resolve` returns null (`src/PS.AppPlatform/Signals/SignalKey.cs:12-20`, the null at `:19`). The endpoint then answers 403 (`src/PS.AppPlatform/Endpoints/SignalEndpoints.cs:62-65`) and the publisher drops the signal (`src/PS.AppPlatform/Signals/SignalPublisher.cs:41-47`). A task without a tenant raises nothing under tenancy (`src/PS.AppPlatform/Tasks/BackgroundTaskService.cs:190-201`). `TenancyMode.None` is only a `TryAdd` (`src/PS.AppPlatform/Hosting/PlatformHostBuilder.cs:28`). |
| 3 | Does `GetSignals` pass the same middleware as other endpoints? | OK | Only `[Authorize]` (`src/PS.AppPlatform.Functions/endpoints/SignalFunctions.cs:11-15`), so the tenant step and the default policy apply (`src/PS.AppPlatform/Auth/FunctionAuthorizationMiddleware.cs:62-83`). No `anonymousFunctions` list names it any more: the sample has none (`samples/MultiTenantSample/appsettings.json:14-21`). This was F2. |
| 4 | After a tenant switch, can an answer for the old tenant reach a listener? | OK | The wait request is aborted when the question changes (`clients/app-client/src/signal-client.ts:190-195`) and the answer is checked after the await (`clients/app-client/src/signal-client.ts:228-231`). A refusal now carries the tenant that was sent (`clients/app-client/src/index.ts:70-74`), and a late answer for another tenant is ignored (`clients/app-client/src/tenant-session.ts:135-137`). The recovery after a refusal used to loop; that was F1. |
| 5 | Does the answer of `POST /api/tasks/check` expose anything of the tenants? | OK | The answer is fixed text and the request runs the tasks of every tenant (`src/PS.AppPlatform/Endpoints/BackgroundTaskEndpoints.cs:173-182`). The anonymous entry in the sample is gone (`samples/MultiTenantSample/appsettings.json:14-21`); the sample now needs a token. This was F2. |
| 6 | Can a caller make the hub grow without limit? | ACCEPTED RISK | A waiter is removed in `finally` (`src/PS.AppPlatform/Signals/SignalHub.cs:40-61`). Waiting only reads, so it creates no rows (`src/PS.AppPlatform/Signals/TableSignalTransport.cs:53-71`). At most 20 topics per request (`src/PS.AppPlatform/Endpoints/SignalEndpoints.cs:22, 45-48`). |
| 7 | Do logs contain versions, tenant ids, tokens or connection strings? | OK | The signal logs carry the topic, the scope and the exception only (`src/PS.AppPlatform/Signals/SignalPublisher.cs:43-45, 62`; `src/PS.AppPlatform/Signals/SignalHub.cs:48, 143`; `src/PS.AppPlatform/Endpoints/SignalEndpoints.cs:89-93`). The table SDK logs and traces are off (`src/PS.AppPlatform/Signals/TableSignalTransport.cs:24-30`). |
| 8 | Is `signals:connectionString` refused outside development? Is there a secret? | OK | It is refused outside development, and in development it must parse (`src/PS.AppPlatform/Signals/SignalOptions.cs:37-40`). The settings are validated when the host starts (`src/PS.AppPlatform/Hosting/PlatformOptionsExtensions.cs:28-33`). The bicep sets only a URI without a secret (`infra/app.bicep:54-63`). |
| 9 | Is any `App` topic, or any raise with a named target, wrong for the data behind it? | OK | The platform's `tasks` topic is `Tenant` scope (`src/PS.AppPlatform/Signals/PlatformTopics.cs:10`), and so are the topics of the samples (`samples/SampleApp/Topics.cs:8`; `samples/MultiTenantSample/Topics.cs:8`). The named target's tenant comes from the task row (`src/PS.AppPlatform/Tasks/BackgroundTaskService.cs:190-198`). |
| 10 | Is there any path on which signals are half on? | FINDING (F3), fixed | The only transport registered in `src/` is the table one (`src/PS.AppPlatform/Signals/SignalsServiceBuilder.cs:12-14`). The start-up checks now name an invalid table name and an unparsable connection string (`src/PS.AppPlatform/Signals/SignalOptions.cs:28-50`, the two new checks at `:39-40` and `:43-45`). Every row of the table in `docs/signals.md` has a test: off without topics (`tests/PS.AppPlatform.Tests/SignalTests.cs:276`), off with a topic (`:290`), on with a missing or invalid setting (`:311`, the cases at `:298-310`), an unreachable store (`:189, 202`), the 404 when off (`tests/PS.AppPlatform.Tests/SignalEndpointTests.cs:196-209`) and a client that subscribes while signals are off (`clients/app-client/src/signal-client.test.ts:200`). |
| 11 | Does `/configuration.json`, or a 404 or 503 of the wait endpoint, reveal a storage address or exception text? | OK | `/configuration.json` gives only a boolean (`src/PS.AppPlatform/Endpoints/ConfigurationEndpoints.cs:60-63`). The 404 has a fixed body (`src/PS.AppPlatform/Endpoints/SignalEndpoints.cs:29-33`), the 503 a fixed code (`:81-88`) and the 500 no body at all (`:89-93`). |

## Findings and fixes

### F1: a refused tenant started request loops with no delay

**What happened.** The tab of a user whose loaded tenant list holds exactly one tenant, A, lost A
(for example because the user was moved to another tenant, B). A request with the header A was
refused with 403 `tenant_forbidden`. The client then read the cached list again, selected A again and
sent the next request at once. Three loops ran at the speed of the server: the signal wait, the
`tasks/check` call and the task read. It worked with signals off too.

**The loops were new on this branch; being stuck on the old tenant was not.** On `main` the tenant
list was read again only after a page reload, and a refused read backed off by at least two seconds.
The defect that `main` had was the same one: the cached tenant was selected again, so the user stayed
on A until the page was reloaded. This branch added the tight loops (the check in `start()`, the
repeat of a read while one is running, and the signal wait); the repair removes both the loops and the
stuck tenant.

**The repair.**

- `clients/app-client/src/api-client.ts:15, 41, 114`: `onErrorCode` gets the headers of the request,
  so the receiver can see which tenant was refused.
- `clients/app-client/src/index.ts:70-74`: a refusal of `tenant_required`, `tenant_forbidden` or
  `not_registered` is handed to the session with the tenant that was sent.
- `clients/app-client/src/tenant-session.ts:35-40, 135-151, 185-215`: `refused()` reloads the tenants
  instead of choosing from the cache. It waits before every retry: a quarter of a second, then double,
  up to a minute (`nextPause`, `:185-190`). The pauses start over after ten minutes without a refusal
  (`FORGET_REFUSALS_MS`). A reload that gives several tenants shows the picker; a reload that gives
  none gives `not-registered`; a reload that fails gives `error` and is tried again quietly. A refusal
  for a tenant other than the current one is ignored (`:137`).
- `clients/app-client/src/task-poller.ts:257-266`: a poll that was in flight when `stop()` ran does not
  set a new timer.

**The additions of the second round.**

| # | Addition | Repair |
|---|---|---|
| a | `not_registered` loops too: the reload had no pause, and a stale instance could answer with A again. This is the usual code when the user has no tenant left (`clients/app-client/src/tenant-session.ts:135-151`, the server side at `src/PS.AppPlatform/Tenancy/TenantResolver.cs:59-63`). | The same pauses apply to `not_registered`; after thirteen quiet checks the state is taken as true (`MAX_NOT_REGISTERED_CHECKS`, `clients/app-client/src/tenant-session.ts:40, 193-197`). |
| b | A late 403 for A, arriving after B was selected, would throw the user out of B: the error did not say which tenant was sent. | The headers of the request travel with the error (`clients/app-client/src/api-client.ts:15, 114`), and the session ignores a refusal for another tenant (`clients/app-client/src/tenant-session.ts:137`). |
| c | With several cached tenants there was no loop, but the picker kept showing the old list. A user whose only valid tenant was new could not get in (`clients/app-client/src/tenant-session.ts:105-111`). | The refusal reloads the list (`clients/app-client/src/tenant-session.ts:135-151`), so the picker shows the new list. |
| d | A poll in flight during `stop()` set a new timer, so a stopped poller went on (`clients/app-client/src/task-poller.ts:257-266`). | The timer is cleared and the schedule stops when the poller is not running (`clients/app-client/src/task-poller.ts:262-263`). |
| e | Angular has no retry after a failed reload (`clients/app-client-angular/src/lib/tenant.guard.ts:30-31`), so the session must retry by itself; React has a button (`clients/app-client-react/src/tenancy.tsx:167`). | A failed reload is retried quietly by the session (`clients/app-client/src/tenant-session.ts:148-151, 193-215`). |

**The tests.** 14 new tests, all in `clients/app-client/src`:

| Test | Place |
|---|---|
| `createPlatformClient refusal loop (P09c1) > moves to B when A is refused and me/tenants returns B (signals off)` | `clients/app-client/src/platform-client.test.ts:233` |
| `createPlatformClient refusal loop (P09c1) > moves to B when A is refused and me/tenants returns B (signals on)` | `clients/app-client/src/platform-client.test.ts:262` |
| `createPlatformClient refusal loop (P09c1) > same tenant: fewer than 40 requests with A in 10 s, then A is read (signals off)` | `clients/app-client/src/platform-client.test.ts:291` |
| `createPlatformClient refusal loop (P09c1) > same tenant: fewer than 40 requests with A in 10 s, then A is read (signals on)` | `clients/app-client/src/platform-client.test.ts:309` |
| `createPlatformClient refusal loop (P09c1) > not_registered with a stale list: at most 8 me/tenants calls in 10 s` | `clients/app-client/src/platform-client.test.ts:327` |
| `createPlatformClient refusal loop (P09c1) > a late refusal for an old tenant does not change the current tenant` | `clients/app-client/src/platform-client.test.ts:339` |
| `TenantSession.refused (P09c1) > reload gives several tenants: selecting, nothing remembered` | `clients/app-client/src/tenant-session.test.ts:281` |
| `TenantSession.refused (P09c1) > reload gives none, then later B is selected without an outside call` | `clients/app-client/src/tenant-session.test.ts:295` |
| `TenantSession.refused (P09c1) > reload fails, then later B is selected` | `clients/app-client/src/tenant-session.test.ts:317` |
| `TenantSession.refused (P09c1) > always A, refused each time: pauses 250, 500, 1000, ..., 60000` | `clients/app-client/src/tenant-session.test.ts:338` |
| `TenantSession.refused (P09c1) > several cached tenants, both old, new list [C]: selecting, then C selected` | `clients/app-client/src/tenant-session.test.ts:357` |
| `TenantSession.refused (P09c1) > second refusal during the pause (with A and with null): one reload only` | `clients/app-client/src/tenant-session.test.ts:379` |
| `TenantSession.refused (P09c1) > refusal more than 10 minutes after the last: pause is 250 ms again` | `clients/app-client/src/tenant-session.test.ts:401` |
| `TaskPoller > a poll that was in flight when stop() ran does not schedule another poll (P09c1)` | `clients/app-client/src/index.test.ts:336` |

Without the repair all 14 fail; the report of the run that wrote them
(`runs/P09/05-exec-c1-a1.report.md`) quotes the failures, among them 1002 requests with header A in
10 seconds against a budget of 40. The same 14 failures were reproduced for this review, in a copy of
the client that holds the four source files of `HEAD` (`clients/_p09check`, removed again afterwards):
14 failed and 61 passed.

### F2: the sample let anyone call `POST /api/tasks/check`

**Scenario.** Anyone, without a token, on a deployed `MultiTenantSample`. The call woke the database,
ran the queued tasks of all tenants and held an instance until they were done. No data was returned,
but the duration hinted at other tenants' activity.

**The repair.** The `anonymousFunctions` entry `CheckTasks` is gone
(`samples/MultiTenantSample/appsettings.json:14-21`). The client sends its token, so nothing needs the
anonymous entry any more.

**The tests.** `MultiTenantSample_opens_no_function_to_anonymous_callers`
(`tests/PS.AppPlatform.Tests/SampleSettingsTests.cs:10`) reads the settings file of the sample and
fails while the entry is there. CI does not run `gate-d.ps1`, so the check 15a of that script
(`samples/MultiTenantSample/gate-d.ps1:169-171`, "POST /api/tasks/check, no token -> 401") protects
the same repair only by hand. It was not run; see "Test gaps".

### F3: some invalid settings did not stop the host

**Scenario.** An operator or a developer set `signals:tableName=my-signals`, or in development
`signals:connectionString=x`. The host started, the table client threw on first use, the wait answered
500 or 503 and raising only logged. D8 and `docs/signals.md` say that an invalid storage setting stops
the host.

**The repair.** The start-up checks now name an invalid table name and an unparsable connection string
(`src/PS.AppPlatform/Signals/SignalOptions.cs:39-40, 43-45, 52-57`). The table name must be 3 to 63
letters and digits and start with a letter, and it must not be `tables`, which Azure reserves.

**The tests.** Six new cases of
`On_with_missing_or_invalid_settings_does_not_start_and_names_the_setting`
(`tests/PS.AppPlatform.Tests/SignalTests.cs:305-310`): the table name `my-signals`, `ab`, `1signals`,
`Tables`, 64 letters, and a connection string that does not parse. Each case names the setting that is
wrong.

## Accepted risks

- A signed-in user can open many waiting requests. Each lasts at most `waitSeconds` (60 at most), and
  `docs/security.md` records this.
- `_progressRaisedAt` (`src/PS.AppPlatform/Tasks/BackgroundTaskService.cs:23`) is never emptied. It
  holds one small entry per task for the life of the service.
- `tableServiceUri` accepts any https URL, including one with a SAS token. Only the operator sets it.
- A removed member can hear "something changed" for as long as the membership cache allows, as
  `docs/security.md` says.
- While the tenant list cannot be read, an open tab asks again at most once a minute.

## Test gaps

- `SignalClient.dispose()` has no test.
- The refresh on return is tested with one topic.
- `gate-d.ps1` was not run: it needs a bearer token for a signed-in user, a running `MultiTenantSample`
  and two real tenant ids. Check 15a is therefore unverified at runtime.
- What the review could not check, in the words of the review round
  (`runs/P09/03-security.report.md`):
  - Nothing was run when the questions were answered, so the tests named for each row of the table in
    `docs/signals.md` were not run either.
  - For row 4 of that table, the test that shows raising does not fail the caller was not opened.
  - Whether `RequestAborted` fires on a disconnect in the deployed Functions worker.
  - What telemetry records in the deployed app, such as request URLs with versions.
  - How Azure actually rejects an invalid table name.
  - The Angular and React wrappers were not reviewed.
