# client-signals-v1: progress

Plan: [client-signals-v1.md](client-signals-v1.md). Steps:
[client-signals-v1/](client-signals-v1/README.md).

**Updated:** 2026-12-29. **Tasks done:** 1 of 10. **Next action:** ask the operator to start P02, and
what to do about .NET 9 (see Open points).

Work happens on branch `client-signals-v1`: a push to `main` would deploy the management app.

| Step | Status | Commit | Tests (Management / platform / app-client / Angular / React) | Notes |
|---|---|---|---|---|
| P01 | done | this commit | - (no product code) | **D3 confirmed.** Results: [P01-results.md](client-signals-v1/P01-results.md). Planner SPLIT into 6 executor runs, all standard, all attempt 1; review `08-verify` ACHIEVED. Azure resources deleted. |
| P02 | not started | | | |
| P03 | not started | | | |
| P04 | not started | | | |
| P05 | not started | | | |
| P06 | not started | | | |
| P07 | not started | | | |
| P08 | not started | | | |
| P09 | not started | | | |
| P10 | not started | | | approval needed, four times |

## Open points

- **.NET 9 reached end-of-life on 2026-11-10** and the platform targets `net9.0` (`Directory.Build.props`). `az` refuses
  to create a Function App on it. Not part of this plan; the operator decides when to upgrade. It can affect P10, which
  creates a new app.
- **No `ARRAffinity` cookie on Y1.** The two-instance check in P10 relies on it and must be changed before P10.
- **Apps scale out early:** 10 waiting clients were spread over 5 instances, so same-instance delivery is rare.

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
