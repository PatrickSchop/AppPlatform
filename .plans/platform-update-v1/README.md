# platform-update-v1: execution steps

Container plan: [../platform-update-v1.md](../platform-update-v1.md). Progress:
[../platform-update-v1-progress.md](../platform-update-v1-progress.md).

Each step is self-contained and written so that a small model can execute it. Every step has:

- the files it touches;
- the exact code or text to write, where the shape matters;
- commands to verify the result, and what each command must print;
- the commit message.

## Rules for every step

1. **Strictly in order.** Each step depends on the steps before it.
2. **Read before you edit.** Open every file a task names before changing it. If the code does not
   match what the step describes (a method was renamed, a file moved), stop and report the
   difference instead of guessing.
3. **Do not edit `apps/Management/**`** unless a step says so. That app is moved onto the platform
   later, by [../management-update-v1.md](../management-update-v1.md). It must still build and its
   tests must still pass after every step.
4. **Green before commit.** Run the step's "Verify" commands. All of them must pass.
5. **One commit per step**, with the message given at the end of the step. End the commit message
   with the attribution line the session gives you. Then `git push`.
6. **Update the progress file** (`.plans/platform-update-v1-progress.md`). Record:
   - the step status;
   - the commit hash;
   - test counts (`dotnet test` summary line, and the number of passing client tests);
   - anything that deviated from the step.

   Commit and push that file too.
7. **Never weaken a check to make it pass.** Do not delete a failing test, add `@ts-ignore` or
   `as any`, or lower a warning level. If you cannot make a check pass, stop and report.

## Standard commands

Run from the repo root `C:\Dev\AppPlatform` in Git Bash unless a step says otherwise.

```bash
# .NET
dotnet build AppPlatform.slnx -c Release
dotnet test AppPlatform.slnx -c Release --no-build

# Client libraries (core must be built before the adapters can use it)
npm ci --prefix clients
npm run build --prefix clients --workspace @patrickschop/app-client
(cd clients/app-client && npx vitest run)
npm run build --prefix clients --workspace @patrickschop/app-client-angular
(cd clients/app-client-angular && npm test)
(cd clients/app-client-react && npm test && npm run build)

# Apps that consume the clients through file: links
(cd starters/angular && npm ci && npm test && npm run build)
(cd apps/Management/WebApp && npm ci && npm test && npm run build)
```

`apps/Management/WebApp` must still build and pass its tests after every step that changes a client
library. Run the last line whenever you touched `clients/`.

## Steps

| Step | Document | Outcome |
|---|---|---|
| P1 | [step-P01-database-wait-clients.md](step-P01-database-wait-clients.md) | `waitForDatabase` + `DatabaseStatusStore` (core), `DatabaseStatusService` + `<ps-startup>` (Angular), `useDatabaseStatus` + `<StartupGate>` (React) |
| P2 | [step-P02-connection-probe.md](step-P02-connection-probe.md) | `ProbeConnectionAsync`, exit code 3 only for transient errors, cached single-flight health probe |
| P3 | [step-P03-shared-stylesheet.md](step-P03-shared-stylesheet.md) | `@patrickschop/app-client/styles/platform.css`; the starter uses it |
| P4 | [step-P04-shared-ui-pieces.md](step-P04-shared-ui-pieces.md) | `ToastService` + `<ps-toast>` (Angular), `describeApiError` + `ApiError.code` (core) |
| P5 | [step-P05-error-contract.md](step-P05-error-contract.md) | `{ error: code, message? }` everywhere, `PlatformErrors`, no exception text in responses |
| P6 | [step-P06-options-validation.md](step-P06-options-validation.md) | `AddValidatedOptions<T>`, tenancy options validated on start, placeholder client id rejected outside Development |
| P7 | [step-P07-tenant-directory-helper.md](step-P07-tenant-directory-helper.md) | `AddTenantDirectory<T>()`, startup check for `directory=local` |
| P8 | [step-P08-in-repo-shim-import.md](step-P08-in-repo-shim-import.md) | Samples include shims through the targets file; targets file name fixed |
| P9 | [step-P09-typed-injection-tokens.md](step-P09-typed-injection-tokens.md) | `PlatformApi`/`PlatformAuth` interfaces, typed tokens, no casts, CI lint |
| P10 | [step-P10-starter-template-infra.md](step-P10-starter-template-infra.md) | Starter + template adopt P1–P9; document title; bicep health setting + alert; docs |
| P11 | [step-P11-security-review.md](step-P11-security-review.md) | FINAL platform security review, findings fixed |
| P12 | [step-P12-docs-and-release.md](step-P12-docs-and-release.md) | Plan docs updated, release 0.3.0 |

## Deviations from the container plan

These step documents refine the container plan in four places, after reading the code:

1. **`<ps-startup>`, not `<ps-startup-gate>`.** Angular creates content projected into a component
   even when the component does not display it. A gate that wraps the shell would therefore start
   the tenant switcher and other shell components before the database answers. So the library ships
   a status component, `<ps-startup>`, and the app keeps the
   `@if (db.status() === 'ready') { shell } @else { <ps-startup /> }` it already uses in Management.
   React has no such problem, so `<StartupGate>` there does wrap its children.
2. **The cached health probe (S1.2) is part of P2**, together with the other connection-probe work.
3. **`AddTenantDirectory<T>(lifetime)` takes a lifetime.** `ManagementApiTenantDirectory` caches its
   access token in a field, so it must stay a singleton.
4. **`ApiError.code` is added in P4**, where `describeApiError` first needs it, not in P5.
