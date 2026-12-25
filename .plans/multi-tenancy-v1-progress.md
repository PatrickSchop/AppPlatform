# Multi-tenancy v1 — Progress

**Updated:** 2026-10-22 · **MT-01–MT-15 done (0.2.0 published) · MT-16 (Gate F) obsolete, superseded by the operator's real app**

Plan: [multi-tenancy-v1.md](multi-tenancy-v1.md) · Steps: [multi-tenancy-v1/](multi-tenancy-v1/)

## Status at a glance

| | Steps | State |
|---|---|---|
| Phase 0 — Prerequisites | MT-01 | ✅ complete |
| Phase 1 — Core tenancy | MT-02 – MT-07 | ✅ complete · **Gate D passed** |
| Phase 2 — Management app | MT-08 – MT-12 | ✅ complete · **Gate E passed** (2026-10-21) |
| Phase 3 — Front-end and template | MT-13 – MT-16 | 🔄 MT-13 ✅ · MT-14 ✅ · MT-15 ✅ · MT-16 (Gate F) obsolete |

**15 of 15 active steps complete** (MT-01–MT-15); MT-16 is obsolete.

## Dependencies on the v1 plan

| This plan | Needs from v1 | v1 state (2026-09-29) |
|---|---|---|
| MT-01 – MT-10 | Phases 0–4 (platform `0.1.2`) | ✅ available |
| MT-11 (management UI) | Steps 23–24 — `@PS/app-client`, `@PS/app-client-angular` packages only. **Not** the Angular starter (Step 26): built from scratch to avoid a circular dependency (the starter needs the login flow this plan delivers) | ✅ available |
| MT-13 onward | Step 28 — Gate C (clients and both starters) | ⏳ not started |

All of Phases 0–2, including MT-11, can run without waiting for v1 Steps 26–28. Only MT-13 onward needs v1 Step 28 (and should not run concurrently with v1 work on the client packages).

## Steps

| Step | Outcome | State | Tests | Commit |
|---|---|---|---|---|
| MT-01 | `PlatformCommandLine` | ✅ | ✅ | ✅ |
| MT-02 | Tenancy contracts, config directory | ✅ | ✅ | ✅ |
| MT-03 | `TenantEntity`, filters, factories | ✅ | ✅ | ✅ |
| MT-04 | Tenant resolution, registry roles | ✅ | ✅ | ✅ |
| MT-05 | Tenant-aware background tasks | ✅ | ✅ | ✅ |
| MT-06 | `/api/me/tenants`, conditional shims | ✅ | ✅ | ✅ |
| MT-07 | **Gate D** — `MultiTenantSample` | ✅ | ✅ | ✅ |
| MT-08 | Management backend, bootstrap | ✅ | ✅ 194 | ✅ 71f2666, c22e2bc, 2a440f5 (CI passed) |
| MT-09 | Registry API, `--register` | ✅ | ✅ 219 | ✅ 05d6342, 135e9eb, 38ddbec, 1727d11 (CI passed; two CI fixes along the way) |
| MT-10 | Admin API + invitations | ✅ | ✅ 36 | ✅ 32b26e9 (CI passed) |
| MT-11 | Management Angular UI | ✅ | ✅ 226+ | ✅ ea3fe03 (CI passed; 4 sub-steps + test config fixes) |
| MT-12 | **Gate E** — management deployed | ✅ | ✅ Management 49, platform 196, client 19, WebApp 43; CI `build` + new `frontend` job green | ✅ 72f0b2e … ba36aea (25 commits since 496603e; record in ba36aea; deploys succeeded on every push) |
| MT-13 | `TenantSession` | ✅ | ✅ client 51 (new: 31); Angular lib, React and Management WebApp rebuilt and green | ✅ (CI + deploy passed) |
| MT-14 | Angular/React tenancy components | ✅ (no starters, see note) | ✅ client 52, Angular lib 38 (new runner), React 19, Management WebApp 46; CI runs all | ✅ (CI + deploy passed) |
| MT-15 | Template `--tenancy`, deploy registration, `0.2.0` | ✅ released 0.2.0 | ✅ platform 196, Management 49, client 52, Angular 38, React 19, WebApp 46, template script (3 variants build); CI green incl. actionlint | ✅ 01bfaee (CI passed); 0.2.0 published from 01bfaee |
| MT-16 | **Gate F** — template app end to end | ⛔ obsolete (2026-10-22): superseded by the operator's real app | | |

## Gates

**Gate D (MT-07) — passed 2026-09-29.** All 18 checks passed against a real Functions host
(`func start`) with LocalDB and a real Entra token, using `ConfigTenantDirectory`. `gate-d.ps1`
(checks 3–9, 11–13, 15–16) passed twice in a row.

| # | Check | Result |
|---|---|---|
| 1 | `--migrate` twice | ✅ First applied `000`–`020` + `100`–`130` (7 scripts); second run "Database is up to date"; tenancy column check passed. Run via `dotnet exec MultiTenantSample.dll --migrate`, **not** `dotnet run -- --migrate` — see note below. |
| 2 | `functions.metadata` | ✅ `GetMyTenants` present with `"scriptFile": "MultiTenantSample.dll"` |
| 3 | `GET /api/me/tenants` no token | ✅ 401 |
| 4 | `GET /api/me/tenants` token, no header | ✅ 200, both tenants with correct roles |
| 5 | `GET /api/projects` token, no header | ✅ 409 `tenant_required` |
| 6 | `POST /api/projects` header C | ✅ 200 (after fixing a case-sensitive JSON deserialization bug in the sample, see below) |
| 7 | `POST /api/projects` header F | ✅ 403 (viewer) |
| 8 | `GET /api/projects` header C / F | ✅ `[C1]` / `[]` |
| 9 | `GET /api/projects` random-GUID header | ✅ 403 `tenant_forbidden` |
| 10 | SQL: `Projects.TenantId` | ✅ Stamped with Contoso's id by the save interceptor, code never set it |
| 11 | `GET /api/countries` header F | ✅ both seeded countries |
| 12 | Anonymous feedback via slug | ✅ visible to Fabrikam only |
| 13 | Reports, no `reporter` role | ✅ 403 |
| 14 | Reports, `reporter` added to Contoso | ✅ 200, counts for **both** tenants (confirmed by inserting a Fabrikam project directly via SQL, since a viewer can't create one) |
| 15 | `projects/count` task | ✅ Completes reliably, `statusMessage` reports Contoso's count only |
| 16 | Fabrikam sees Contoso's task | ✅ Not present in `GET /api/tasks` header F |
| 17 | Configured oid no longer matches | ✅ 403 `not_registered` |
| 18 | `SampleApp` regression | ✅ Auth, Notes CRUD and the `WordCount` background task all still work; see findings below |

### Findings while running Gate D through a real host

Exactly the v1 §5 lesson repeating: running MultiTenantSample against a real Functions host,
real SQL Server and a real token surfaced defects no construction-only or InMemory-provider
test had caught. All are fixed, all 173 unit/integration tests still pass, and both SampleApp
and MultiTenantSample were re-verified live afterward.

1. **`dotnet run -- --migrate` silently does the wrong thing** for an Azure Functions Worker
   SDK project: the SDK overrides `dotnet run`'s target to launch `func start` (passing
   `--migrate` through as a meaningless extra argument), starting the full Functions host
   instead of running the command-line path in `Program.cs`. The proven-correct invocation,
   already used by v1 Gate A, is `dotnet exec <dll> --migrate` from the build output
   directory. The MT-07 step doc's `dotnet run -- --migrate` snippet is wrong; step docs are
   historical records and were left as written, but future steps should use `dotnet exec`.
2. **`TaskExecutionManager`'s task-claim query crashed against real SQL Server.** MT-05 added
   a query filter to `BackgroundTask`. EF Core must compose a `WHERE` clause for that filter
   around any query against the entity, but the claim query is a multi-statement
   `DECLARE`/`IF`/`UPDATE...OUTPUT` batch, not a composable `SELECT` — `FromSqlInterpolated`
   threw `InvalidOperationException`. Invisible to `TaskExecutionManagerTests` because those
   run against EF's InMemory provider, which never performs this check. Fixed with
   `.IgnoreQueryFilters()` in `TaskExecutionManager.ClaimAndUpdateTasksAsync`
   (`src/PS.AppPlatform/Tasks/TaskExecutionManager.cs`) — correct regardless, since the claim
   query already runs on the unscoped factory and legitimately spans every tenant.
3. **Fire-and-forget task execution was fundamentally unreliable under the Functions .NET
   Isolated Worker local host**, for two stacked reasons, both pre-existing (not introduced by
   MT-05, just never exercised for real before): (a) `TaskExecutionManager` captured the
   per-invocation scoped `IServiceProvider` and used it to build each task's execution scope;
   that provider is disposed the instant the triggering HTTP/timer invocation returns, so a
   `Task.Run` picked up afterward could throw `ObjectDisposedException`. (b) even past that, a
   `Task.Run` continuation that outlives its triggering invocation raced against the Functions
   Worker's invocation-scoped logging pipeline and could stall indefinitely before its first
   `await`. Proved (by temporarily awaiting execution directly instead of detaching it) that
   the tenant-scoped execution logic itself was always correct — this was purely a dispatch
   reliability problem.

   **Redesigned per operator direction** (a "thorough fix," explicitly not a standing
   worker loop, since this app must scale to zero on a Consumption plan when idle):
   - `TaskExecutionManager.CheckAndStartTasksAsync` now runs a claimed batch with
     `await Task.WhenAll(...)` inside the invocation that claimed it, instead of detaching
     each task via `Task.Run`. Concurrency within the batch (bounded by
     `maxConcurrentTasks`) is unchanged — each task still gets its own DI scope via
     `IServiceScopeFactory` (captured instead of `IServiceProvider`, fixing (a) above too);
     what changed is that the caller now waits for the batch instead of returning first.
   - Removed `BackgroundTaskService.TriggerTaskCheck()` entirely — the self-HTTP-POST to
     its own `/api/tasks/check` that used to nudge execution after create/resume/status
     update. It was fire-and-forget with no credentials, so it would have 401'd against a
     tenancy-mode app the moment it worked at all. `backgroundTasks:apiBaseUrl` is gone
     from every `appsettings.development.json` (SampleApp, MultiTenantSample, the
     `tinyapp` template) and `IHttpClientFactory` is no longer a `BackgroundTaskService`
     dependency.
   - **Polling now drives execution.** `BackgroundTaskEndpoints.GetAllAsync`,
     `GetByIdAsync` and `GetNotificationsAsync` each run a claim-and-execute pass before
     answering. A client polling task status is what makes queued work progress — matching
     the operator's guidance that the design should partially depend on frontend polling.
     `POST /api/tasks/check` still exists for a caller that wants to nudge processing
     without reading state.
   - The timer (`ScheduledTaskCheck`, `backgroundTasks:checkSchedule`, still every 5
     minutes by default) is now explicitly documented as the safety net for tasks nobody
     is polling (`--migrate`-created tasks, an app that scaled to another instance) — not
     the primary path.
   - **Nothing here keeps the app "running" between invocations.** No standing loop, no
     `IHostedService`. Work only happens inside an invocation that was already executing
     (an HTTP call or a timer tick), so a Consumption-plan app still scales to zero once
     nobody is polling — the explicit operator constraint.
   - Verified: 3/3 consecutive attempts completed on the very first poll with SQL Server
     and a real token, both stand-alone and via `gate-d.ps1` run twice in a row.
     `docs/multi-tenancy.md` needed no changes (it never described the dispatch
     mechanism); `samples/SampleApp/docs/background-tasks.md` gained a section
     explaining how a task actually runs now.
4. **Own-code bug (not a platform defect):** `ProjectsEndpoints.CreateAsync` and
   `FeedbackEndpoints.SubmitAsync` used `JsonSerializer.Deserialize<T>(json)` with default
   options, which is case-sensitive — a `{"name": "C1"}` body from `curl` silently failed to
   bind to the `Name` record property. Fixed with `JsonSerializerOptions.Web`. The same latent
   bug exists in `samples/SampleApp/Api/NotesEndpoints.cs` (`Note` fields came back empty when
   posted with lowercase JSON) — confirmed during the check-18 regression pass, left
   unfixed since SampleApp is out of MT-07's scope; worth a small follow-up.

### Operator identity used for the run

Contoso `11111111-1111-1111-1111-111111111111` (editor), Fabrikam
`22222222-2222-2222-2222-222222222222` (viewer). Real oid/tid/API-client-id came from
`az ad signed-in-user show`, `az account show` and the `PS Apps API` app registration, and
live only in the gitignored `samples/MultiTenantSample/local.settings.json` — never
committed. `appsettings.development.json` (committed) has the tenant metadata only; the
`devDirectory:users` entry with the real oid is local-only, since this repo is public.

**Gate E (MT-12) — passed 2026-10-21.** All 12 checks pass against the deployed app at
`https://psmanagement-api.azurewebsites.net` with two real identities (P = operator personal
account, Q = a member of the operator's own tenant). Full results, deviations, the defects fixed on
the way and the open points are in the section **MT-12 / GATE E: PASSED** at the end of this file.

**Gate F (MT-16) — obsolete (2026-10-22).** Not executed. The operator builds a small useful app
from the published template instead, and that app is the end-to-end verification. The Gate F
checklist in the step file remains as a reference for what it should exercise. No row of the
requirement traceability table depended on MT-16 alone.

## Decisions taken while planning

| Decision | Choice | Where |
|---|---|---|
| Membership lookup | Management API + per-app cache (5 min; 1 min for "not registered"; stale-if-error 1 h) | D1, MT-09 |
| Registration timing | At deployment (`--register`), not at startup | D2, MT-15 |
| Binding users to identities | One-time invite link; email is never matched | D5, MT-10 |
| Tenant resolution placement | A service inside `FunctionAuthorizationMiddleware`, not a separate middleware | D3, MT-04 |
| Token roles in registry apps | Dropped; the registry is the only source of roles | D3, MT-04 |
| Tenant query filter placement | EF model-finalizing convention, so every `TenantEntity` in the final model is filtered (fixes an MT-03 fail-open gap) | D4, MT-04 |
| `[TenantOptional]` with `requiredRole` | Tenant-less callers have no roles; such endpoints use `PlatformPolicies.AuthenticatedOnly` | D3, MT-04 → MT-06 |
| `TaskExecutionManager`'s own task bookkeeping reads | Read the claimed row directly via the unscoped factory instead of `IBackgroundTaskService.GetTaskStatusAsync`, since the manager's own scope has no request tenant and may run tasks for several tenants at once (the tenant-scoped read stays correct for `BackgroundTaskEndpoints`, which always has a resolved request tenant) | D4, MT-05 |
| Bootstrap admin ids | Repository variables, not secrets | D5, MT-12 |
| Creating a user | One call creates the user, places them in a team with roles and issues the first invitation; "create new invite link" only for an outstanding invitation | Gate E (MT-12), `RegistryService.CreateInvitedUserAsync` |
| Last-admin guard | Counts the other enabled, accepted admins, not the user being changed | Gate E (MT-12) |
| Registered tenancy mode | `AddPlatformTenancy` replaces the default `TenancyMode.None` that `AddPlatformData` registers, so call order does not matter | Gate E (MT-12) |
| Sign-in authority | `common` (any account); a user from another Entra tenant needs that tenant's admin to consent. B2B guests with a tenant-specific authority were considered and not adopted | Gate E (MT-12) |
| Background task dispatch | Polling-driven (task read endpoints claim-and-execute before answering) plus a timer safety net, not a fire-and-forget self-POST or a standing worker loop — must scale to zero on Consumption when idle | Gate D (MT-07) finding, `TaskExecutionManager`/`BackgroundTaskService` |

## Operator actions (when their steps arrive)

- MT-07: ✅ done — used `az ad signed-in-user show` / `az account show` instead of a decoded
  token; both give the same `oid`/`tid`.
- MT-12: ✅ done (2026-10-21) — resource group `Management`, deployment as `psmanagement`, app
  settings, SPA redirect URI, `BOOTSTRAP_ADMIN_*` repository variables, deploy principal
  `appplatform-deploy` (OIDC, roles, `db_owner`), second identity from the operator's own tenant.
  See the Gate E section for what differed from the step.
- MT-16: obsolete. Nothing to do for `TenantScratch`. The real app needs the same set-up (repo,
  SPA redirect URI, trusted deployer).

## Next

**MT-16 is obsolete (2026-10-22); there is no further planned step except the final code review
below.** The operator builds a real app from the template as verification. Notes from the former
Gate F, which apply equally to that app: 0.2.0 is published, so a generated app can restore it. It needs the
operator: create the repository; run `gh auth refresh -h github.com -s read:packages`
(so the template can be installed from GitHub Packages locally); approve the Azure actions for the
`tenantscratch` app (resource group, `infra/app.bicep` with `managementUrl`/`managementAudience`,
the database user); trust its deploy principal on the management app (`registry__trustedDeployers__n`;
the same principal as Gate E needs nothing new); add the app's origin to the SPA redirect URIs. The
front-end is built from scratch for the gate (the template's Angular starter does not exist). The dependency on v1 Step 28
(starters) was dropped by the operator on 2026-10-21 as circular: the starters are meant to show the
login flow this plan delivers. Whatever they would have supplied is built from scratch. The final code review (`runs/FINAL/`) listed in the MT-09 and MT-10 entries is still
pending.

**Update (2026-12):** that final review was replaced by two reviews: step P11 of
[platform-update-v1.md](platform-update-v1.md) for the platform (done, record in
`platform-update-v1/P11-review.md`) and step M7 of [management-update-v1.md](management-update-v1.md) for
the management app. MT-16 (Gate F) stays obsolete.

## Controller run log

- 2026-09-30 MT-08: first planner launch failed (nested-session guard); fixed by `env -u` prefix in the updated execution doc. Planner 1 returned SPLIT into MT-08a (scaffolding: projects, entities, RegistryDbContext, migration script, IPostMigrationStep), MT-08b (services, LocalRegistryTenantDirectory, self-registration, --bootstrap-admin), MT-08c (tests); executor model sonnet. Planner's Write(.plans/**) was denied, so its report was taken from the JSON `result` (summary only). Run dir `.plans/multi-tenancy-v1/runs/MT-08/`. Start commit 10cb25e. State: MT-08a executing (attempt 1, sonnet). Counters: executor sonnet 0/2, review rounds 0/2, publish 0/3.
- MT-08a: executor a1 (sonnet) COMPLETE, verifier ACHIEVED (174 tests), reviewer ACCEPT-with-should. Open should: EF index on Teams should be `HasIndex(t => t.TenantId)` to mirror SQL (RegistryDbContext.cs). State: publishing.
- MT-08a: DONE, commit 71f2666, CI passed. State: MT-08b executing (attempt 1, sonnet); start commit 71f2666.
- MT-08b: executor b1 (sonnet) COMPLETE, verifier ACHIEVED, reviewer CHANGE (1 must: UpsertApplicationAsync not in a single transaction; should: EnsureAdminAsync transaction, AddPlatformTenancy order). Re-planning (review round 1/2).
- MT-08b: b2 fixes COMPLETE, verifier ACHIEVED, reviewer ACCEPT (review round 2 done). Publishing.
- MT-08b: DONE, commit c22e2bc, CI passed. State: MT-08c executing (attempt 1, sonnet); start commit c22e2bc.
- MT-08c: executor c1 COMPLETE (193 tests). Running verify/review/publish via .plans/multi-tenancy-v1/runs/tail.sh (gated: verify ACHIEVED and review ACCEPT, else stops for re-plan).
- MT-08c: verifier ACHIEVED (193 tests), reviewer CHANGE (must: EnsureAdminAsync does not persist re-enable of a disabled user whose membership+assignment already exist; confirmed real by controller read of RegistryService.cs:173-184; should: add a test). Re-planning (review round 1/2).
- 2026-09-30 PAUSED by user during MT-08c executor attempt c2 (sonnet, 2/2 at sonnet). The run was killed mid-way: `runs/MT-08/18-exec-c2.*` has prompt/start only, no report. Working tree (uncommitted, on top of c22e2bc): tests/Management.Tests (5 test files, placeholder deleted) plus a modification of apps/Management/Registry/RegistryService.cs (the planner's SaveChangesAsync fix, unverified); the c2 regression test may or may not be present. Nothing of MT-08c is committed. One `dotnet` process (pid 1813) was still running after the stop; it may be an orphan of the killed run.
  Next action on resume: check `git diff`, then re-run the executor for MT-08c (c2 prompt is in runs/MT-08/18-exec-c2.prompt.md; tell it the tree is partially changed), then `runs/tail.sh MT-08 c2 19 c22e2bc ...` (verify, review, gated publish). After MT-08: MT-09, MT-10; MT-11 is blocked on v1 Step 26, MT-12 needs operator deploy, MT-13+ on v1 Step 28.
  WARNING: the killed executor left `RegistryService.cs` with the fix line commented out (`// await db.SaveChangesAsync(ct); // TEMPORARILY REMOVED FOR TEST PROOF`, after the re-enable block in EnsureAdminAsync). It must be restored before anything is committed.
- 2026-09-30 RESUMED under the updated execution doc (haiku first, read-only roles without Write, one review per task, headers only, cost lines). Tree as recorded: fix line still commented out; regression test present. MT-08c review round already used, so REVIEW: no; the fix is verified by the status reviewer. State: MT-08c executing (attempt c3, haiku, concrete brief from 17-plan3.report.md).
- cost 20-exec-c3.json claude-haiku-4-5-20251001 turns 19 usd 0.11
- cost 21-verify-c3.json claude-haiku-4-5-20251001 turns 23 usd 0.13
- cost 21-verify-c3.json claude-haiku-4-5-20251001 turns 23 usd 0.13
- cost 23-publish-c3.json claude-haiku-4-5-20251001 turns 21 usd 0.1
- MT-08: DONE (a=71f2666, b=c22e2bc, c=2a440f5; CI passed on all). Note: publisher also committed its own report as 2ce660c (runs/MT-08/23-publish-c3.report.md); runs/ files are otherwise untracked. Open should items: none. State: MT-09 planning; start commit 2ce660c. Run dir runs/MT-09/. Scripts: runs/tail.sh (verify [+review if REVIEW=yes] + gated publish; set PYTHONUTF8=1).
- cost MT-09/01-plan.json claude-opus-4-6,claude-haiku-4-5-20251001 turns 43 usd 1.61
- MT-09 planned: SPLIT into MT-09a (registry API + caller auth; REVIEW yes), MT-09b (caching + resolver), MT-09c (ManagementApiTenantDirectory + --register + tests); all haiku, briefs in runs/MT-09/01-plan.report.md (a: lines 21-138, b: 139-285, c: 286-end). Helper: runs/exec.sh. State: MT-09a executing (a1, haiku); start commit 2ce660c.
- cost MT-09/02-exec-a1.json claude-haiku-4-5-20251001 turns 94 usd 0.76
- MT-09a: executor a1 (haiku) COMPLETE (201 tests). Running verify + review + gated publish (tail.sh, REVIEW=yes).
- cost 03-verify-a1.json claude-haiku-4-5-20251001 turns 25 usd 0.15
- cost 04-review-a1.json claude-sonnet-4-6 turns 23 usd 0.73
- MT-09a: verifier ACHIEVED, reviewer CHANGE (1 must: RegistrationBody lacks ServicePrincipalId, PUT registers null principal so GET memberships always 403; see 04-review-a1.report.md). Re-planning (review round 1/1: no further code review, status reviewer verifies the fix).
- cost MT-09/05-plan2.json claude-opus-4-6 turns 27 usd 0.56
- MT-09a re-plan: EXECUTE haiku (a2), REVIEW no, brief = runs/MT-09/05-plan2.report.md (whole file). State: MT-09a executing (a2, haiku).
- cost MT-09/06-exec-a2.json claude-haiku-4-5-20251001 turns 30 usd 0.19
- MT-09a: a2 COMPLETE (202 tests). Running verify + gated publish (no 2nd review).
- cost 07-verify-a2.json claude-haiku-4-5-20251001 turns 27 usd 0.17
- cost 09-publish-a2.json claude-haiku-4-5-20251001 turns 27 usd 0.14
- MT-09a: DONE (05d6342, CI passed; publisher report commit 4a29456). Stray untracked build_management.log in repo root left by an executor (not committed); the MT-09b executor is told to delete it. State: MT-09b executing (a1, haiku); start commit 4a29456.
- cost MT-09/10-exec-b1.json claude-haiku-4-5-20251001 turns 74 usd 0.66
- MT-09b: b1 (haiku) COMPLETE. Running verify + gated publish (REVIEW no).
- cost 11-verify-b1.json claude-haiku-4-5-20251001 turns 23 usd 0.16
- cost 13-publish-b1.json claude-haiku-4-5-20251001 turns 76 usd 0.57
- MT-09b: verifier ACHIEVED locally but publisher reported CI FAILED (test assertion) after pushing a8803b5; publisher also pushed an unrequested fix 8a80da2 (missing using in CachingTenantDirectoryTests) and report commit 1bcab8a, and left untracked build.log and build/ in the repo root. Publish attempts 1/3. Re-planning with 13-publish-b1.report.md.
- cost MT-09/14-plan3.json claude-opus-4-6 turns 39 usd 1.27
- MT-09b re-plan (14-plan3): CI failure root cause = test setup missing auth config so middleware skips tenant resolution (200 not 503); EXECUTE haiku b2, REVIEW no. State: MT-09b executing (b2, haiku).
- cost MT-09/15-exec-b2.json claude-haiku-4-5-20251001 turns 11 usd 0.07
- MT-09b: b2 COMPLETE (208 tests). Verify + gated publish (publisher prompt tightened: one commit, no fix-ups, no report commit).
- cost 16-verify-b2.json claude-haiku-4-5-20251001 turns 32 usd 0.17
- cost 18-publish-b2.json claude-haiku-4-5-20251001 turns 16 usd 0.1
- MT-09b: DONE (135e9eb, CI passed after b2; earlier failed CI a8803b5 fixed). Stray build-verify.log and test-verify.log left by the verifier (untracked; MT-09c executor deletes them). State: MT-09c executing (c1, haiku); start commit 135e9eb.
- cost MT-09/19-exec-c1.json claude-haiku-4-5-20251001 turns 91 usd 0.92
- MT-09c: c1 (haiku) header COMPLETE but digest says 217/219 tests pass (2 failing); treated as unfinished, re-planning (20-plan4).
- cost MT-09/20-plan4.json claude-opus-4-6 turns 15 usd 0.24
- cost MT-09/20-plan4b.json (retry after usage-limit error on 20-plan4.json) claude-opus-4-6 turns 30 usd 1.03
- USER INSTRUCTION 2026-09-30: update this progress document on completion of each step (status tables at the top + the step row + "Updated/next action" line, not only the run log). Done for MT-08; repeat for every step.
- Execution doc re-read (2026-09-30 18:4x): verify and publish run ONCE PER STEP (not per sub-step); code review only once at the end (runs/FINAL/) or on request; MT-09a/b were published per sub-step before this rule, MT-09c is the last sub-step so MT-09 gets one final verify + one publish. Planner's `REVIEW: yes` for MT-09c is deferred to the FINAL review (security-relevant: ManagementApiTenantDirectory token handling, RegisterCommand; list for the final reviewer). Planner call for MT-09c hit the usage limit once ("resets 6pm"), retry succeeded.
- MT-09c re-plan 4: EXECUTE haiku c2, brief = runs/MT-09/20-plan4.report.md (216 lines). No per-sub-step verify/publish (new rule). State: MT-09c executing (c2, haiku).
- cost MT-09/21-exec-c2.json claude-haiku-4-5-20251001 turns 27 usd 0.23
- MT-09c: c2 (haiku) COMPLETE (219 tests). All sub-steps done; running the single VERIFY of MT-09 + single PUBLISH of the remaining (c) changes via tail.sh.
- cost 22-verify-c2.json claude-haiku-4-5-20251001 turns 36 usd 0.27
- cost 24-publish-c2.json claude-haiku-4-5-20251001 turns 17 usd 0.12
- MT-09: verifier ACHIEVED locally, pushed 38ddbec (MT-09c) but CI FAILED (publish attempt 1/3; see 24-publish-c2.report.md). Re-planning (26-plan5).
is_error False
- cost MT-09/26-plan5.json claude-opus-4-6 turns 26 usd 0.43
- MT-09 re-plan 5: CI failure = gitleaks flagged hardcoded JWT-looking test token in ManagementApiTenantDirectoryTests.cs; EXECUTE haiku (d1), VERIFY light. State: MT-09 fix executing (d1, haiku); publish attempts 1/3.
- cost MT-09/27-exec-d1.json claude-haiku-4-5-20251001 turns 17 usd 0.1
- MT-09 d1 COMPLETE (219 tests). Light verify + publish (attempt 2 of 3).
- cost 28-verify-d1.json claude-haiku-4-5-20251001 turns 22 usd 0.1
- cost 30-publish-d1.json claude-haiku-4-5-20251001 turns 19 usd 0.15
- MT-09: DONE. Final commit 1727d11, CI passed. Counters: executor haiku 6 runs (a1,a2,b1,b2,c1,c2,d1 incl. fixes), publish attempts 3 (2 CI failures: test auth config; gitleaks JWT-looking token), no per-step code review (FINAL review pending, see list below). Start commit for MT-10: 1727d11. Stray files: none in the repo root. Items for the FINAL code review: ManagementApiTenantDirectory token handling, RegisterCommand, RegistryFunctions authorization (trustedDeployers, principal matching), CachingTenantDirectory. State: MT-10 planning.
is_error False
- cost MT-10/01-plan.json claude-opus-4-6,claude-sonnet-4-6 turns 42 usd 1.7
- MT-10 planned: SPLIT into MT-10a (lines 26-110), MT-10b (111-190), MT-10c (191-367) of runs/MT-10/01-plan.report.md; haiku; one VERIFY + one PUBLISH after MT-10c. State: MT-10a executing (a1, haiku); start commit 1727d11.
- cost MT-10/02-exec-a1.json claude-haiku-4-5-20251001 turns 32 usd 0.26
- MT-10a: a1 (haiku) COMPLETE (no verify/publish yet). State: MT-10b executing (a1, haiku).
- cost MT-10/03-exec-b1.json claude-haiku-4-5-20251001 turns 74 usd 0.9
- MT-10b: b1 (haiku) COMPLETE. State: MT-10c executing (c1, haiku).
- cost MT-10/04-exec-c1.json claude-haiku-4-5-20251001 turns 96 usd 0.87
- MT-10c: c1 (haiku) COMPLETE (36 Management tests). All sub-steps done; single VERIFY + single PUBLISH of MT-10 via tail.sh.
- cost 05-verify-c1.json claude-haiku-4-5-20251001 turns 18 usd 0.13
- MT-10 verify+publish attempt: API rate limit hit (resets 11:40pm CET). Will retry after short wait (attempting at ~00:00 UTC, ~45 min from now). State: MT-10 waiting for rate-limit reset.
- MT-10 retry verify+publish (rate limit likely passed). State: MT-10 verify+publish attempt 2.
- cost 05-verify-c1.json claude-haiku-4-5-20251001 turns 32 usd 0.23
- cost 07-publish-c1.json claude-haiku-4-5-20251001 turns 19 usd 0.16
- MT-10: DONE. Final commit 32b26e9, CI passed. Counters: executor haiku 3 runs (a1, b1, c1, all COMPLETE), one verify, one publish attempt. No per-step code review (FINAL review pending). Start commit for MT-11: 32b26e9. State: MT-11 planning.
is_error False
- cost MT-11/01-plan.json claude-opus-4-6,claude-haiku-4-5-20251001 turns 34 usd 1.32
- MT-11 planned: SPLIT into 4 sub-steps: a (scaffold/shell/service/gate, lines 18-180), b (app/tenant/team pages, 181-261), c (users/invites, 262-324), d (tests, 325-408); haiku; one VERIFY + one PUBLISH after d. State: MT-11a executing (a1, haiku).
- cost MT-11/02-exec-a1.json claude-haiku-4-5-20251001 turns 144 usd 1.56
- MT-11a: a1 (haiku) COMPLETE. Angular app built. State: MT-11b executing (b1, haiku).
- cost MT-11/03-exec-b1.json claude-haiku-4-5-20251001 turns 69 usd 0.64
- MT-11b: b1 (haiku) COMPLETE. State: MT-11c executing (c1, haiku).
- cost MT-11/04-exec-c1.json claude-haiku-4-5-20251001 turns 85 usd 0.65
- MT-11c: c1 (haiku) COMPLETE. State: MT-11d executing (d1, haiku - final sub-step).
- cost MT-11/05-exec-d1.json claude-haiku-4-5-20251001 turns 68 usd 0.7
- MT-11d: PARTIAL (tests not fully running; TestBed issue). Re-planning (02-plan2).
is_error False
- cost MT-11/02-plan2.json claude-opus-4-6 turns 22 usd 0.64
- MT-11 re-plan 2: EXECUTE haiku d2 to fix TestBed/Vitest config (.plans/multi-tenancy-v1/runs/MT-11/02-plan2.report.md lines 70+). State: MT-11 d2 executing.
- cost MT-11/06-exec-d2.json claude-haiku-4-5-20251001 turns 96 usd 0.92
- MT-11 d2: PARTIAL (11/20 tests passing; 9 fail in accept-invite and team-detail). Re-planning (03-plan3).
is_error True
- cost MT-11/03-plan3.json claude-opus-4-6 turns 8 usd 0.28
is_error False
- cost MT-11/03-plan3.json claude-opus-4-6 turns 10 usd 0.58
- MT-11 plan 3: single root cause found (async ngOnInit not awaited); EXECUTE d3 to fix all 9 tests with pattern change. State: MT-11 d3 executing.
- cost MT-11/07-exec-d3.json claude-haiku-4-5-20251001 turns 30 usd 0.21
- MT-11 d3: COMPLETE (all 226 tests pass). All sub-steps done; single VERIFY + PUBLISH of MT-11 via tail.sh.
- cost 00-verify-d3.json claude-haiku-4-5-20251001 turns 52 usd 0.26
- cost -publish-d3.json claude-haiku-4-5-20251001 turns 17 usd 0.13
- MT-11: DONE. Final commit ea3fe03, CI passed. Counters: planner 1 initial + 2 re-plans; executor haiku 4 sub-steps (a,b,c,d1) + d2 config fix + d3 async fix (3 iterations to reach 100% test pass); one verify, one publish. Start commit for MT-12: ea3fe03. State: MT-12 planning.
- 2026-10-21 MT-15: DONE (interactive). **0.2.0 published** through `publish.yaml` (workflow_dispatch, run 39665350794, from main at 01bfaee): `PS.AppPlatform`, `PS.AppPlatform.Functions` and `PS.AppPlatform.Templates` 0.2.0 pushed to GitHub Packages ("Your package was pushed" for each). Retrieval was not checked from here (the operator-side `gh` token lacks `read:packages`); Gate F's first restore is that check. No git tag or GitHub release was created for it (the previous release is `v0.1.0`). Template: `--tenancy none|single|multi` (the CLI name follows the host file, so `--tenancy`, not the plan's `--Tenancy`), `--management-url`, `--management-audience`; `Manifest`, an example tenant-owned `Item` (entity, migration `110`, endpoints), tenancy wiring, a registering deploy workflow, README and deployment docs; `PlatformVersion` default `0.2.0`. `templates/test-template.sh` (run in CI as the `template` job) generates all three variants in a throwaway hive, checks files/settings/docs, builds each against locally packed packages and checks `functions.metadata`. It found two real defects on its first runs: a generated v1 app (`--tenancy none`) did not restore because `System.Security.Cryptography.Pkcs 10.0.0` fails NuGet audit under warnings-as-errors (pinned to 10.0.13 in the template's `Directory.Packages.props`), and the tenancy `Program.cs` lacked a `using`. `app-deploy.yaml`: `register`, `management_url`, `management_audience`; inputs are checked before any change and registration runs before the new code is published. `infra/app.bicep`: `managementUrl`/`managementAudience` -> `tenancy__management__*` settings (the management app passes neither). `docs/multi-tenancy.md` is now the complete reference (concepts, quick start, anonymous endpoints, login flow, registration, operator runbook, caching) and is linked from the README, auth-setup and provisioning docs. `VersionPrefix` 0.2.0; npm packages 0.2.0 (npm packages are not published anywhere: consumers use `file:` paths). Not done: the starters (still do not exist); `--register` through a real deployment (first exercised by Gate F: it is also the first use of a deploy principal's token against the registry, the open observation from Gate E). The template's `Frontend` option still points at starter folders that do not exist.
- 2026-10-21 MT-14: DONE (interactive). Angular: `TenantService`, `tenantGuard`, `provideTenancy`, `ps-tenant-picker`/`-switcher`/`ps-not-registered`, `TENANT_SESSION`, `TENANT_SWITCHED` (default: reload the page after a switch); the library got a Vitest + Angular-plugin test runner (it had none; its old spec was never run and was written for a design that no longer existed). React: `TenantProvider`, `useTenant`, `TenantGate`, `TenantPicker`, `TenantSwitcher`; `PlatformProvider` supplies the session. `TenantSession.ready()` added. Management UI: `adminGuard` now uses `TenantService.hasRole('admin')` (no second `me/tenants` call), `provideTenancy()`, switcher in the header (hidden in Single mode); Vitest needs `preserveSymlinks` + `dedupe` for the linked libraries. Deviations: **no starters exist** (v1 Steps 26–27), so the step's starter edits and the manual flow against MultiTenantSample with a starter were not done; the Angular components are exercised by the Management app (Single mode) and by tests, the React ones by tests only. Picker/switcher styling: components carry `ps-*` class names and no styles of their own, since there is no design system to borrow from. Packages `@PS/app-client-angular` and `@PS/app-client-react` are 0.2.0.
- 2026-10-21 MT-13: DONE (interactive, no subagents). `TenantSession` + `ApiClient.getHeaders/onErrorCode` + `createPlatformClient` wiring in `@PS/app-client` 0.2.0 (Angular/React peer ranges now `^0.2.0`). Found and fixed on the way: `TaskPoller` requested `/api/tasks` against an API root of `/api` (`/api/api/tasks` in every real app; the tests used a base URL without `/api` and hid it), and a poller that was never started polled on `visibilitychange`. The management UI's `MyTenantResponse` used `id`; the API sends `tenantId`. Operator dropped the v1 Step 28 dependency as circular.
- 2026-10-21 MT-12: DONE. Not run through the controller: done interactively with the operator (deployment, workflow, 25 commits on `main`, start 496603e). Gate E passed, 12/12. Counters: no planner or executor subagents; every push deployed and CI passed. The MT-01–MT-11 code needed fixes in the platform, the Angular client and the management UI before the gate could pass (listed in the Gate E section), which suggests the FINAL code review should look at the same areas. State: MT-13 blocked on v1 Step 28.

---

## MT-12 / GATE E: PASSED (2026-10-21)

The management app is deployed at `https://psmanagement-api.azurewebsites.net` and all 12 checks
pass. The first admin was created by the deployment (`--bootstrap-admin` after `--migrate`).

### Checklist

P = the operator, a personal Microsoft account. Q = a second identity from the operator's own
Entra tenant. Verified by the operator in a browser unless noted.

| # | Check | Result |
|---|---|---|
| 1 | Workflow run | PASS. Migrate applied 4 scripts incl. `100_CreateRegistry`; self-registration created `management`; bootstrap created the admin. Re-run: "Database is up to date", "already registered", admin re-assigned idempotently. |
| 2 | `/api/health`, `/configuration.json` anonymous | PASS. 200; config has `auth` and `tenancy.mode = Single`. (Mode was `None` until the registration-order bug below was fixed.) |
| 3 | Admin API without a token | PASS. 401. |
| 4 | P signs in | PASS. `/applications` lists `management`. |
| 5 | P creates Q with no role and an invite link | PASS. |
| 6 | Q opens the link, signs in, accepts | PASS. |
| 7 | Q without `admin` | PASS. "No Access" page with Q's oid/tid. |
| 8 | Q's token on `GET /api/admin/applications` | PASS. 403. |
| 9 | P grants Q `admin` | PASS. Q gets access; removing it removes access again. |
| 10 | Remove P's admin, then Q's | PASS. The second removal is refused with `last_admin`. |
| 11 | Invite link opened again | PASS. Refused as already used. |
| 12 | Easy Auth | PASS. `az webapp auth show` reports `enabled: false`. |

### Observations the step asked to record

- Token version: the API registration has `requestedAccessTokenVersion: 2`. Sign-in with a personal
  account and with a work account from the home tenant both validated against the `common`
  configuration.
- A managed-identity call to this API was not made in this step; the registry lookup used by other
  apps arrives in Phase 3. The issuer check for managed-identity tokens is therefore still untested.

### Deviations from the step

- **App name `psmanagement`, not `management`.** The storage account name `managementstorage` is
  taken globally. Resources: `psmanagement-api`, `psmanagementstorage`, database `psmanagement`,
  identity `id-psmanagement`, resource group `Management`. Public URL
  `https://psmanagement-api.azurewebsites.net`. `management-deploy.yaml` passes
  `app_name: psmanagement`.
- **Deploy principal.** A new Entra app `appplatform-deploy` was created for GitHub OIDC (federated
  credentials for `environment:prod`, once by name and once by the repo's immutable-id subject
  `repo:PatrickSchop@74044319/AppPlatform@1373337033:environment:prod`). Roles: Contributor and
  Storage Blob Data Contributor on `Management`, SQL Server Contributor on `ApplicationsShared`.
  Repo secrets `AZURE_CLIENT_ID/TENANT_ID/SUBSCRIPTION_ID`; `registry__trustedDeployers__0` is its
  object id. `db_owner` for it and read/write/ddladmin for `id-psmanagement` were granted by SQL, as
  `infra/sql-user.sql` describes.
- **Bootstrap identity.** The first bootstrap used the oid/tid of the `az` login
  (`d9118bef-…` / `6f033fd3-…`), which is not what the app sees for a personal account. Corrected to
  the identity the app sees (`00000000-…-fe3e675110b9` / `9188040d-…`) by changing the repo
  variables and re-running the deployment. The wrong user row was then deleted by SQL, in a
  transaction. This is the one manual database edit outside the step.
- **"No manual SQL or portal steps" is not strictly met.** The Azure setup above (deploy principal,
  role assignments, SQL users) is manual, as is the wrong-bootstrap cleanup.
- **Q is a member of the operator's own tenant**, not a personal account or another organisation.
  A user from a different tenant (`p.schop@devtalents.nl`) cannot sign in until that tenant's admin
  consents to the app (AADSTS500011); see "Open points".

### Defects found and fixed to get through the gate (all in `main`)

The step could not pass with MT-01..MT-11 as delivered. Fixed forward:

- CI/build: NuGet source mapping (`nuget.config`, NU1507); `@emnapi/*` pinned in the WebApp
  lockfile; `rxjs` declared for the Angular client; client libraries built before the frontend
  (`frontend_prebuild_command`); `--yes` removed from `az sql server firewall-rule delete`; the
  migration steps now get a database connection and `azureIdentity__type=azureCli`; caller
  workflow permissions; `clients/**` and `src/**` trigger a deploy. CI now also runs the client
  tests and the Management WebApp tests and build (new `frontend` job).
- Platform: `AddPlatformTenancy` used `TryAdd` for `TenancyMode`, so an app calling
  `AddPlatformData` first ran with tenancy off and the registry roles were never applied;
  `CachingTenantDirectory` disposed its DI scope before the lookup ran; `GET /api/me/tenants`
  enforced `requiredRole` (now `AuthenticatedOnly`, as the docs require); the SPA fallback was
  served as `application/octet-stream` with a one-year `immutable` cache header.
- Management API: the invitation endpoint looked the acting admin up by Entra oid as if it were
  the registry user id (always 401); creating a user left them without a team, so they were
  invisible and could not be added or invited. `POST admin/applications/{appId}/users` now
  validates, creates the user, adds them to a team with roles and returns the first invitation
  link. The last-admin guard counted the user being changed. `Tenancy` is serialised as a string.
- Angular client: `ng-packagr` build for `@PS/app-client-angular` (the `tsc` build had no Angular
  metadata and needed the JIT compiler); `zone.js` polyfill; MSAL `initialize()`; redirect
  sign-in instead of popup; active account restored; configured scopes; `fetch` called as a method
  ("Illegal invocation"); base URL and path joined with one slash; an error body read once; an
  empty 200 treated as success; `ApiClient.patch`; "sign in with a different account".
- Management UI: models aligned with the API contracts and strict template checking on (no
  `@ts-nocheck`); stubbed pages completed (row navigation, tenancy, counts, disabled flag, roles);
  sidebar links (`routerLink` was not imported); accept-invite looped through sign-in for an
  unregistered invitee; create-user button was always disabled; error codes were read from the
  wrong field; role checkboxes now show the server state after a refused change; failures other
  than sign-in show an error page instead of "No Access".

### Open points

- The application has no Application Insights, so a server-side exception is only visible if it
  can be reproduced. One 500 on `PATCH .../members/{id}/roles` (enabling `admin`) was seen once and
  could not be reproduced against a local SQL Server with the real migrations; it did not recur
  after the fixes above. Consider adding Application Insights to `infra/app.bicep`.
- Signing in from another Entra tenant needs that tenant's admin to consent. Alternatives
  (B2B guests with the SPA signing in against the home tenant) were discussed and not adopted.
- Browsers that cached the earlier octet-stream responses (one-year immutable) needed their site
  data cleared once.
- Phase 3 (MT-13 onward) starts from code that changed during this step (platform tenancy
  registration, `CachingTenantDirectory`, `ApiClient`, the Angular client build). Re-read those
  before relying on earlier step notes.
- The untracked `.plans/multi-tenancy-v1/runs/**` files were not committed.

**Next:** MT-13.
