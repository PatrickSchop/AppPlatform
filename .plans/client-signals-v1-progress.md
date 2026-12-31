# client-signals-v1: progress

Plan: [client-signals-v1.md](client-signals-v1.md). Steps:
[client-signals-v1/](client-signals-v1/README.md).

**Updated:** 2026-12-31. **Tasks done:** 11 of 11. **Next action:** none; 0.4.0 and 0.4.1 are released.

Tested code of most steps exists as git clones in `runs/DETAIL/scratch-net10` (p01b, p02, p03, p05, p06, p08; each holds
all changes up to that step). Per step, make `runs/<ID>/start.patch` from it, let the executor apply, complete and test
it, and skip the planner unless something fails. Copies p02, p03 and p05 miss later changes of P01b: do not let a patch
revert `templates/test-template.sh`, `infra/app.bicep` or `docs/multi-tenancy.md`.

Work happens on branch `client-signals-v1`: a push to `main` would deploy the management app.

| Step | Status | Commit | Tests (Management / platform / app-client / Angular / React) | Notes |
|---|---|---|---|---|
| P01 | done | this commit | - (no product code) | **D3 confirmed.** Results: [P01-results.md](client-signals-v1/P01-results.md). Planner SPLIT into 6 executor runs, all standard, all attempt 1; review `08-verify` ACHIEVED. Azure resources deleted. |
| P01b | done | this commit | 97 / 251 / not run / not run / not run (CI runs the clients) | .NET 10. Executor `01-exec-a1` (standard, from start.patch) COMPLETE; planner skipped; review `03-verify-a2` ACHIEVED. |
| P02 | done | dcbe506 | 97 / 283 / - / - / - | Executor `01-exec-a1` (light, from start.patch) COMPLETE; planner skipped; review `02-verify` ACHIEVED. |
| P03 | done | ccb612e | 97 / 304 / - / - / - | Executor `01-exec-a1` (light, from start.patch) COMPLETE; `05-exec-a2` repaired a race in `SignalHub` from P02; review `06-verify-a2` ACHIEVED. |
| P04 | done | 1b2e548 | 97 / 304 / - / - / - | Executor `01-exec-a1` (light, from start.patch) COMPLETE; planner skipped; review `02-verify` ACHIEVED. |
| P05 | done | 22a8d33 | 97 / 312 / 88 / 56 / 24 | Executor `01-exec-a1` (light, from start.patch) COMPLETE; planner skipped; review `02-verify` ACHIEVED. |
| P06 | done | e4591f4 | 97 / 312 / - / - / - | Executor `01-exec-a1` (light, from start.patch) COMPLETE; planner skipped; review `02-verify` ACHIEVED. |
| P07 | done | 952c6a0 | - / - / 106 / 56 / 24 | Executor `01-exec-a1` (light, from start.patch) COMPLETE; planner skipped; review `02-verify` ACHIEVED. |
| P08 | done | 41a2b1d | - / - / 115 / 57 / 25 | Executor `01-exec-a1` (light, from start.patch) COMPLETE; planner skipped; review `02-verify` ACHIEVED. |
| P09 | done | f8063bc | 97 / 319 / 129 / 57 / 25 | SPLIT into a (page, documents, local check), b (security review), c1 to c3 (repair of F1 to F3, record); one commit. Review record: [P09-review.md](client-signals-v1/P09-review.md). |
| P10 | done | this commit | 97 / 321 / 138 / 57 / 25 (0.4.1) | 0.4.0 released (1de37cb, 22e5b6a; tests there 97 / 320 / 138 / 57 / 25); all eight checks passed, see "Results of P10"; Azure resources deleted |

## Results of P10

Version 0.4.0, 2026-12-29. Checks 1 to 7 ran on an app generated from the published template and deployed to Azure,
check 8 on the management app in production.

| # | Check | Result |
|---|---|---|
| 1 | A change reaches a client on another instance within 1 s | PASSED at attempt 5: 100 of 100 within 1 s, median 197 ms, max 405 ms, counted from the answer to the change. The app in Azure made the changes, a second instance on a developer's machine held the waits, both on the Azure table |
| 2 | Live progress of a task | PASSED: 19 percentages between 0 and 100 |
| 3 | Another tenant hears nothing | PASSED: 204 at the end of the wait |
| 4 | A made-up tenant | PASSED: 403 `tenant_forbidden` |
| 5 | Idle tab | PASSED: waiting stopped after 300.0 s; everything was requested within 26 ms of the return |
| 6 | A task whose user has left | PASSED: still `New` after 2 minutes, completed 23 s after a page opened |
| 7 | Nothing runs unused | PASSED: 0 executions in 80 quiet minutes (1069 in the hour before); the database paused |
| 8 | Signals off | PASSED: no table, tasks read every 30 s, no request to `signals/wait` |

The release check found three defects outside the signals code. They are repaired in 0.4.1
(ee65abc, pull request 2), released on 2026-12-31 from c399853:

- **T1**, older than this plan: the template package leaves out files whose name starts with a dot (`WebApp/.npmrc`,
  `.gitignore` and others).
- **T2**, new in 0.4.0: the signals section of the template README does not give complete code.
- **T3**, older than this plan: `--migrate` of an app with tenant data fails on Azure SQL with a managed identity, after
  the migrations were applied (error 18456). Proven on the Azure database: 0.4.0 exits with 127, ee65abc with 0.

## Open points

- **Azure did not start a second instance** of the verification app, with 10 to 50 clients and with 30 waits of 30 s held for
  5 minutes, also not with the content share settings. In P01 10 clients were spread over 5 instances. The cause is not known.
- **The first signal after a cold start may be lost** (likely, not proven): a write to the table that takes longer than 2 s
  (`WriteTimeout` in SignalPublisher) is dropped with a log line. One test failed once in a way that fits this. Clients then
  see the change at their next refresh, after at most 5 minutes.
- **A GET function whose name sorts after `StaticContent` gets no requests** (the catch-all route wins). P03 avoids it
  with the name `GetSignals`; nothing in the platform guards against it.
- `DatabaseMigrator.cs` line 178 also opens the raw connection. It works, because EF opened the same connection before.
- No test covers that a check stops starting queued tasks after 2 minutes. `gate-d.ps1` was changed in P09 but not run.
- An app that registers a topic does not start while signals are off, so the samples need `signalsEnabled=true` when they
  are deployed.

## Log

- 2026-12-28: plan and step documents written. Nothing executed yet. Baseline on 80c2bcd: build 0 warnings;
  tests 97 / 250 / 82 / 56 / 24. Most code in the steps was compiled and tested in a scratch folder, with the
  two-host test on Azurite. Not compiled: the changes of P04, the function shim (P03), one endpoint test (P05),
  the Angular wrapper (P08) and the example page (P09).
- 2026-12-29: documents revised for decision D8 (signals off by default, never half on). Still nothing executed.
  The mode "signals on one instance without storage" is gone. All code of P02 to P05, P07 and P08 was compiled
  and tested again in a scratch copy, now including the function shim, the P04 changes, the endpoint test and the
  Angular wrapper. Expected tests (platform / app-client / Angular / React): P02 282, P03 and P04 302,
  P05 and P06 310 / 88 / 56 / 24, P07 106, P08 and P09 310 / 115 / 57 / 25; Management stays 97.
  `templates/test-template.sh` passes with the changes of P03 and P04, after repairing its use of the NuGet cache.
  The new page of P09 was checked in jsdom with a fake server. Not run: P06, SampleApp with `func`, and anything on
  Azure.
- 2026-12-29: P01 planner `01-plan` SPLIT into runs a to f. Cost: opus, 16 turns, 1.00 usd.
- 2026-12-29: P01 run a (`02-exec-a-a1`) COMPLETE. 5 of 5 closed tabs ended their wait within 5 s. Azure refuses to
  create an app on .NET 9 (end-of-life 2026-11-10); the spike app was created with runtime version 11. No
  `ARRAffinity` cookie although `clientAffinityEnabled` was set: affects the check in P10. Cost: minimax-m3, 56
  turns, 0.08 usd (OpenRouter).
- 2026-12-29: P01 run b (`03-exec-b-a1`) COMPLETE. Cost: minimax-m3, 14 turns, 0.02 usd.
- 2026-12-29: P01 run c (`04-exec-c-a1`) COMPLETE. 1 client: 900.9 GB-s per hour. 10 clients were spread over 5
  instances. Cost: minimax-m3, 0.02 usd.
- 2026-12-29: P01 run d (`05-exec-d-a1`) COMPLETE: loads with 50 and 150 clients done.
- 2026-12-29: P01 run e (`06-exec-e-a1`) COMPLETE. **D3 confirmed**: 901 / 650 / 447 / 446 GB-s per client per hour with
  1 / 10 / 50 / 150 clients, no errors. The results file has mistakes in its text (not in the table); run f corrects
  them, checks the missing cookie and deletes the resource group. Cost: minimax-m3, 0.03 usd.
- 2026-12-29: P01 run f (`07-exec-f-a1`) COMPLETE. Resource group `signal-spike` deleted (checked by the controller).
  `clientAffinityEnabled` stays `false` after being set, so there is no cookie: P10 needs another way to tell
  instances apart. The controller corrected two swapped lines in `P01-results.md`.
- 2026-12-29: P01 status review (`08-verify`) ACHIEVED. Cost: runs f and review, minimax, 0.07 usd together.
- 2026-12-29: the operator wants .NET 10 first and the whole plan to run without manual intervention (D9, D10).
- 2026-12-29: step P01b written, and P02 to P09 updated for .NET 10. In a scratch copy with P01b: build 0 warnings, tests
  97 / 251, bicep and template test pass. The code of P02 to P08 needed no change on .NET 10; expected platform tests are
  now one higher: P02 283, P03 and P04 303, P05 to P09 311. The repair of the template test moved from P03 to P01b. A
  .NET 10 app runs in Azure with `netFrameworkVersion` v4.0, so no production setting has to change.
- 2026-12-29: step P10 rewritten to run without a person, with check scripts in `client-signals-v1/checks/`. The self-test
  of the scripts passes (13 of 13 cases, on a fake server). Checked read-only: the free database offer has room, and the
  `az` user may create the database user. Not tried: the deployment commands, the rollback and anything on the
  verification app.
- 2026-12-29: writer runs 03 (timeout), 04 (P01b) and 05 (P10) done. The operator found the writer implements what it plans; its tested code is reused as patches, and the planner is skipped for those steps. Review: `.plans/writer-skill-review.md`.
- 2026-12-29: P01b executor `01-exec-a1` COMPLETE (0.07 usd). Review `02-verify` timed out without output; the launcher was
  also changed during that run (plugin commit 63a1597). Retried as `03-verify-a2`.
- 2026-12-29: the plugin's process changed: attempt 1 is `light`, steps with a `start.patch` apply it, and the plan needs a
  consistency review (process §5.6). That review runs after P01b is published and before P02.
- 2026-12-29: P01b published, see the P01b row; the draft pull request has its CI run.
- 2026-12-29: consistency review (`runs/DETAIL/06-review`) COMPLETE: the patches of P02 to P08 apply in order and agree with
  the documents; five notes on what a patch leaves out were corrected. Cost: opus, 2.10 usd. The report file was
  overwritten by the closing message; the full text is in the session of that run. P02 executor `01-exec-a1` (light) started.
- 2026-12-29: P02 executor `01-exec-a1` COMPLETE: 0 warnings, tests 97 / 283, 0 skipped. Cost: minimax-m3.1-flash, 0.03 usd.
- 2026-12-29: P02 status review `02-verify` ACHIEVED. The reviewer finished in 5 minutes, then the process hung until the
  hard limit and saved no report; the controller took the unchanged text from the session. Cost: minimax-m3.1-flash, 0.04 usd.
  Cause: a recursive search through `.plans/client-signals-v1/runs/`, with the large scratch copies, went on in the
  background. Prompts now forbid that. The same cause overwrote the report of `06-review`.
- 2026-12-29: P02 published as dcbe506, CI run 52506706619 passed (with Azurite). P03 executor `01-exec-a1` started.
- 2026-12-29: P03 executor `01-exec-a1` COMPLETE: tests 97 / 303, 0 skipped, template test passed. On a running SampleApp
  the endpoint answers JSON with signals off (404) and on (400 for an unknown topic). A local host also needs Azurite's
  blob and queue services (10000, 10001), not only the table service. Cost: minimax-m3.1-flash, 0.03 usd.
- 2026-12-29: P03 status review `02-verify` TIMEOUT without a report: it studied a test that fails now and then,
  `Unreachable_store_ends_a_wait_with_an_error` (from P02; 3 of about 10 runs with both test projects at once). Probably a race in
  `SignalHub`: a poll that began before a client came ends its wait too. Everything else it checked was right. Back to
  the planner (`04-plan-a2`). Cost: see `02-verify.or-usage.txt`.
- 2026-12-29: P03 planner `04-plan-a2`: EXECUTE, light. The race is in the product (`SignalHub.PollAsync`), the test is right.
  A failed poll will end only the waits that were there when it began; a new test proves it. One more platform test:
  P03 and P04 304, P05 to P09 312. Only these counts changed in the step documents, so no new consistency review.
- 2026-12-29: P03 executor `05-exec-a2` COMPLETE: the new test failed before the repair and passes after it; tests 97 / 304,
  and ten runs of both projects at once without a failure. Cost: minimax-m3.1-flash, 0.01 usd (planner: opus).
- 2026-12-29: P03 status review `06-verify-a2` ACHIEVED. For P09: `signals:waitSeconds` may be 1 to 60; 30 is the default, not a
  hard limit. Cost: minimax-m3.1-flash, 0.01 usd.
- 2026-12-29: P03 published as ccb612e, CI run 52511943659 passed. P04 executor `01-exec-a1` started.
- 2026-12-29: P04 executor `01-exec-a1` COMPLETE: tests 97 / 304, bicep and template test as expected. Cost:
  minimax-m3.1-flash, 0.02 usd.
- 2026-12-29: P04 status review `02-verify` ACHIEVED. A sample deployed without `signalsEnabled=true` does not start,
  as D8 says.
- 2026-12-29: P04 published as 1b2e548, CI passed. P05 executor `01-exec-a1` started.
- 2026-12-29: P05 executor `01-exec-a1` COMPLETE: tests 97 / 312 / 88 / 56 / 24. On a running SampleApp with SQL
  Server a task went New, Running, Completed although its client had left. Cost: minimax-m3.1-flash, 0.05 usd.
- 2026-12-29: P05 status review `02-verify` ACHIEVED. One stale sentence about cancellation in
  `samples/SampleApp/docs/background-tasks.md` goes into P06, which changes that file anyway.
- 2026-12-29: P05 published as 22a8d33, CI run 52516745202 passed. P06 executor `01-exec-a1` started.
- 2026-12-29: P06 executor `01-exec-a1` COMPLETE: tests 97 / 312, bicep and template test as expected. Cost:
  minimax-m3.1-flash, 0.02 usd.
- 2026-12-29: P06 status review `02-verify` ACHIEVED.
- 2026-12-29: P06 published as e4591f4, CI passed. P07 executor `01-exec-a1` started.
- 2026-12-29: P07 executor `01-exec-a1` COMPLETE: client tests 106 / 56 / 24. Cost: minimax-m3.1-flash, 0.01 usd.
- 2026-12-29: P07 status review `02-verify` ACHIEVED.
- 2026-12-29: P07 published as 952c6a0, CI passed. For the final review: the refresh on return is tested with one
  topic only, and `SignalClient.dispose()` has no test of its own. P08 executor `01-exec-a1` started.
- 2026-12-29: P08 executor `01-exec-a1` COMPLETE: client tests 115 / 57 / 25, Management web app 63 and starter 9
  passed. Cost: minimax-m3.1-flash, 0.01 usd.
- 2026-12-29: P08 status review `02-verify` ACHIEVED.
- 2026-12-29: P08 published as 41a2b1d, CI passed. P09 planner `01-plan-a1` started.
- 2026-12-29: P09 planner `01-plan-a1` SPLIT into three parts, with 15 corrections to the prepared texts (in its
  report). One waiting client costs about 158,600 GB-s for 176 hours a month.
- 2026-12-29: P09a executor `02-exec-a-a1` COMPLETE. On a running SampleApp a wait ended 0.4 s after a note was added.
  Both wrong setups refuse to start: "The app registers signal topics ('notes'), but signals are off. Set
  signals:enabled to true and give signals:tableServiceUri; see docs/signals.md." and "signals: tableServiceUri must
  be an absolute https URL." The page itself was not opened in a browser. For P09c: the old line "Adaptive polling" in
  the app-client README must go. Cost: minimax-m3.1-flash, 0.04 usd.
- 2026-12-29: P09b security review `03-security` COMPLETE: no leak between tenants or users. Three `should` findings:
  F1 a tab whose only tenant is taken away can send requests without a pause; F2 MultiTenantSample still allows an
  anonymous `tasks/check`; F3 an invalid `tableName` or `connectionString` does not stop the host (D8). All three are
  repaired in P09c.
- 2026-12-29: P09 planner `04-plan-c`: F1, F2 and F3 confirmed. The loops of F1 are new on this branch (on `main` a
  refused read waited 2 s or more) and also occur with `not_registered`. Repair in three runs. Expected after it: 97 /
  319 / 129 / 57 / 25.
- 2026-12-29: P09c1 executor `05-exec-c1-a1` (standard) COMPLETE: with a refused tenant a tab sent 1002 requests in 10
  s before the repair, fewer than 10 after it; client tests 129 / 57 / 25. c3 runs the 14 final tests against the old
  code once more. Cost: minimax-m3, 0.58 usd.
- 2026-12-29: P09c2 executor `06-exec-c2-a1` COMPLETE: F2 and F3 repaired, 7 new cases failed before and pass after;
  tests 97 / 319. `gate-d.ps1` was changed but not run. Cost: minimax-m3.1-flash, 0.07 usd.
- 2026-12-29: P09c3 executor `07-exec-c3-a1` COMPLETE: tests 97 / 319 / 129 / 57 / 25, template test passed. All 14
  new client tests fail on the old code. Cost: minimax-m3.1-flash, 0.06 usd.
- 2026-12-29: P09 status review `08-verify` TIMEOUT without a verdict: the assignment was too wide. It had measured 0
  warnings and 97 / 319. It left a SampleApp host on 7071, which the controller stopped. Repeated with a narrower
  assignment as `10-verify-a2`. Cost: minimax-m3.1-flash, 0.06 usd.
- 2026-12-29: P09 status review `10-verify-a2`: ACHIEVED (0 warnings; 97 / 319 / 129 / 57 / 25). Small gap for the
  final code review: the settings table in docs/signals.md does not say that the table name `tables` is refused and
  that `tableServiceUri` and `connectionString` exclude each other. Publishing with `09-publish`. Cost:
  minimax-m3.1-flash, under 0.01 usd.
- 2026-12-29: P09 published as f8063bc, CI passed. P10 planner `01-plan-a1` started.
- 2026-12-29: P10 planner `01-plan-a1`: REORDER. The one final code review moves to before the push to main, and the
  self-test runs once before it too. Corrections are in the step document, above all: the release notes no longer
  advise to deploy the bicep again, because that wipes app settings set by hand. The planner's own gh, az and curl
  calls were refused by its permission mode, so nothing live is checked yet.
- 2026-12-29: P10 run 1 executor `02-exec-1-a1` COMPLETE: 0.4.0 everywhere, 0 warnings, 97 / 319 / 129 / 57 / 25,
  template test passed. For the review: the added sentence in the Azure row of docs/signals.md misses a full stop
  before it. Cost: minimax-m3.1-flash, 0.02 usd.
- 2026-12-29: P10 run 2 publisher `03-publish`: 1de37cb on the branch, see its report for CI. Run 2b started. The
  final review is prepared in two parts, server and client, because of the size of the change.
- 2026-12-29: P10 run 2b executor `04-exec-2b-a1` COMPLETE: all 13 cases of the self-test as expected against the
  final client. Final review, server part, started.
- 2026-12-29: Final review, server part (`runs/FINAL/01-review-server`) ended; its findings are recorded together with
  those of the client part.
- 2026-12-29: Final review complete (`runs/FINAL/01-review-server`, `02-review-client`): no `must`. Seven `should`: S1
  internal types are public; S2 the template README advises a bicep deployment that wipes app settings; S3 a cancelled
  request drops the signal of a saved change; S4 a task from a refill can have only 3 minutes; C1 a listener is never
  called when the first wait fails; C2 any 404 turns signals off until reload; C3 a queued task can wait 5 minutes for
  the next read. Repaired before the release where sensible, because S1 cannot be changed later and nothing is
  published yet.
- 2026-12-29: Planner `runs/FINAL/03-plan-fix`: all seven findings are real. S1, S2, S3, C1, C2 and C3 are repaired,
  S4 is documented (no test covers that refilling stops after 2 minutes). Accepted: after 401, 403 or 409 a listener
  gets its first call only when a wait succeeds or the user returns; a wait whose connection hangs ends after 75 s and
  is no failure; the `ct` of `RaiseAsync` stays but does not stop the write. Expected: 97 / 320 / 138 / 57 / 25. The
  self-test is repeated.
- 2026-12-29: Final review repair, run 1 executor `04-exec-r1-a1` COMPLETE: the 6 named tests failed before and pass
  after; 0 warnings, 97 / 320 / 138 / 57 / 25. The four internal types are no longer public. Run 2 (template test and
  self-test) started.
- 2026-12-29: Final review repair, run 2 executor `05-exec-r2-a1` COMPLETE: template test passed, all 13 cases of the
  self-test as expected. Status review started.
- 2026-12-29: Final review repair, status review `06-verify` ACHIEVED. Publishing with `07-publish`.
- 2026-12-29: Final review repairs published as 22e5b6a on the branch (report `runs/FINAL/07-publish`). Read-only
  pre-check of the Azure access and of the management app on 0.3.0 started.
- 2026-12-29: P10 pre-check `05-exec-precheck`: Azure access works; the management app is HEALTHY on 0.3.0; no table
  `signals`; the names for the verification app are free. The run did many read-only checks nobody asked for. The
  controller searched its session: no key, token or email address in any output, but some Azure ids were. Later
  prompts forbid extra checks. Run 3 (push to `main`, approved in D10) started.
- 2026-12-29: P10 run 3 publisher `06-publish-main` COMPLETE: `main` is at 22e5b6a, Deploy Management and CI passed.
  Deployment to go back to: OLD_RUN 51809277405, OLD_SHA a031cbf. Run 4 started.
- 2026-12-29: P10 run 4 executor `07-exec-a5` COMPLETE: the management app is HEALTHY on 0.4.0. Check 8 PASSED: no
  table `signals`, tasks read every 30 s, no request to `signals/wait`. Run 5 (release v0.4.0, approved in D10)
  started.
- 2026-12-29: P10 run 5 publisher `08-publish-release` COMPLETE: v0.4.0 on 22e5b6a; three NuGet and three npm packages
  published at 0.4.0. Run 6 started.
- 2026-12-29: P10 run 6 executor `09-exec-c1-c3` COMPLETE: the app from template 0.4.0 builds, self-test 13 of 13.
  Finding T1 (older than this plan, also in 0.1.0): `dotnet pack` leaves out files that start with a dot, so a
  generated app misses `WebApp/.npmrc` (`npm install` then fails without a mapping of the scope on the machine),
  `.gitignore`, `.editorconfig` and `.prettierrc`; the template test removes `.npmrc` itself and so never saw it. The
  run copied the files from the repository. Likely repair: `NoDefaultExcludes` in
  templates/PS.AppPlatform.Templates.csproj, plus a test. Finding T2: the signals section of the template README
  leaves out the `using` lines, the class around the topic and the import of `onServerSignal`. Both need a 0.4.1,
  which D10 does not cover: a question for the operator at the end. Neither touches the checks. Run 7 started.
- 2026-12-29: P10 run 7 executor `10-exec-c4-c8`: the verification app runs in Azure (0.4.0, signals on, database ok).
  CREATED, to be deleted in part D: resource group `SignalsCheck`; database `signalscheck` on the shared server, on
  the free offer; no firewall rule. Outcome "no" because `--migrate` crashed after it had applied all five migrations.
  Finding T3 (older than this plan, from MT-03): `TenancyConventions.FindTenantColumnViolationsAsync` opens the raw
  connection, so the token for Azure SQL is missing (error 18456); the first deployment of a multi-tenant app with a
  managed identity stops there. The management app has no tenant entities and is not affected. Planner
  `11-plan-defects` started.
- 2026-12-29: Planner `11-plan-defects`: REORDER. T1 to T3 do not touch checks 1 to 7. They are repaired as 0.4.1 on a
  branch of its own, `fix-0.4.1`, during the 90 minutes of check 7; T3 is proven on the verification database after
  check 7 and before the clean-up. Publishing 0.4.1 needs the operator. Recorded, not repaired: DatabaseMigrator.cs
  line 178 also opens the raw connection, and works only because EF opened the same connection before. Run 8 started.
- 2026-12-29: P10 run 8 executor `12-exec-checks-1-5` PARTIAL. Check 2 PASSED (19 percentages between 0 and 100).
  Checks 3 and 4 PASSED (the other tenant heard nothing; a made-up tenant got 403 `tenant_forbidden`). Check 5 PASSED
  (waiting stopped after 300.0 s; items, tasks and the wait were requested within 26 ms of the return). Check 1
  without a result: Azure kept one instance, so 0 of 100 tries crossed instances; on that one instance 778 of 778
  changes arrived within 1 s, at most 96 ms. Repeated with more clients, as the step document says.
- 2026-12-29: Check 1 attempt 2 (`13-exec-check-1-a2`) again without a result: one instance with 20 and with 50
  clients, so 0 of 100 tries crossed instances. On that instance 1501 of 1502 changes arrived within 1 s. Likely
  cause: in this test every wait ends in under a second, while in P01 each stayed open for 30 s, which made Azure add
  instances. Planner `14-plan-check-1` started.
- 2026-12-29: Planner `14-plan-check-1`: the hypothesis is likely, not proven. New helper `checks/spread.mjs`: 30
  clients in tenant 2 hold full 30 s waits until at least 2 instances live at the same time; then latency.mjs runs
  unchanged. If Azure still keeps one instance: a second instance on this machine as a fallback, and a new question,
  whether the missing content share settings in infra/app.bicep limit scale-out for every app. Attempt 3 started.
- 2026-12-29: Check 1 attempt 3 (`15-exec-check-1-a3`): NOT SPREAD. 300 full 30 s waits of 30 clients, and Azure kept
  one instance, so short waits were not the cause. Suspect (T4, older than this plan): infra/app.bicep sets no
  `WEBSITE_CONTENTAZUREFILECONNECTIONSTRING` and no `WEBSITE_CONTENTSHARE`; Microsoft documents that scaling can be
  limited without them on Windows Consumption. They need a storage key, because Azure Files takes no managed identity.
  Attempt 4 adds both to the verification app only and measures again.
- 2026-12-29: Check 1 attempt 4 (`16-exec-check-1-a4`): NOT SPREAD again, also with the content share settings, so the
  suspicion T4 is not confirmed and infra/app.bicep stays as it is. In four attempts (10, 20, 50 and 30 clients) Azure
  never started a second instance of this app; why is open. The two settings and the share stay on the verification
  app until part D deletes it. Attempt 5: the fallback with a second instance on this machine on the same Azure table.
- 2026-12-29: Check 1 PASSED at attempt 5 (`17-exec-check-1-a5`): the app in Azure made the changes, a second instance
  of the published app on this machine held the waits, both on the same Azure table: 100 of 100 crossed tries within 1
  s, median 197 ms, max 405 ms, counted from the answer to the change. Limitation: Azure never started a second
  instance by itself, so scale-out in Azure is not shown. `latency.mjs` got an optional `WAIT_BASE`. Checks 1 to 5 and
  8 have now passed. Run 9 started.
- 2026-12-29: P10 run 9 executor `18-exec-check-6` COMPLETE: check 6 PASSED (the task stayed New for 2 minutes without
  a page and completed 23 s after a page opened). Quiet since 2026-12-29T18:19:40Z. The 90 minutes and the repair of
  T1 to T3 (`19-exec-repair-a1`) started.
- 2026-12-29: Repair executor `19-exec-repair-a1` PARTIAL: T1 to T3 repaired, version 0.4.1, 0 warnings, 97 / 321 /
  138 / 57 / 25; the new test and the package comparison failed before the repair. Open: the template test was cut off
  by the time limit in its last part; its checks of the four dotfiles in WebApp are missing although the report says
  they are there; `Two_hosts_signal_each_other_through_the_table` failed once and then passed. Attempt 2 finishes the
  template test and repeats the .NET tests 20 times to judge that failure.
- 2026-12-29: Repair executor `20-exec-repair-a2` COMPLETE: the missing checks are in templates/test-template.sh, the
  complete template test passed, and 20 of 20 runs of the platform tests passed (321 each). Follow-up F1, likely but
  not proven: the failure of `Two_hosts_signal_each_other_through_the_table` fits a first write to the table that took
  longer than the 2 s of `WriteTimeout` in SignalPublisher; such a signal is lost with only a log line. The same could
  happen in Azure on the first change after a cold start, when the token and the connection still have to be made. The
  document says that delivery is not guaranteed; the refresh every 5 minutes and on return covers it. A longer limit
  is a decision for later. Status review `21-verify-repair` started.
- 2026-12-29: Status review `21-verify-repair`: ACHIEVED. Accepted: a package made on a developer's machine could
  still take in some git-ignored files (.vscode, .nuget, publish); the published package is made in CI from a clean
  checkout, and the template test compares the package with the tracked files. Publishing on `fix-0.4.1` with a draft
  pull request, not on `main`.
- 2026-12-29: `22-publish-fix` did not start: the plugin changed on 2026-12-29 (its commit 8a5db37). The publisher is
  now `publish-step.sh`, and each step gets a code review before publishing; both are followed from here. The script
  commits everything in the working tree, also the files of another plan, so the repair is published from a git
  worktree outside the repository folder. This folder stays on `client-signals-v1`.
- 2026-12-29: Code review `23-review-repair`: CHANGE. Code, package and tests are correct. One `must`: the notes of
  0.4.1 say "Nothing is breaking", which is not true for somebody who comes from 0.3.0. One `should`: the advised
  `.gitignore` misses the folders of the front-end. Both are corrected in `24-exec-worktree`, which also makes the
  worktree.
- 2026-12-29: `24-exec-worktree` COMPLETE: both sentences corrected; the worktree is `appplatform-fix-0.4.1` in the
  temp folder of the machine, with the same 14 files. Publishing it with `publish-step.sh` as `25-publish-fix`, with a
  draft pull request, because CI runs only on pull requests.
- 2026-12-29: 0.4.1 is on branch `fix-0.4.1` as ee65abc, draft pull request 2, CI passed; not on `main` and not
  published. The same changes were removed from this working tree after a comparison with the branch. For run 11:
  `publish-step.sh` adds every file, so the files of the plan resource-signals-v1 and writer-skill-review.md must be
  kept out first (.git/info/exclude).
- 2026-12-29: The 90 minutes are over. Run 10a started.
- 2026-12-29: Run 10a executor `26-exec-check-7` COMPLETE: check 7 PASSED. 0 executions in 80 quiet minutes, 1069 in
  the hour before; the database is Paused. All eight checks have passed, check 1 with the limitation noted above. Run
  10b started.
- 2026-12-29: Run 10b executor `27-exec-proof` COMPLETE: T3 is proven on the Azure SQL database of the verification
  app. `--migrate` with 0.4.0: exit 127 with error 18456; with the code of ee65abc: exit 0. Run 10c (clean-up,
  approved in D10) started.
- 2026-12-29: Run 10c executor `28-exec-cleanup` COMPLETE: resource group `SignalsCheck` and database `signalscheck`
  deleted, no firewall rule existed; the management app is HEALTHY on 0.4.0. Plan complete; last status review
  `29-verify-end`, then the last commit.
- 2026-12-31: The operator approved 0.4.1. Pull request 2 merged to `main` as c399853; CI and Deploy Management passed;
  the management app is HEALTHY on 0.4.1. Release `v0.4.1`: three NuGet and three npm packages published (run
  52939295857). The temporary worktree is removed.
