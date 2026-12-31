# resource-signals-v1: progress

Plan: [resource-signals-v1.md](resource-signals-v1.md). Steps: [resource-signals-v1/](resource-signals-v1/README.md).

**Updated:** 2026-12-31. **Tasks done:** 5 of 6. **Next action:** P06: final review, then ask the operator (pull request for CI, push to `main`, release).

Before P01: create branch `resource-signals-v1` from `main`, run the standard commands and record the start counts here.

| Step | Status | Commit | Tests (Management / platform / app-client / Angular / React) | Notes |
|---|---|---|---|---|
| P01 | done | a84da1c | 100 / 329 / - / - / - | 1 executor attempt; verified; reviewed: ACCEPT; CI: none on branch pushes |
| P02 | done | (this commit) | 100 / 344 / - / - / - | 1 executor attempt; verified; reviewed: ACCEPT |
| P03 | done | (this commit) | 100 / 364 / - / - / - | 2 sub-steps (tasks 1+5; 2+3+4), 1 attempt each; verified; reviewed: ACCEPT |
| P04 | done | (this commit) | 100 / 364 / 156 / 58 / 27 | 3 sub-steps, 1 attempt each (see the incident below); verified; reviewed: ACCEPT |
| P05 | done | (this commit) | 100 / 364 / 156 / 58 / 27 | 6 sub-steps, sub-step 3 retried after a hard timeout; verified; review: CHANGE (2 must, 1 should), fixed and verified |
| P06 | release commit on the branch | (this commit) | 100 / 364 / 156 / 58 / 27 | A1, A2 done and verified; template test ok; nothing released |

## Log

- 2026-12-29: step documents written for P01, P02 and P03. Nothing executed yet. Start counts from `client-signals-v1` at
  22e5b6a: 97 / 320 / 138 / 57 / 25; not measured again.
- 2026-12-29: step documents written for P04, P05 and P06. All steps have a document. Nothing executed yet.
- 2026-12-29: consistency review done; the plan is ready to execute. P01 got a test of the JSON of the membership endpoint, and
  Verification 3 of the plan now says how team names are proven.
- 2026-12-31: execution started. Branch `resource-signals-v1` from `origin/main` (3af3220). Start counts, measured by a
  status run: build 0 warnings; 97 / 321 / 138 / 57 / 25, 0 skipped. One `app-client` test failed once when the three client
  suites ran at the same time and passed alone (load sensitive). `.plans/writer-skill-review.md` is excluded in
  `.git/info/exclude`, so that no step commits it.
- P01: executor a1 (light) complete, verified, reviewed ACCEPT. Open `should`: `ReadTeams` in `ConfigTenantDirectory.cs` accepts
  a blank team name (development directory only).
- Cost (usd): BASE status 0.05 OpenRouter; P01 executor 0.15 and status 0.02 OpenRouter, review 0.18.
- CI runs only on pushes to `main` and on pull requests, so the step branch gets none. P06 (A3) expects CI before `main`:
  that needs a pull request, to be raised with the operator.
- P03: the plugin was updated during the run (d2247dd): every step now needs `runs/<ID>/breakdown.md`. Open `should`:
  redundant `catch (OperationCanceledException)` in `SignalEndpoints.cs`; no test for the resolver-cancelled 204 path.
- P04 incident: the sub-step 2 executor made a temporary worktree with a junction to `clients/node_modules`;
  `git worktree remove --force` followed it and deleted the three client package folders. It restored them from git,
  ran `npm ci`, and rebuilt the uncommitted sub-step 1 edits from that run's transcript (same line counts, 156 tests).
- Pre-existing flaky test (fails on `HEAD` too): `platform-client.test.ts`, the P09c1 refusal loop cases.
- P04 open `should`: a header value refused by `Headers` can appear in the browser console via `console.error` (as the step
  specifies); `app-client/README.md` says not to call `subscribe`/`reset` in the listener and drops "before reading the
  state"; the `keepAlive` tests for signals off and after `dispose` are weak.
- P05: the code review found that `ProjectAccess.OwnsAsync` was not cached (the review record said it was) and that the
  sample page could miss a change after a failed read. Both fixed. The caching has no test case.
