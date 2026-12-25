# management-update-v1: progress

Plan: [management-update-v1.md](management-update-v1.md). Steps:
[management-update-v1/](management-update-v1/README.md).

**Updated:** 2026-12-25. **Tasks done:** 9 of 9. **Plan complete.** **Next action:** none. The FINAL code review (`runs/FINAL/01-review`, 277c487..a031cbf) is done: ACCEPT, no findings. It ran before Part B so that the operator checks the final code.

Every push that touches `apps/Management/**` deploys to production. The operator asked for the plan to be
executed, and the container plan prescribes these pushes. M8 needs the operator.

| Step | Status | Commit | Tests (.NET Management / platform / WebApp) | Notes |
|---|---|---|---|---|
| M1a | done | df96417 | 69 / 250 / - | Planner `01-plan` EXECUTE; executor `02-exec-a1` (standard) COMPLETE, no deviations. Status review `03-verify`: ACHIEVED (12 of 12). Published `04-publish`: CI and deploy green, health 200. |
| M1b | done | c00e219 | 78 / 250 / 47 | Planner `01-plan` EXECUTE; executor `02-exec-a1` (standard) COMPLETE. Status review `03-verify`: ACHIEVED (13 of 13). Published `04-publish`: CI and deploy green, health 200, database ok. |
| M2 | done | e2e39bf | 78 / 250 / 50 | Planner `01-plan` EXECUTE; executor `02-exec-a1` (standard) COMPLETE. Status review `03-verify`: ACHIEVED. Controller looked at 5 of 32 screenshots: light fine, dark still white on white as in the baseline (M3a/M3b fix it). Published `04-publish`: CI and deploy green, health 200, database ok. |
| M3a | done | 312feaf | 78 / 250 / 55 | Planner `01-plan` EXECUTE; executor `02-exec-a1` (standard) COMPLETE. Status review `03-verify`: ACHIEVED (18 of 18). Controller looked at 6 screenshots of the dialogs and simple pages: readable in light and dark. Published `04-publish`: CI and deploy green, health 200, database ok. |
| M3b | done | 48ba1b8 | 78 / 250 / 57 | Planner `01-plan` EXECUTE; executor `02-exec-a1` (standard) COMPLETE. Deviation: `app.component.scss` also changed (`--bg-white` renamed to `--bg-base`, else `styles.spec.ts` fails on it). Status review `03-verify`: achieved. Controller looked at all 32 screenshots: readable in light and dark, no white-on-white left; cosmetic only: the Key and Tenancy labels are slightly larger than the field labels. Published `04-publish`: CI and deploy green, health 200, database ok. |
| M4 | done | 6935dd8 | 78 / 250 / 62 | Planner `01-plan` EXECUTE; executor `02-exec-a1` (standard) COMPLETE, no deviations. Status review `03-verify`: ACHIEVED. 32 of 32 screenshots; the no-access page shows the ids from the account claims. Published `04-publish`: CI and deploy green, health 200, database ok. |
| M5 | done | b24e534 | 78 / 250 / 62 | Planner `01-plan` EXECUTE; corrections: grep count is 5, and the runbook says that a manual `infra/app.bicep` redeploy removes the registry settings. Executor `02-exec-a1` (standard) COMPLETE. Status review `03-verify`: achieved. Controller corrected the parallel WebApp block in README.md (it gave a false `build exit=127`). Published `04-publish`: CI and deploy green, health 200, database ok. |
| M7 | done | a031cbf | 97 / 250 / 63 | Review `01-review` (sonnet, read-only): CHANGE. Planner `02-plan`: SPLIT; fixed C1 to C5, R1 to R5 and N1, accepted R6 and logging, rejected C6. M7a a1 PARTIAL (20 minute timeout; the plugin's launcher was also being edited during two runs); `06-replan` corrected two tests that did not reach the race and split the rest. Executors 07 to 11 (standard) COMPLETE. Status review `12-verify`: ACHIEVED. Record: [M7-review.md](management-update-v1/M7-review.md) with the open items: R1 lock not tested on SQL Server, up to 1 minute of cached admin rights, an unregistered app now gets 403, telemetry check in M8. Published `13-publish`: CI and deploy green, health 200, database ok. |
| M8 | done | this commit | - | Part A passed on a031cbf (`02-exec-a1`, check 1 by the controller): workflow green, database up to date, already registered; health 200 with database ok; admin API 401 `unauthorized`; title Management; Easy Auth off; no Application Insights app settings. Part B (checks 4, 4b, 5, 6, 7): the operator did the signed-in checks and reported "it works", without a result per check. The Settings check covers `cannot_disable_management`, not `last_admin`. |

## Log

- 2026-12-25: step documents written. Baseline: build 0 warnings; tests 49 / 250 / 47. The deployed
  `registry` settings satisfy the validation of M1a, and `DEV_ENVIRONMENT` is `production` there, so the
  validation applies. Baseline screenshots in `management-update-v1/runs/baseline-shots/`.
- 2026-12-25: plan complete. Still open: the last-administrator lock is not tested on SQL Server; admin rights
  are cached for up to 1 minute after a disable or demotion; an app that was never registered gets 403
  ("directory unavailable") instead of "no memberships". Details: [M7-review.md](management-update-v1/M7-review.md).
