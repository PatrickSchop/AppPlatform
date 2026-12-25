# management-update-v1: progress

Plan: [management-update-v1.md](management-update-v1.md). Steps:
[management-update-v1/](management-update-v1/README.md).

**Updated:** 2026-12-25. **Tasks done:** 6 of 9. **Next action:** M5 publisher `runs/M5/04-publish`, then M7 security review `runs/M7/01-review`, then planner `02-plan`.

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
| M5 | publishing (attempt 1) | | 78 / 250 / 62 | Planner `01-plan` EXECUTE; corrections: grep count is 5, and the runbook says that a manual `infra/app.bicep` redeploy removes the registry settings. Executor `02-exec-a1` (standard) COMPLETE. Status review `03-verify`: achieved. Controller corrected the parallel WebApp block in README.md (it gave a false `build exit=127`). |
| M7 | not started | | | |
| M8 | not started | | | needs the operator to sign in |

## Log

- 2026-12-25: step documents written. Baseline: build 0 warnings; tests 49 / 250 / 47. The deployed
  `registry` settings satisfy the validation of M1a, and `DEV_ENVIRONMENT` is `production` there, so the
  validation applies. Baseline screenshots in `management-update-v1/runs/baseline-shots/`.
