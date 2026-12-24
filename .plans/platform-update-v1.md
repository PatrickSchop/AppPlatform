# Platform update v1: carry the Management app's lessons into the platform

## Context

`tiny-app-platform-v1` built the platform: the `PS.AppPlatform` engine, the `PS.AppPlatform.Functions` shims, the
`tinyapp` template, the TypeScript clients and the Angular starter. `multi-tenancy-v1` then built
`apps/Management`, the first real app on it, and deployed it (Gate E passed). We now treat the platform
as validated. Building Management also produced things the platform does not have yet:

- **Waiting for a paused database.** Commit 90f7a48 added this to Management only: `--migrate` exit
  code 3 plus a retry loop in the deploy workflow, an optional free serverless database, a
  `health__checkDatabase` app setting, and a spinner in the WebApp that waits until the database answers.
- **A design system.** Commit 00c51e1 added brand tokens with light and dark themes. The starter
  (commit ecbf782) then added shared building blocks and styles for the `ps-*` components. None of
  this is in a package, so every app copies it.
- **Workarounds.** Management uses type casts, hand-written DI wiring and hand-listed shim globs. Each
  one points at a gap in the platform.

This plan closes those gaps. It is executed **before** [management-update-v1.md](management-update-v1.md),
which then moves Management onto the result and removes its local copies. Each step here is one commit.
After each step, `dotnet build`, `dotnet test` and the client tests pass, and the platform's own apps
(`samples/*` and `starters/angular`) keep working, with Management still building unchanged.
Management may keep its local copies until its own plan runs, so no step here edits `apps/Management`,
except where noted to keep it compiling.

Execution rules from `tiny-app-platform-v1.md` §7 apply: strictly in order, green build and tests per
step, commit and push, and update `platform-update-v1-progress.md` after every step.

---

## Security decisions

These were open points in the review and are now decided. Steps refer to them by number.

### S1. The database probe in `/api/health` stays anonymous, but is limited and cached

**Problem.** `GET /api/health` is `[AllowAnonymous]`. When `health:checkDatabase` is on, every call
opens a SQL connection, so anyone can do two things:

- Keep a serverless database from pausing. `autoPauseDelay` is 60 minutes, so one request an hour is
  enough.
- Burn the free offer's 100,000 vCore seconds. A database kept awake at its 0.5 vCore minimum uses
  them up in about 2.3 days. Because `freeLimitExhaustionBehavior` is `AutoPause`, the app is then
  down for the rest of the month. That is a cheap denial of service.

**Why it stays anonymous.** The SPA has to wait before sign-in (the MSAL redirect and route guards come
after), and apps can have anonymous pages, so the probe cannot require a token. Requiring one would
also not close the hole: with the `common` audience (v1 §2(4)), any Microsoft account can get a token
and call an authenticated endpoint that touches the database.

**Decision.**

1. The probe runs only where it is needed. `infra/app.bicep` sets `health__checkDatabase=true` only
   when the database is serverless (`sqlFreeOffer` is on, or `sqlSkuName` starts with `GP_S_`).
   Provisioned databases never pause, so their apps report `skipped` and never open a connection from
   an anonymous request.
2. Results are cached per instance, and only one probe runs at a time (single flight). An `ok` result
   is cached for 30 seconds and an `unavailable` result for 3 seconds. Concurrent callers share the
   probe that is already running. The number of SQL connections therefore no longer depends on the
   request rate.
3. The 500 response no longer echoes `ex.Message`. It returns `{ "status": "error" }` and logs the
   exception.
4. The remaining risk is accepted and documented in `docs/security.md`: a determined caller can still
   keep a serverless database awake with one request every 30 seconds or more. The documentation says
   so, says the same is true of any authenticated endpoint under `common`, and recommends a
   provisioned SKU for an app that must not be stoppable this way. `infra/app.bicep` gains an
   optional metric alert on the database's `free_amount_remaining` (param
   `freeOfferAlertEmail`, off when empty).

### S2. The client waits for a limited time and backs off

The current Management loop polls every second, forever. A database that does not exist, or a
broken deployment, shows an endless spinner and makes 3,600 requests an hour per open tab. The
platform version (step P1):

- backs off: 1 s, then 2 s, then 5 s, and stays at 5 s;
- gives up after `timeoutMs`, which defaults to 180 s, and then shows a failed state with a
  "Try again" action;
- stops while the tab is hidden (`visibilitychange`), as `TaskPoller` already does.

### S3. Configuration is validated at startup and fails closed

Every options class that gates access is registered with
`AddOptions<T>().Bind(section).Validate(...).ValidateOnStart()`, so a missing value stops the host
before it serves a request. Today it either throws later or, as in Management's `Program.cs`, the
check silently passes when the key is absent. The platform gets a small helper (step P6) and uses it
for:

- `TenancyOptions`: `mode` and `directory` are consistent;
- `ManagementDirectoryOptions`: `url` and `audience` are required when `directory=management`. This
  replaces the hand-written check in `TenancyServiceBuilder`;
- `PlatformAuthenticationOptions`: `clientId` is not the all-zero placeholder outside `Development`.
  Today a placeholder id makes every token fail validation, so this is not a hole, but it fails
  confusingly.

The management plan applies the same helper to `RegistryOptions`.

### S4. One error contract: `{ "error": "<code>", "message"?: "<text>" }`

The client already branches on `body.error` (`clients/app-client/src/api-client.ts:103`).
`BackgroundTaskEndpoints`, however, puts English sentences in `error` ("Invalid task ID format"), and
apps have started probing `code` and `error.error` as well. The decision:

- `error` is always a stable `snake_case` code.
- An optional `message` field carries human-readable text.
- Neither field ever contains exception text.

`BackgroundTaskEndpoints`, `DatabaseEndpoints` and `HealthEndpoints` are brought in line (step P5),
and the contract goes into `docs/security.md`, `docs/creating-an-app.md` and the client README.

### S5. A migration retry only covers "database is resuming"

`DatabaseMigrator.CanConnectAsync` swallows every exception, so `--migrate` returns exit code 3 for a
login failure or a firewall block too, and the deploy then retries a misconfiguration 8 times over
about 3 minutes. The decision: exit code 3 only for SQL errors that mean "temporarily unavailable"
(40613, 40197, 40501, 49918, 49919, 49920, plus a connect timeout; see P2). Error 4060, "cannot open
database", is deliberately not transient, because a wrong database name produces it too.
A login failure (18456), a firewall block (40615) or any other error returns 1 at once, with the
reason printed. The migrator gets a
`ProbeConnectionAsync` that returns `{ Available, Transient, Reason }` instead of a bare bool.

### S6. The deferred FINAL security review runs as a step of this plan

`multi-tenancy-v1` deferred its code review to a FINAL pass that never ran (progress file, MT-09 and
MT-10 notes). Its platform half is step P11 here. The management half is in the management plan.

---

## Steps

The executable step documents are in [platform-update-v1/](platform-update-v1/README.md). Where
they differ from this summary (for example `<ps-startup>` instead of `<ps-startup-gate>`), the step
documents win; their README lists the deviations and why.

### P1. Database wait in the client libraries (A1, S2)

**Why.** Every app on a serverless database needs this; today only Management has it.

`@patrickschop/app-client`, new `src/database-wait.ts`:

```ts
export type DatabaseStatus = 'waiting' | 'ready' | 'failed';
export interface HealthResponse { status: string; version?: string; environment?: string;
  database?: 'ok' | 'unavailable' | 'skipped'; }
export interface WaitForDatabaseOptions {
  timeoutMs?: number;              // default 180_000
  delaysMs?: number[];             // default [1000, 2000, 5000]; last value repeats
  signal?: AbortSignal;
  onAttempt?(attempt: number, health: HealthResponse | null): void;
}
/** Resolves 'ready' when /api/health reports database ok or skipped, 'failed' on timeout. */
export function waitForDatabase(api: PlatformApi, options?: WaitForDatabaseOptions): Promise<'ready' | 'failed'>;
```

- A failed fetch (the Function App is cold-starting) counts as "keep waiting", as in Management's
  version.
- Polling pauses while `document.hidden`.
- `createPlatformClient()` does not wait by itself. Waiting is an app decision.

`@patrickschop/app-client-angular`:

- `DatabaseStatusService` (`providedIn: 'root'`) has a `status: Signal<DatabaseStatus>`, a
  `start()` that is idempotent and calls `router.initialNavigation()` once the status is `ready`,
  and a `retry()`.
- `<ps-startup-gate message="...">` shows its projected content when the status is `ready`, a
  spinner with a delayed message while `waiting`, and the message, a "Try again" button and
  `ps-startup-failed` when `failed`. Class hooks: `ps-startup`, `ps-startup-spinner`,
  `ps-startup-message`, `ps-startup-failed`. The default look comes from the P3 stylesheet.
- Usage, documented in the README: `provideRouter(routes, withDisabledInitialNavigation())`, then
  wrap the shell in `<ps-startup-gate>`. The gate calls `start()` in `ngOnInit`. A provider cannot
  add the router feature for the app, so this stays two explicit lines. The README explains why:
  the route guards query the database.

`@patrickschop/app-client-react`: `useDatabaseStatus()` (a `useSyncExternalStore` over a small store
in core) and `<StartupGate fallback failed>`.

**Tests.** Core (fake fetch and timers):
- `ok` resolves `ready`;
- `skipped` resolves `ready` at once;
- `unavailable` twice, then `ok`, makes 3 calls with delays of 1 s and 2 s;
- a fetch rejection is retried;
- the timeout resolves `failed`;
- abort stops polling;
- nothing is polled while the tab is hidden.

Angular:
- the gate renders its content only when `ready`;
- `initialNavigation` is called exactly once;
- retry after `failed` works.

React: the equivalent.

**Files:**
- `clients/app-client/src/database-wait.ts` and `index.ts`
- `clients/app-client-angular/src/lib/database-status.service.ts`
- `clients/app-client-angular/src/lib/components/startup/startup-gate.component.ts` and `public-api.ts`
- `clients/app-client-react/src/startup.tsx`
- READMEs

### P2. Migration connection probe and exit codes (A3, S5)

- In `src/PS.AppPlatform/Data/DatabaseMigrator.cs`, add
  `Task<ConnectionProbe> ProbeConnectionAsync(CancellationToken)` to `IDatabaseMigrator`.
  - It catches `SqlException` and walks `Errors` for the transient numbers in S5.
  - It also treats `TimeoutException`/`OperationCanceledException` from the connect as transient.
  - Everything else is non-transient and carries `Reason = ex.Message` (console output only, never an
    HTTP response).
  - `CanConnectAsync` stays, implemented as `(await ProbeConnectionAsync()).Available`.
- In `src/PS.AppPlatform/Hosting/MigrateCommand.cs`: exit 3 only when `!Available && Transient`;
  exit 1 with the reason printed otherwise.
- Check the order of the commands that run after migrate in `.github/workflows/app-deploy.yaml`.
  Bootstrap and register run after a successful migrate, so the database is awake by then. Add a
  comment saying so; no retry is needed there.
- Document exit codes 0, 1 and 3 in `src/PS.AppPlatform/README.md`, `docs/provisioning.md` and the
  template's `docs/deployment.md`.

**Tests**, extending `tests/PS.AppPlatform.Tests/CommandLineTests.cs`:
- a transient probe gives 3;
- a non-transient probe gives 1 and `InitializeDatabaseAsync` is not called;
- a `SqlException` classifier unit test (build `SqlException` through the
  `SqlErrorCollection` reflection helper, or isolate the classifier on error numbers so it is
  testable without one).

### P3. Shared stylesheet in `@patrickschop/app-client` (A5)

**Why.** The tokens exist twice. The building blocks exist only in the starter. The `ps-*`
components have no styles. Plain CSS in the framework-neutral core package serves Angular, React and
plain HTML alike.

- Add `clients/app-client/styles/platform.css`, with `"files"` and `"exports": { "./styles/platform.css": ... }`
  in its `package.json`. Plain CSS with custom properties, no SCSS, so it works everywhere. Contents:
  1. **Tokens**, taken from `starters/angular/src/styles.scss`. Light and dark themes,
     `prefers-color-scheme`, and the `data-theme` override.
     - Brand tokens `--color-primary`, `--color-on-primary`, `--color-primary-hover` and
       `--color-primary-text` are defaults that an app overrides in its own `:root` block.
     - Add the tokens the pages need but do not have: `--color-danger`, `--color-on-danger`,
       `--color-success-bg`, `--color-success-text`, `--color-warning-bg`, `--color-focus`,
       `--radius`, and `--space-1` to `--space-4`. Each one has a light and a dark value, with
       contrast checked to at least 4.5:1 for text.
  2. **Base**: body, headings and form-control font inheritance.
  3. **Building blocks**, from the starter: `.btn-primary`, `.btn-secondary`, a new `.btn-danger`,
     `table`, `.badge` plus `.badge-success`, `.badge-muted` and `.badge-warning`, `.card`,
     `.form-field`, and a dialog base (`.dialog-backdrop`, `.dialog`), because Management's confirm
     and invite dialogs need one.
  4. **Component styles** for every `ps-*` class hook in the libraries: task progress, tenant
     picker, tenant switcher, not-registered, startup gate (P1) and toast (P4).
- Fonts stay an app choice. The stylesheet names `--font-main` and `--font-heading` with system
  fallbacks. The `<link>` to Google Fonts stays in each app's `index.html`.
- The starter's `styles.scss` becomes `@import '@patrickschop/app-client/styles/platform.css';` plus
  a brand override block. Add the import path to `angular.json` `styles` if it is cleaner.
- Update the template copy with `starters/sync-to-template.sh`.

**Tests.**
- A Vitest test in core parses the CSS and asserts that every token is defined in both themes.
- A test in each adapter asserts that each `ps-*` class used in a component template appears in
  `platform.css`, which guards against drift.

### P4. Shared UI pieces in the Angular adapter (B2)

These are identical copies in Management and the starter today:

- `ToastService` and `<ps-toast>` go into `@patrickschop/app-client-angular`. They keep the starter's
  API (`show(message, type)`, `remove(id)`) and use the class hooks `ps-toast`, `ps-toast-info`,
  `ps-toast-error` and `ps-toast-warning`.
- `describeApiError(error, codeMessages?)` goes into `@patrickschop/app-client`. It is a pure
  function over `ApiError` that implements the S4 contract: it looks up `body.error` in the map, then
  falls back to `body.message`, then to `HTTP <status>`, then to "could not be reached". It replaces
  both copies of `error-messages.ts`. Apps pass their own code map.
- The error page stays app-owned. It is route-specific and only 20 lines.
- In the starter, delete `src/app/shared/toast.*` and `error-messages.ts` and use the library.
- **Not** moved: the breadcrumb and confirm dialog. Only Management has them, and they are
  app-specific. The dialog base class comes from P3.

**Tests:** move the existing toast specs into the library, and unit-test `describeApiError` for
every branch.

### P5. Error contract (S4)

- `src/PS.AppPlatform/Endpoints/BackgroundTaskEndpoints.cs`: change the `error` values to codes
  (`invalid_task_id`, `task_not_found`, `body_required`, `invalid_body`, `task_type_required`,
  `unknown_task_type`) and move the existing English text to `message`.
- `DatabaseEndpoints.cs`: `{ error: "api_migration_disabled", message: ... }`.
- `HealthEndpoints.cs`: `{ status: "error" }` with no message (S1.3).
- Add a public `PlatformErrors` static class of code constants in `PS.AppPlatform.Endpoints`, which
  `FunctionAuthorizationMiddleware` and the tenancy resolver codes (`unauthorized`, `forbidden`,
  `not_registered`, `tenant_forbidden`, `tenant_required`) also use, so apps reuse it.
- `ApiClient` keeps reading `error`, and `ApiError` gains a `code` getter (`body?.error` when it is a
  string).
- Document the contract in `docs/creating-an-app.md` (section "Returning errors") and in
  `docs/security.md`.
- **This is a breaking change** to the response body of the task endpoints. It ships in a minor
  0.x release, as `docs/versioning.md` allows before 1.0, and is called out in the release notes.

**Tests:** update the existing endpoint tests to assert codes, and add a test that no platform
endpoint response contains an exception message (force a throw through each endpoint and inspect the
body).

### P6. Options validation helper (S3)

- `src/PS.AppPlatform/Hosting/PlatformOptionsExtensions.cs`:
  `services.AddValidatedOptions<T>(configuration, sectionName, Func<T, IHostingEnvironment?, IEnumerable<string>> validate)`.
  It is `AddOptions<T>().Bind(...).Validate(...)` plus `ValidateOnStart()`, and the message lists
  every failure.
  - Command-line runs (`PlatformCommandLine`) do not start a host. The helper therefore also exposes
    `ValidateNow<T>(IServiceProvider)`, which `PlatformCommandLine.RunAsync` calls for the options
    the command needs.
- Use it in `TenancyServiceBuilder`. Replace the inline `ManagementDirectoryOptions` check, and make
  `tenancy:directory=local` without a registered directory a startup error instead of the current
  throwing factory.
- Use it for `PlatformAuthenticationOptions` (placeholder `clientId` outside `Development`).
  `samples/*` configuration keeps working because those run as Development.

**Tests:**
- a host build with each invalid configuration fails at start, through `IHost.StartAsync` and not
  `Resolve`, following the v1 §5 lesson;
- a valid configuration starts;
- a placeholder `clientId` in Development is allowed.

### P7. Tenant directory registration helper (B5)

**Why.** Management copies the five lines of `CachingTenantDirectory` wiring from the `management`
branch of `TenancyServiceBuilder`, and the `local` sentinel's error message tells apps to do it by
hand (and gets the lifetime wrong: it says scoped, Management correctly registers the cache as a
singleton).

- Add `services.AddTenantDirectory<TDirectory>() where TDirectory : class, ITenantDirectory` in
  `src/PS.AppPlatform/Tenancy/TenancyServiceBuilder.cs`. It registers `TDirectory` as scoped and
  `ITenantDirectory` as a singleton `CachingTenantDirectory` around it, so caching is never
  forgotten.
- The `management` branch uses it internally. `ManagementApiTenantDirectory` is a singleton today,
  and scoped is fine for it.
- The `local` error message now says `services.AddTenantDirectory<YourDirectory>()`.
- Document it in `docs/multi-tenancy.md`.

**Tests:**
- a resolved `ITenantDirectory` is the caching wrapper;
- two lookups for the same `(oid, tid)` reach `TDirectory` once;
- a missing registration with `directory=local` fails at start (P6).

### P8. In-repo apps include shims through the targets file (B6)

**Why.** `samples/SampleApp`, `samples/MultiTenantSample` and `apps/Management` hand-list the shim
globs because a ProjectReference does not flow `build/*.targets`. A new shim folder would silently
miss them, and the `PlatformTenancy` property does nothing for them.

- The targets file uses `$(MSBuildThisFileDirectory)../endpoints`, so a direct
  `<Import Project="..\..\src\PS.AppPlatform.Functions\build\Ps.AppPlatform.Functions.targets" />`
  works unchanged.
- Replace the `<Compile Include>` blocks in both samples with that import, and keep
  `<PlatformTenancy>true</PlatformTenancy>` in `MultiTenantSample`.
- Add a shared `build/InRepoApp.props` at the repo root (imported by in-repo apps) that does the
  import, so the path is written once. Management adopts it in its own plan.
- Fix the file-name casing while doing this: `Ps.AppPlatform.Functions.targets` against the package
  id `PS.AppPlatform.Functions`. NuGet only auto-imports `build/<PackageId>.targets`. Check how the
  `.csproj` packs it, and pin it down with the template test (the generated app's
  `functions.metadata` already proves injection works, so rename only if the pack maps it).
- Remove the explanatory comment blocks that described the workaround from the sample `.csproj`
  files.

**Tests:** CI's existing `functions.metadata` checks for SampleApp and MultiTenantSample must list
the same functions before and after. Diff the files in the step report.

### P9. Typed injection tokens: remove the need for casts (B3)

**Root cause.** `ApiClient` and `AuthClient` are classes with `private` members, which TypeScript
types nominally. The app installs `@patrickschop/app-client` once through `file:` and
`app-client-angular/dist` resolves its own copy, so `inject(API_CLIENT)` returns "a different
`ApiClient`". The result is `as unknown as ApiClient`, `// @ts-ignore` and `platformAuthInterceptor
as any` in Management and the starter alike.

- In `@patrickschop/app-client`, export interfaces `PlatformApi` (`get`, `post`, `put`, `patch`,
  `delete`) and `PlatformAuth` (`getAccount`, `getAccessToken`, `signIn`, `signOut`, `switchAccount`, `getError`,
  and `getAccountClaims()`, which returns `oid`/`tid` from the ID token claims MSAL already holds, so
  apps stop decoding access tokens themselves).
  `ApiClient`/`AuthClient` `implements` them. Interfaces are structural, so two copies stay
  compatible.
- Type `API_CLIENT` as `InjectionToken<PlatformApi>` and `AUTH_CLIENT` as
  `InjectionToken<PlatformAuth | null>`. Do the same for the React context types.
- Make `@patrickschop/app-client` a pure `peerDependency` of the adapters and keep it out of their
  build output, so only one runtime copy exists. Verify with `npm ls @patrickschop/app-client` in
  the starter.
- Check that `platformAuthInterceptor` compiles in the starter's `withInterceptors([...])` without
  `as any`. If the remaining mismatch is a duplicate `@angular/common/http`, add `"preserveSymlinks":
  true` to the starter's `tsconfig.json` (the Vitest config already has it) and record why.
- Remove every cast from `starters/angular` and the template copy.

**Test:** `tsc --noEmit` on the starter is part of `npm run build`. Add a lint step to CI that fails
on `@ts-ignore` and `as unknown as` under `starters/` and `templates/content/`.

### P10. Starter, template and infra adopt P1–P9 (A4, A6)

**Starter** (`starters/angular`):
- `<ps-startup-gate>` around the shell and `withDisabledInitialNavigation()` (P1);
- the stylesheet (P3), toast and `describeApiError` (P4), and the casts removed (P9).

**Document title.** `provideAppPlatform()` sets `document.title` from the `title` configuration once
the configuration has loaded. The static `<title>` in `index.html` becomes a neutral fallback (the
app name from the template symbol `TinyApp`).

**Template.** `starters/sync-to-template.sh`. Also check that the template WebApp builds:
- the copy has no lockfile (open item from Step 26);
- the template test should run `npm install`/`npm run build` for the Angular variant against
  locally packed npm tarballs, the same way it packs NuGet packages, and assert that the dist
  output exists.

**Infra:**
- `infra/app.bicep`: set `health__checkDatabase` only when serverless (S1.1), and add the optional
  free-offer alert (S1.4).
- `infra/main.bicepparam` documents `sqlFreeOffer` and `sqlSkuName`.
- `docs/provisioning.md` gets a section "Free serverless database": what it costs, when it pauses,
  that it can only be chosen at creation, what the user sees (the startup gate), and the S1 risk.
- Template `docs/deployment.md` and `README.md`: the same, briefly, plus the `/api/health` contract.

**React.** Step 27 (the React starter) has not started. Update
`.plans/tiny-app-platform-v1/step-27-react-starter.md` so it consumes P1, P3, P4-equivalent and P9
from the start. Building it stays a v1 task, not part of this plan.

**Verification:**
- `templates/test-template.sh` passes for all three tenancy variants, Angular frontend included;
- run the starter against SampleApp with `health:checkDatabase=true` and LocalDB stopped, then
  started: the spinner, then the message after 2 s, then the app;
- with the database still down after 180 s: the failed state, and "Try again" works.

### P11. FINAL platform security review (S6)

Run `/code-review high` on the platform areas that `multi-tenancy-v1` deferred, plus everything this
plan touched:

- `ManagementApiTenantDirectory` (token acquisition, audience, caching key `(oid, tid)`);
- `CachingTenantDirectory` (negative caching, scope disposal; the Gate E fix);
- `RegisterCommand`;
- `TenantResolver` (header handling, role replacement);
- `FunctionAuthorizationMiddleware` (`AllowAnonymous` and `TenantOptional` lookup, CORS ordering);
- `TenantSaveChangesInterceptor` (cross-tenant modify and delete);
- `HealthEndpoints` (S1);
- `MigrateCommand` (S5);
- `platformAuthInterceptor` (token never sent cross-origin or to `/configuration.json`).

Every confirmed finding is fixed in this step, each with a regression test, or recorded with a
reason in the progress file. The managed-identity issuer check against the registry is still
untested (Gate E observation). It is listed as an open item for the first real app deploy that uses
`--register`; it cannot be closed without one.

### P12. Plan documents and release

- `.plans/tiny-app-platform-v1.md`:
  - add a §10 "Post-validation changes" that lists what Management introduced and where it now lives
    (command line, tenancy, database wait, free offer, design system, error contract, options
    validation);
  - replace `@PS/` with `@patrickschop/` throughout the plan text and step docs;
  - update §4.1a for S1 (the health probe);
  - update §9: multi-tenancy is done, not deferred.
- `tiny-app-platform-v1-progress.md`: the state of Step 27 and Gate C stated explicitly.
- `docs/security.md`: S1, S4 and the anonymous endpoint list.
- `docs/versioning.md`: note the S4 break.
- **Release 0.3.0.**
  - Set `VersionPrefix` in `Directory.Build.props` and the npm package versions to 0.3.0, with peer
    ranges `^0.3.0`.
  - Set the template `PlatformVersion` default to 0.3.0.
  - Run `publish.yaml` (workflow_dispatch). Create a git tag and a GitHub release `v0.3.0`; 0.2.x
    had none.

**Done when:**
- `dotnet test` and all client tests pass;
- the template test passes in CI;
- 0.3.0 is visible in GitHub Packages for all three NuGet and all three npm packages;
- the progress file is up to date.

---

## Out of scope

- Moving Management onto all of this. That is [management-update-v1.md](management-update-v1.md).
- The React starter (v1 Step 27): only its step document is updated (P10).
- SQL row-level security, per-IP rate limiting at the edge (Front Door or APIM). The S1 residual risk
  is documented instead, since an edge component costs money on a zero-idle-cost platform.

## Verification summary

| Check | Where |
|---|---|
| Unit and integration tests | `dotnet test`; `npm test` in `clients/*` and `starters/angular` |
| Startup and health behaviour through a running host | P6 host-start tests; P10 manual run against SampleApp with LocalDB stopped and started |
| Shims unchanged after the targets import | P8 `functions.metadata` diff |
| No casts left | P9 CI lint |
| Template end to end | `templates/test-template.sh` (all variants, Angular build included) |
| Security | P11 review report in `.plans/platform-update-v1/` |
