# Management update v1: move the Management app onto the finished platform

## Context

`apps/Management` was built during `multi-tenancy-v1` **from scratch**, before the platform had a
starter, a design system or the shared UI pieces (plan D7). It works: it is deployed and passed
Gate E. But it bypasses the platform where the platform now has, or will have, a standard. Some of
the most visible problems:

- **Dark mode is broken on every page except the shell.** The brand scheme (commit 00c51e1) added
  light and dark tokens. The pages still hard-code about 130 colour values (`background: white`,
  `#333`, `#f3f4f6`, ...) across 12 of 13 component styles. In dark mode they render light panels
  inside a black shell.
- **Local copies of shared code**: the database wait, the toast, `error-messages.ts` and the table,
  badge and button styles.
- **Type casts against the library**: `// @ts-ignore`, `as unknown as ApiClient`, `as any`.
- **Hand-written wiring**: the tenant directory caching, the shim globs, and config validation that
  does not fail closed.

**Precondition.** [platform-update-v1.md](platform-update-v1.md) is complete, with 0.3.0 released and
all its steps done. This plan builds on its final state and refers to its steps (P1–P12) and security
decisions (S1–S6). Management consumes the platform through `ProjectReference` and `file:` links, so
it picks up the platform from the same commit, not from a published package.

Execution rules as in the platform plan: in order, one commit per step, green builds and tests
(`dotnet test`; `npm test` and `npm run build` in `apps/Management/WebApp`), push, and update
`management-update-v1-progress.md`. Every push to `main` touching `apps/Management/**` deploys through
`management-deploy.yaml`, so each step must leave the deployed app working.

---

## Security decisions for Management

These follow the platform decisions and add what only Management has.

### M-S1. Registry configuration fails closed (applies S3)

`Program.cs:51-56` only throws when `registry:trustedTenantId` is present and empty. When the key is
absent, `?.` yields `null`, the check passes, and the app starts. Authorization still denies (no
`tid` equals `""`), so this is not a hole today, but one refactor away from one. `PublicBaseUrl`,
when empty, produces relative invite links (`/invite/<token>`) that an admin copies into an email
where they do not work.

**Decision.** Register `RegistryOptions` with the P6 helper
`AddValidatedOptions<RegistryOptions>(...)`. Outside `Development`:

- `TrustedTenantId` must be a GUID;
- `TrustedDeployers` must be a non-empty array of GUIDs;
- `PublicBaseUrl` must be an absolute `https` URL;
- `InvitationLifetimeMinutes` must be between 60 and 43,200 (30 days).

Validate the options in the command pipeline too (`ValidateNow`) for `--bootstrap-admin`, which
needs none of them. Delete the inline check in `Program.cs`. The deployed app's settings already
satisfy this (Gate E). Confirm with `az functionapp config appsettings list` before pushing.

### M-S2. Health probe and free offer (applies S1)

Management is the app most worth protecting: if it is down, no app can register, and memberships
lookups fail once the 5-minute cache expires. `docs/multi-tenancy.md` describes that dependency.

**Decision.** Management stays on the **free serverless offer**, which `psmanagement` is on today
(`GP_S_Gen5_1`, free limit on, auto-pause after 60 minutes). The operator moves it to a provisioned
SKU when usage requires it. That move is not part of this plan: no step changes the database, the
infrastructure or the app settings for it, and no operator action is needed.

Accepted consequences while it is on the free offer:

- The database pauses when idle, and the first request after a pause can take up to a minute. The
  startup gate (step M2) covers this in the WebApp.
- If the monthly free allowance runs out, the database stays paused until the next month (the S1
  risk), and with it Management.

`infra/app.bicep` is deployed by hand, not by `management-deploy.yaml`. Whoever redeploys it for
Management passes `sqlFreeOffer=true`, because the default is the `Basic` SKU.

### M-S3. Error bodies follow the contract (applies S4)

Management already returns `{ error: "<code>" }` everywhere. Its codes go into a
`ManagementErrors` constants class next to `PlatformErrors`. Literal strings are scattered through
`AdminEndpoints`, `InvitationEndpoints` and `RegistryEndpoints` today. The WebApp stops probing
`code`, `error.code` and `error.error` (step M4).

### M-S4. No client-side token decoding

`NoAccessComponent` decodes the **access token** with `atob` to show the `oid`/`tid`. It is display
only, but parsing tokens in app code is a pattern that gets copied, and access tokens are meant to be
opaque to the client. **Decision:** use `getAccountClaims()` from `PlatformAuth` (platform P9), which
reads the ID token claims MSAL already validated.

### M-S5. FINAL management security review (applies S6)

This is step M7. It covers:

- `RegistryCallers` (trusted deployer and principal matching);
- `RegistryFunctions`, `RegistryEndpoints`, `InvitationEndpoints` (token hashing, single use, expiry,
  binding of `oid`/`tid`);
- `AdminEndpoints`: the global `requiredRole: admin` plus `AuthenticatedOnly` exceptions. Check that
  every function under `api/admin/*` really is admin-only, with a test that enumerates the
  `[Function]` methods by reflection and asserts which carry `AuthenticatedOnly`;
- `last_admin` protection;
- `BootstrapAdminCommand`;
- `LocalRegistryTenantDirectory`.

---

## Steps

The steps are executed from the step documents in
[management-update-v1/](management-update-v1/README.md), which also list where they deviate from the
text below. Progress: [management-update-v1-progress.md](management-update-v1-progress.md).

| Step | Document | Approval |
|---|---|---|
| M1 | [M1a](management-update-v1/step-M1a-backend-wiring.md), [M1b](management-update-v1/step-M1b-error-codes.md) | no |
| M2 | [M2](management-update-v1/step-M2-stylesheet-startup-shell.md) | no |
| M3 | [M3a](management-update-v1/step-M3a-restyle-dialogs-and-simple-pages.md), [M3b](management-update-v1/step-M3b-restyle-data-pages.md) | no |
| M4 | [M4](management-update-v1/step-M4-errors-typing-lint.md) | no |
| M5, M6 | [M5](management-update-v1/step-M5-settings-and-plan-docs.md) | no |
| M7 | [M7](management-update-v1/step-M7-security-review.md) | no |
| M8 | [M8](management-update-v1/step-M8-deployed-verification.md) | yes: the operator signs in |

### M1. Backend wiring on platform helpers (B5, B6, M-S1, M-S3)

- `apps/Management/Program.cs`:
  - Replace the hand-built `CachingTenantDirectory` registration with
    `builder.Services.AddTenantDirectory<LocalRegistryTenantDirectory>()` (platform P7).
  - Move the `AddScoped<...>` registrations (`MembershipQuery`, `RegistryService`,
    `RegistryEndpoints`, `AdminEndpoints`, `InvitationEndpoints`) and the `RegistryOptions` binding
    into a new `ManagementServiceBuilder : ServiceBuilder`, which the platform discovers the way the
    template's `AppServiceBuilder` is discovered.
  - Keep `ManagementCommands.Register` for the command pipeline. The command pipeline does not run
    `ServiceBuilder` discovery today, so check that first. If it does, deduplicate the services
    `ManagementCommands` registers a second time (`RegistryService`, `MembershipQuery`).
  - Register `RegistryOptions` through `AddValidatedOptions` (M-S1) and delete the inline check.
- `apps/Management/Management.csproj`: replace the two `<Compile Include>` shim globs with the shared
  `build/InRepoApp.props` import (platform P8). `<PlatformTenancy>true</PlatformTenancy>` now actually
  drives the tenancy shims.
- Add `apps/Management/Api/ManagementErrors.cs` with code constants (`last_admin`,
  `cannot_disable_management`, `role_not_deprecated`, `role_in_use`, `single_tenant_app`,
  `last_tenant`, `default_team`, `invalid_app_id`, `invalid_ids`, `invalid_body`, `not_found`,
  `caller_not_allowed`, the invitation codes). Replace the literals in the endpoints and in
  `RegistryConflictException` throws.

**Tests** (`tests/Management.Tests`):
- a host-start test: missing `trustedTenantId`, `trustedDeployers` or `publicBaseUrl` outside
  Development fails `StartAsync`; a valid configuration starts;
- `ITenantDirectory` resolves to the caching wrapper (a variant of
  `TenancyModeRegistrationTests`);
- the `functions.metadata` of Management lists the same functions as before. Diff it in the step
  report.

Existing `AdminEndpointTests`, `RegistryEndpointTests` and `TenancyFunctionsPolicyTests` stay green.

### M2. Database wait from the platform (A1)

In the WebApp:
- delete `src/app/shared/database-availability.service.ts`;
- in `app.ts`, replace the `databaseAvailable` signal and the `ngOnInit` wait with
  `protected readonly db = inject(DatabaseStatusService);` and `void this.db.start();` in the
  constructor (platform P1);
- in `app.component.html`, change `@if (!databaseAvailable()) { ...spinner... } @else { shell }` to
  `@if (db.status() === 'ready') { shell } @else { <ps-startup message="The Management service is starting up." /> }`,
  and keep `<ps-toast />` outside the `@if`. Do not use a wrapping component: Angular creates
  projected content even while it is hidden, so the shell would start before the database answers
  (see `.plans/platform-update-v1/README.md`, "Deviations");
- in `app.component.scss`, delete `.startup*` and the keyframes, since the P3 stylesheet styles
  them;
- keep `withDisabledInitialNavigation()` in `app.config.ts`. `DatabaseStatusService` calls
  `router.initialNavigation()` once the database answers. `adminGuard` queries the database through
  `TenantService`, which is why the first navigation must wait.

The gate's failed state with "Try again" replaces today's endless spinner (S2).

**Tests:** rewrite the database-wait cases in `app.spec.ts` against a stubbed `/api/health`
(`unavailable`, then `ok`). Assert that the shell renders and `initialNavigation` runs once. The gate
internals are already tested in the library.

### M3. Design system and dark mode (B1, A5)

- `src/styles.scss`: replace the token block with `@import '@patrickschop/app-client/styles/platform.css';`
  plus the brand override (`--color-primary: #ec9d1e`, `--color-on-primary: #000`, hover and text
  variants), unless P3 made these the defaults, in which case there is no override at all.
  Management's light and dark values were the source for P3, so the look must not change.
- For every component under `src/app/**` (the 12 files listed in the review: the heaviest are
  `user-list`, `no-access` and `application-detail`), do the following:
  - delete local copies of `table`, `th, td`, `thead`, `.badge*`, button styles and `.modal-*`, and
    use the shared classes `.btn-primary`, `.btn-secondary`, `.btn-danger`, `.badge`,
    `.badge-success`, `.badge-muted`, `.card`, `.form-field`, `.dialog-backdrop` and `.dialog`;
  - replace every remaining hex, `white` or `black` value and every pixel spacing with tokens
    (`var(--color-*)`, `var(--space-*)`, `var(--radius)`);
  - keep only page-layout rules (grids, widths) in component styles.
- Rename classes where the markup used one-off names for a shared concept: `btn-cancel` becomes
  `btn-secondary` and `btn-confirm` becomes `btn-danger` for destructive confirms, `badge-enabled`
  becomes `badge-success`, and `modal-overlay`/`modal-content` become `dialog-backdrop`/`dialog`.
- Check `confirm-dialog.component.ts` and `invite-dialog.component.ts` for focus and keyboard
  behaviour while restyling: Escape closes the dialog, and focus moves into it.

**Guard against regressions.** Add a Vitest test (`src/styles.spec.ts`) that reads every
`*.component.ts`/`*.scss` under `src/app` and fails on a colour literal
(`/#[0-9a-f]{3,8}\b|\b(white|black)\b|rgba?\(/i`, with an allow-list for `rgba(0,0,0,x)` shadows if
P3 has no shadow token). This is the same check the review used, made permanent.

**Verification (manual, both themes):** with `data-theme="light"`, `data-theme="dark"` and the OS
setting, visit every route: applications, application detail, tenant, team, users, user detail,
invite dialog, confirm dialog, accept-invite, no-access, error, and a toast. There must be no light
panels in dark mode and no text below 4.5:1 contrast. Take screenshots for the progress file.

### M4. Shared UI and typing (B2, B3, B4, B7, M-S4)

- **Toast:** delete `src/app/shared/toast.component.ts` and `toast.service.ts`, use `ToastService`
  and `<ps-toast>` from `@patrickschop/app-client-angular` (P4), and update the imports in every
  page.
- **Errors:** reduce `src/app/shared/error-messages.ts` to the Management code map (keys from
  `ManagementErrors`, M1). `getErrorMessage(e)` becomes `describeApiError(e, managementMessages)`
  (P4), and `describeFailure` becomes the same call with the "management API" wording passed as an
  option, if P4 supports one, or kept as a two-line wrapper. Remove the `ApiError` interface and the
  `code`/`error.code`/`error.error` probing.
- **Casts:** remove `// @ts-ignore` (`app.ts`, `no-access.component.ts`),
  `as unknown as ApiClient` (`admin.service.ts`) and `platformAuthInterceptor as any`
  (`app.config.ts`). With P9 in place `inject(API_CLIENT)` is `PlatformApi`. Type `AdminService.api`
  as `PlatformApi`.
- **Shell:**
  - The header title comes from `inject(ConfigService).get('title', 'Management')`. The config
    already has `webApp.title = "Application Management"`. The document title follows from P10.
  - `accountName` becomes a signal, as in the starter.
  - Keep sign-out. No sign-in button is needed: `adminGuard` triggers sign-in.
- **No-access page:** take `oid` and `tid` from `auth.getAccountClaims()` instead of decoding the
  access token (M-S4).
- Bring the WebApp's files in line with the starter where it carries something useful: a
  `.npmrc` if the template's copy needs one for `@patrickschop` packages (not for `file:` links:
  skip it if nothing reads it), and `src/index.html` `<title>` as the neutral fallback.
- Add the CI lint from P9 (no `@ts-ignore` or `as unknown as`) with `apps/Management/WebApp/src`
  included.

**Tests:**
- update the existing specs for the library toast;
- `no-access.component.spec.ts` asserts that `oid`/`tid` come from the claims and that no token is
  decoded (spy: `getAccessToken` not called);
- an `error-messages` spec covers each Management code.

### M5. Infra and deployment (A3, A4, M-S2)

- `management-deploy.yaml` needs no change for the migration retry (it uses `app-deploy.yaml`).
  Check the first deploy after P2: a transient probe failure gives exit 3 and a retry, any other
  failure gives exit 1 at once.
- No database or infrastructure change (M-S2).
- `apps/Management/appsettings.json`: add `"publicBaseUrl": ""` and the other `registry` keys with
  comments in `docs/multi-tenancy.md` (operator runbook), so the required settings are visible.
  Check that the deployed app settings include `registry__publicBaseUrl`.

### M6. Plan documents

- `.plans/multi-tenancy-v1.md` D7: note that the management UI now follows the platform design
  system and shared components (it was "from scratch" by design until the platform had them).
- `multi-tenancy-v1-progress.md`: close the FINAL review entry with a pointer to M7 and P11, and
  record the MT-16/Gate F status as already noted (obsolete).

### M7. FINAL management security review (M-S5)

Run `/code-review high` over `apps/Management/**` with the M-S5 list. Fix each confirmed finding with
a regression test, or record a reason. Add the reflection test that pins which functions are
`AuthenticatedOnly`, so an unintended exception to `requiredRole: admin` fails CI.

### M8. Deployed verification

After M7, push to `main`, let `management-deploy.yaml` run, then check:

| # | Check | Expected |
|---|---|---|
| 1 | Workflow | Migrate: "up to date"; register and bootstrap idempotent; a retry while the database resumes is fine |
| 2 | `/api/health` anonymous | 200, `database` is `ok` or `skipped` (`unavailable` only while the database resumes); a 500 body has no message |
| 3 | Admin API without a token | 401 `{ "error": "unauthorized" }` |
| 4 | Sign in as admin | Startup gate passes (after a pause, within about a minute); applications list; light **and** dark theme correct on every page |
| 5 | Error toast | Trigger `last_admin`: the toast shows the mapped text |
| 6 | Non-admin identity | No-access page shows `oid`/`tid` from claims |
| 7 | Invite link | Absolute `https://psmanagement-api.azurewebsites.net/invite/...` |
| 8 | Easy Auth | Still `enabled: false` |

**Done when:**
- `dotnet test`, the WebApp tests and the build pass;
- CI passes, including the colour-literal and cast lints;
- the M8 checklist passes on the deployed app;
- the progress file is updated.

---

## Out of scope

- New Management features (per-application admins, self-service sign-up, group sync, which stay out
  of scope as in `multi-tenancy-v1`).
- Using the published npm packages instead of `file:` links. In-repo builds stay on the same commit
  as the platform, which is what CI and the deploy workflow expect (`frontend_prebuild_command`).
- Breadcrumb and confirm dialog in the library: they stay Management components, restyled on P3
  classes.
