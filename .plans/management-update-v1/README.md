# management-update-v1: execution steps

Container plan: [../management-update-v1.md](../management-update-v1.md). Progress:
[../management-update-v1-progress.md](../management-update-v1-progress.md).

Each step is self-contained and written so that a small model can execute it.

## Rules for every step

1. **Strictly in order.** Each step depends on the steps before it.
2. **Read before you edit.** Open every file a task names before changing it. If the code does not
   match what the step describes, stop and report the difference instead of guessing.
3. **Stay in scope.** Do not edit `src/**`, `clients/**`, `starters/**`, `templates/**` or `infra/**`.
   The platform is finished (0.3.0); a problem there is reported, not fixed. Never edit
   `apps/Management/local.settings.json`.
4. **Green before commit.** Run the step's "Verify" commands. All of them must pass.
5. **One commit per step**, with the message given at the end of the step, ending with the attribution
   line the session gives you. Then `git push`.
6. **Every push that touches `apps/Management/**` deploys to production** through
   `management-deploy.yaml`. After a push, wait for **both** workflow runs of the commit: `CI` and
   `Deploy Management` (`gh run list --commit <hash>`). The step is done when both succeed.
   Then `curl -s https://psmanagement-api.azurewebsites.net/api/health` must answer with status 200
   (it may take a minute; retry up to 6 times, 15 seconds apart).
7. **Update the progress file**: step status, commit hash, test counts, and anything that deviated.
8. **Never weaken a check to make it pass.** Do not delete a failing test, add `@ts-ignore` or
   `as any`, suppress an error or lower a warning level. A step says so when a test must change.
9. **No secrets, email addresses, object ids or tenant ids** in any committed file, prompt or report.

## Standard commands

Run from the repository root `C:\Dev\AppPlatform` in Git Bash. The commands inside one block are
independent where they are joined with `&` and `wait`: run them together to save time.

```bash
# .NET: build once, then both test projects at the same time
dotnet build AppPlatform.slnx -c Release
(dotnet test tests/Management.Tests -c Release --no-build > /tmp/mgmt.log 2>&1; echo "mgmt exit=$?" >> /tmp/mgmt.log) &
(dotnet test tests/PS.AppPlatform.Tests -c Release --no-build > /tmp/plat.log 2>&1; echo "plat exit=$?" >> /tmp/plat.log) &
wait; grep -hE "Passed!|Failed|exit=" /tmp/mgmt.log /tmp/plat.log

# WebApp: tests and production build at the same time
(cd apps/Management/WebApp && npm test > /tmp/web-test.log 2>&1; echo "test exit=$?" >> /tmp/web-test.log) &
(cd apps/Management/WebApp && npm run build > /tmp/web-build.log 2>&1; echo "build exit=$?" >> /tmp/web-build.log) &
wait; grep -hE "Tests |Test Files|exit=|ERROR|WARNING" /tmp/web-test.log /tmp/web-build.log

# one .NET test class / one spec
dotnet test tests/Management.Tests -c Release --filter FullyQualifiedName~RegistryOptionsTests
(cd apps/Management/WebApp && npx vitest run src/app/app.spec.ts)
```

If `clients/app-client/dist` or `clients/app-client-angular/dist` is missing, build them first:
`npm ci --prefix clients && npm run build --prefix clients --workspace @patrickschop/app-client --workspace @patrickschop/app-client-angular`.

Baseline on 2026-12-25 (commit b39ee52): build 0 warnings; Management.Tests 49 passed;
PS.AppPlatform.Tests 250 passed; WebApp 47 tests in 9 files passed; WebApp build without warnings.

## Visual check

`node .plans/management-update-v1/visual/shoot.mjs <output folder>` builds the WebApp with a fake API
and a fake signed-in admin, and saves 32 screenshots (16 pages, light and dark) in about 45 seconds.
It needs Google Chrome. It creates `src/main.visual.ts` and removes it again; that file is never
committed. The state before this plan is in `runs/baseline-shots/` (git-ignored).

## Steps

| Step | Document | Outcome |
|---|---|---|
| M1a | [step-M1a-backend-wiring.md](step-M1a-backend-wiring.md) | `ManagementServiceBuilder`, `AddTenantDirectory`, shared shim import, registry settings validated at start |
| M1b | [step-M1b-error-codes.md](step-M1b-error-codes.md) | `ManagementErrors`; every error answer is `{ "error": "<code>" }`; two 500s become 409 and 404 |
| M2 | [step-M2-stylesheet-startup-shell.md](step-M2-stylesheet-startup-shell.md) | Platform stylesheet, startup gate, library toast, typed shell |
| M3a | [step-M3a-restyle-dialogs-and-simple-pages.md](step-M3a-restyle-dialogs-and-simple-pages.md) | Dialogs, breadcrumb, shell, no-access, error and invitation pages on tokens |
| M3b | [step-M3b-restyle-data-pages.md](step-M3b-restyle-data-pages.md) | The six data pages on tokens; colour-literal test; screenshots in both themes |
| M4 | [step-M4-errors-typing-lint.md](step-M4-errors-typing-lint.md) | One error map, no casts, no token decoding, CI lint includes Management |
| M5 | [step-M5-settings-and-plan-docs.md](step-M5-settings-and-plan-docs.md) | Required settings visible and documented; plan documents updated (container M5 and M6) |
| M7 | [step-M7-security-review.md](step-M7-security-review.md) | FINAL management security review, findings fixed, policy test |
| M8 | [step-M8-deployed-verification.md](step-M8-deployed-verification.md) | Checklist passed on the deployed app (needs the operator to sign in) |

## Deviations from the container plan

Found while reading the code; the step documents follow this list.

1. **The registry settings are not validated in the command pipeline** (M-S1 says they are). The
   deploy workflow runs `--migrate` and `--bootstrap-admin` on a GitHub runner that has none of the
   `registry` settings, so validating them there would fail every deploy. The commands do not use them,
   except `InvitationLifetimeMinutes` and `PublicBaseUrl`, which only the HTTP endpoints read.
2. **`ManagementCommands` keeps registering `RegistryService` and `MembershipQuery`.** The command
   pipeline (`PlatformCommandLine.BuildCommandServices`) does not run `ServiceBuilder` discovery, so
   nothing is registered twice.
3. **Management does not return `{ error }` everywhere yet** (M-S3 says it does).
   `InvitationEndpoints` returns `{ code }` and empty bodies. M1b fixes that.
4. **The shared stylesheet, the library toast and the shell typing move to M2.** `<ps-startup>` and
   `<ps-toast>` have no styles without the platform stylesheet, and every push is deployed.
5. **`build/InRepoApp.targets`**, not `InRepoApp.props` (the name platform step P8 chose).
6. **M5 and M6 are one step**, because both only change settings files and documents.
