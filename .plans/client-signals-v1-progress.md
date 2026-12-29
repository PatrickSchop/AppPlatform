# client-signals-v1: progress

Plan: [client-signals-v1.md](client-signals-v1.md). Steps:
[client-signals-v1/](client-signals-v1/README.md).

**Updated:** 2026-12-29. **Tasks done:** 10 of 11. **Next action:** `runs/FINAL/07-publish`, then P10 run 3, then on to P10 without stopping (approved by the operator on 2026-12-29, container
plan D10).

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
| P10 | final review repair (publishing) | 1de37cb | 97 / 320 / 138 / 57 / 25 | approval given in advance (D10); several publisher runs, and a wait of 90 minutes by the controller |

## Open points

- **No `ARRAffinity` cookie on Y1.** Solved in the P10 document: the verification app names its instance in a header.
- **Apps scale out early:** 10 waiting clients were spread over 5 instances, so same-instance delivery is rare.
- **A GET function whose name sorts after `StaticContent` gets no requests** (the catch-all route wins). P03 avoids it
  with the name `GetSignals`; nothing in the platform guards against it. Follow-up after this plan.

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
