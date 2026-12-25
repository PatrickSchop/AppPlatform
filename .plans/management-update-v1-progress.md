# management-update-v1: progress

Plan: [management-update-v1.md](management-update-v1.md). Steps:
[management-update-v1/](management-update-v1/README.md).

**Updated:** 2026-12-25. **Tasks done:** 0 of 9. **Next action:** plan step M1a.

Every push that touches `apps/Management/**` deploys to production. The operator asked for the plan to be
executed, and the container plan prescribes these pushes. M8 needs the operator.

| Step | Status | Commit | Tests (.NET Management / platform / WebApp) | Notes |
|---|---|---|---|---|
| M1a | not started | | | |
| M1b | not started | | | |
| M2 | not started | | | |
| M3a | not started | | | |
| M3b | not started | | | |
| M4 | not started | | | |
| M5 | not started | | | |
| M7 | not started | | | |
| M8 | not started | | | needs the operator to sign in |

## Log

- 2026-12-25: step documents written. Baseline: build 0 warnings; tests 49 / 250 / 47. The deployed
  `registry` settings satisfy the validation of M1a, and `DEV_ENVIRONMENT` is `production` there, so the
  validation applies. Baseline screenshots in `management-update-v1/runs/baseline-shots/`.
