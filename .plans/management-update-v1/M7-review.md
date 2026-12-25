# M7: FINAL management security review

Record of step M7 (see [step-M7-security-review.md](step-M7-security-review.md)).
Raw reports are in `runs/M7/` (git-ignored).

## Method

- One read-only reviewer (`01-review`) covered the scope rows: `apps/Management/Api`,
  `apps/Management/Registry`, `Program.cs`, `ManagementServiceBuilder.cs`,
  `ManagementCommands.cs`, and in the WebApp `guards`, `pages/accept-invite`,
  `pages/no-access`, `app.config.ts`. The 8 questions and the C/R/N findings are answered
  with file:line evidence.
- The planner (`02-plan`, then `06-replan` after the first executor pass) verified every
  finding against the code and split the work into M7a, M7b1, M7b2, M7c1, M7c2.
- Fixes:
  - `03-exec-M7a-a1` (attempt 1, partial — see `06-replan`).
  - `07-exec-M7a-a2`: concurrency tokens on `Invitation.AcceptedUtc` and `Invitation.RevokedUtc`
    and on `User.BoundUtc`; `DbUpdateConcurrencyException` catches in `Accept`,
    `Revoke`, `Create`; early save in `AssertNotLastAdminAsync`; 409 catches in
    `AdminEndpoints.PatchUserAsync` and `InvitationEndpoints.RevokeInvitationAsync`.
  - `08-exec-M7b1`: C2 (forbid `key == "management"` on register), C4 (caller check before
    404 on lookup), C5 (`tenancy_downgrade` and `invalid_body`), `TenancyDowngrade` constant.
  - `09-exec-M7b2`: C3 (`CannotDisableManagement`, `CannotRenameManagement`), R2
    (bootstrap normalises GUIDs to `D`), R5 (`tenancy.cacheDuration = "00:01:00"`).
  - `10-exec-M7c1`: R3 (token regex `^[A-Za-z0-9_-]{43}$`), `FunctionPolicyTests` (3 tests).
- Each fix has a regression test that fails before the fix (see the M7a/M7b1/M7b2/M7c1
  reports for the exact failure output).

## Findings and verdicts

| ID | Source | File:line | Verdict | Severity | Reason and fix |
|---|---|---|---|---|---|
| C1 | review | `RegistryService.cs:909-938` (`AcceptInvitationAsync`) | CONFIRMED | high | Two identities that accept the same open link at the same time both pass the checks; the last save owns the account. `User.BoundUtc` and `Invitation.AcceptedUtc` had no concurrency token. Fix: `IsConcurrencyToken()` on both (`RegistryDbContext.cs`) and a `catch (DbUpdateConcurrencyException)` that re-reads the row and throws `invitation_used` when the link was accepted or revoked in the meantime. Tests: `Accept_TwoIdentitiesAtTheSameTime_OnlyTheFirstGetsTheAccount`, `Accept_RevokedAtTheSameTime_IsRefused`, `Revoke_AcceptedAtTheSameTime_Returns409_InvitationUsed`, `Create_AcceptedAtTheSameTime_IsRefused_AlreadyBound`, `Create_RevokedAtTheSameTime_StillGivesANewInvitation`. |
| C2 | review | `RegistryEndpoints.cs:51-74` (`RegisterAsync`) | CONFIRMED | medium | A trusted deployer can send `PUT .../applications/management` with `roles: []` and deprecate the `admin` role; from then on every admin function answers 403. The management app registers itself in `SelfRegistrationStep`. Fix: after the deployer check, refuse `key == "management"` with 403 `caller_not_allowed`. Test: `RegisterAsync_ManagementKey_Returns403_AdminRoleStays`. |
| C3 | review | `RegistryService.cs:420-438` (`UpdateTenantAsync`) | CONFIRMED | high | Disabling the management tenant makes `MembershipQuery` skip every administrator; renaming it makes `EnsureAdminAsync` and `AssertNotLastAdminAsync` look the tenant up by name and return 404. Fix: before the name and disabled branches, look up the tenant's application; if `Key == "management"` refuse `isDisabled: true` with `cannot_disable_management` and refuse a non-`Default` name with `cannot_rename_management`. Renaming back to `Default` is allowed. Tests: `ManagementTenant_CannotBeDisabled`, `ManagementTenant_CannotBeRenamed`, `TenantOfAnotherApplication_CanBeRenamedAndDisabled`. |
| C4 | review | `RegistryEndpoints.cs:85-95` (`GetMembershipsAsync`) | CONFIRMED | low | An unknown key answers 404 before the caller check, so any signed-in account can enumerate application keys. Fix: call `GetApplicationByKeyAsync` first and pass the result's `ServicePrincipalId` to `RegistryCallers.CheckMembershipLookup`; a null id is refused, so unknown keys answer 403. Test: `GetMembershipsAsync_UnknownKey_Returns403_LikeAnotherAppsKey`. Side effect (open item): an app that was never registered used to read 404 as "no memberships" and will now read 403, which `ManagementApiTenantDirectory` reports as `directory unavailable`; failures are not cached, so it works once the app is registered. |
| C5 | review | `RegistryService.cs:102` (`UpsertApplicationAsync`) and `:120` (`Roles.Any(r => r.Name...)`) | CONFIRMED | low | A Multi-to-Single change with several enabled tenants throws `InvalidOperationException`, and a body without `roles` reaches `RegistryEndpoints.RegisterAsync` and is turned into 500. Fix: throw `RegistryConflictException(ManagementErrors.TenancyDowngrade)` instead of `InvalidOperationException`, and validate `body.DisplayName`, `body.Roles` and each role's `Name`/`DisplayName` up front to return 400 `invalid_body`. The endpoint catches `RegistryConflictException` and answers 409. Test changes: `RegistryServiceTests.cs:115` now expects `RegistryConflictException`; new endpoint tests `RegisterAsync_WithoutRoles_Returns400_InvalidBody`, `RegisterAsync_MultiToSingleWithTwoTenants_Returns409_TenancyDowngrade`. The `tenancy_downgrade` code is added to `REGISTRY_API_CODES` in `error-messages.spec.ts`. |
| C6 | review | `AdminEndpoints.cs:92-551` | REJECTED | none | `appId` and `tenantId` in the URL are used only for logging or ignored on changes (e.g. `AdminEndpoints.cs:175, 200, 272, 509`). Only global administrators reach these functions (container plan D7), so no permission boundary is crossed. Recorded reason: every caller is a global admin; per-application ownership is not in the model. |
| R1 | review | `RegistryService.cs:605-627, 718-738, 755-777, 963-998` (`UpdateUserAsync`, `SetMemberRolesAsync`, `RemoveMemberAsync`, `AssertNotLastAdminAsync`) | CONFIRMED | medium | Two parallel changes (admin A disables admin B while admin B disables A) count each other as still enabled and both commit, leaving no enabled administrator. The default isolation level does not prevent it. Fix: write `managementApp.UpdatedUtc` at the start of `AssertNotLastAdminAsync` so two checks cannot run at the same time on SQL Server (the row lock blocks the second transaction until the first commits). All three callers run the check before they change anything, so this early save writes nothing else. Why not `IsolationLevel.Serializable`: two such transactions would deadlock and exhaust the 3 retries of the execution strategy. Test: `LastAdminGuard_WritesTheManagementRow_SoTwoChecksCannotRunTogether` (pins the write; the lock itself needs SQL Server — open item). |
| R2 | review | `BootstrapAdminCommand.cs:28-52` | CONFIRMED | medium | `--oid` in braces (`B`) or without hyphens (`N`) passes `Guid.TryParse` and is stored verbatim; it never matches the hyphenated (`D`) claim in the ID token, so the bootstrap user cannot sign in but still counts for `last_admin`. Fix: parse into `Guid` values with `out var oid` / `out var tid`, then pass `oid.ToString("D")` and `tid.ToString("D")` to `IdentityKey`. Test: `RunAsync_OtherGuidNotation_StoresTheFormOfTheToken`. |
| R3 | review | `apps/Management/WebApp/src/app/pages/accept-invite/accept-invite.component.ts:91-99`, `services/admin.service.ts:114-120` | CONFIRMED | low | A crafted invite link (`/invite/..%2Fadmin%2Fusers%2F<userId>%2Finvitations%23`) is decoded by the router and passed to the admin invitations API path. The Accept card still appears; clicking Accept revokes the user's open invitation and creates a new one (the attacker does not see the new link). Fix: in `ngOnInit`, reject tokens that do not match `^[A-Za-z0-9_-]{43}$` (32 random bytes as base64url). Test: `refuses a token that would change the path of the API call`. The visual screenshot uses `'A'.repeat(43)` so the page renders (`shoot.mjs:36`). |
| R4 | review | `RegistryService.cs:909-938, 946-953` (accept, revoke) | CONFIRMED | low | A revoke that wins the race after accept passes `AcceptedUtc` reads and answers success, but the account is bound. Fix: `IsConcurrencyToken()` on `Invitation.RevokedUtc` as well, and the same `catch (DbUpdateConcurrencyException)` in accept; `RevokeInvitationAsync` repeats once on conflict, and `InvitationEndpoints.RevokeInvitationAsync` now catches `RegistryConflictException` and answers 409 `invitation_used`. Test: `Revoke_AcceptedAtTheSameTime_Returns409_InvitationUsed`. |
| R5 | review | `AdminEndpoints.cs:426, 509, 539`; cache is in `appsettings.json` and the platform's `CachingTenantDirectory` | CONFIRMED | low | A disabled or demoted administrator keeps admin rights until the cached membership expires (5 minutes by default). Only `InvitationEndpoints.Accept` evicts the cache (`InvitationEndpoints.cs:126-128`). Fix: set `tenancy.cacheDuration = "00:01:00"` so the window is at most one minute. Eviction after admin changes would only cover one instance, so this partial fix is accepted (open item). Test: `AppSettings_CacheMembershipsForAtMostOneMinute`. |
| R6 | review | `apps/Management/WebApp/src/app/pages/error/error.component.ts:11` | CONFIRMED | low | `/error?message=<any text>` puts the URL parameter inside the portal's error card. The interpolation is escaped (`error.component.html:7-9`), so this is content spoofing, not script injection. Fix: pass the message through router navigation state instead of a query parameter (planned for a later step). Recorded reason: accepted — Angular escapes the text, the text can carry no link, and the only button on the page goes to `/`. Open item: ship the state-based message in a later step. |
| N1 | planner | `apps/Management/Api/AdminEndpoints.cs:424-433` (`PatchUserAsync`) | CONFIRMED | low | `PatchUserAsync` does not catch `RegistryConflictException`, so disabling the last administrator answers 500 instead of 409 `last_admin`. Fix: add a `catch (RegistryConflictException)` that returns 409 with `PlatformErrors.Body(ex.Code)`. Test: `PatchUser_DisableLastAdmin_Returns409_LastAdmin`. |
| Logging | review | `apps/Management/Api/InvitationFunctions.cs:41, 49`; `/invite/{token}` route | not confirmed | low | The invitation token is part of the URL path. Request logging or Application Insights may therefore record it. The repo has no Application Insights package and only sampling settings in `host.json`. Accepted: links are single use and expire (24 hours); Azure-side telemetry configuration is an M8 concern (open item). |

## The 8 questions

**1. Can a foreign or untrusted principal register an app or look up memberships? No.**
`CheckRegister` requires the trusted `tid` and an `oid` in `TrustedDeployers`
(`RegistryCallers.cs:13-29`). `CheckMembershipLookup` requires the trusted `tid` and an `oid`
equal to the app's `ServicePrincipalId`; a null id is refused (`RegistryCallers.cs:42-53`).
All comparisons fail closed. With authentication off there is no identity, so the answer is 403.

**2. What does an unauthorised caller learn, and what can a trusted deployer break?**
Register answers 403 before the body is read (`RegistryEndpoints.cs:29-33`), so nothing is
learned. Lookup: an unknown key now answers 403 like another app's key (C4). A trusted
deployer has no per-app ownership; for any application they can change the display name,
tenancy, `ServicePrincipalId` and roles (`RegistryService.cs:108-155`). They cannot delete or
disable an application, or assign users to it. The `management` case is C2.

**3. Invitations: token strength, hashing, single use, expiry, revocation, binding.**
Strength: 32 random bytes as base64url (43 chars). Hashing: only the SHA-256 hash is stored,
under a unique index (`RegistryService.cs:806-821`, `RegistryDbContext.cs:92-93`). Single use:
holds for sequential requests; holds for simultaneous ones too, because `AcceptedUtc` and
`RevokedUtc` are concurrency tokens (C1, R4). Expiry and revocation: checked in preview and
accept (`RegistryService.cs:852-860, 899-907`); creating a new invitation revokes open ones
(`RegistryService.cs:796-803`). Binding: `oid` and `tid` come from the validated token
(`InvitationEndpoints.cs:117`); an identity already registered elsewhere is refused
(`RegistryService.cs:923-943`).

**4. Is every `api/admin/*` function admin-only? Yes.**
There are 23: 20 in `AdminFunctions.cs:9-107` and 3 in `InvitationFunctions.cs:14-33`.
None has `[Authorize]`, `[AllowAnonymous]` or `[TenantOptional]` on the method or class.
The default policy requires `admin` (`appsettings.json:14`,
`PlatformAuthExtensions.cs:94-104`). Token roles are replaced by registry roles
(`TenantResolver.cs:40-41, 103-104`). `AnonymousFunctions` is not set in the management
settings files. `FunctionPolicyTests.AnyAuthenticatedUser_MayCallOnlyThese`,
`AnonymousCallers_MayCallOnlyThese` and `EveryAdminFunction_KeepsTheAdminRequirement`
pin these opt-outs; the third test counts 23 and forbids both opt-outs on every
`api/admin/*` route.

**5. Can the app end up without an admin who can sign in? Now: no.**
The sequential paths are guarded: disable (`RegistryService.cs:613-616`), role change
(`:718-721`) and member removal (`:770-773`). The concurrent path (R1) takes a row lock on
the management application before it counts administrators. Deleting the Default team is
refused (`:520-521`); deleting the only tenant is refused (`:454-455`); disabling the
management application is refused (`:335-338`). Disabling or renaming the management
tenant is refused (C3). A deployer cannot deprecate the `admin` role (C2). Bootstrap
normalises the GUID notation (R2).

**6. Bootstrap and self-registration: safe to repeat, no secrets in the output?**
Both are safe to repeat: every row is looked up before it is added
(`RegistryService.cs:178-251`), and self-registration is an upsert. Output contains user and
application ids, role names and error messages, with no secrets
(`BootstrapAdminCommand.cs:59-68`, `SelfRegistrationStep.cs:26-39`). Bootstrap now stores
GUIDs in `D` notation so the bootstrap user can actually sign in (R2). Bootstrap does not
repair a disabled tenant or a deprecated `admin` role (C2, C3) — those are refused by the
registry rather than left for bootstrap to fix.

**7. Do disabled or deprecated items give no access? Yes for fresh lookups.**
Disabled application: `MembershipQuery.cs:18-20`. Unbound or disabled user: `:23-28`.
Disabled tenant: `:31-35`. Deprecated role: `:56-61`. A membership whose roles are all
deprecated still counts as a membership, with no roles. Cached results delay revocation
(R5 — one minute window).

**8. WebApp: no token content used, no HTML injection, no open redirect?**
Token content: no token is decoded. `no-access` reads the ID token claims through the
client (`no-access.component.ts:15-20`). HTML injection: none found. The reviewed pages
use interpolation only, and a search found no `innerHTML` or `bypassSecurityTrust`. Open
redirect: none found; navigation targets are fixed. `/invite/:token` validates the token
shape against `^[A-Za-z0-9_-]{43}$` before the API call (R3). `/error?message=` is content
spoofing only and is accepted (R6).

## Open items

- **R1 — row lock untested on SQL Server.** The in-memory database cannot show the lock.
  A two-connection test on SQL Server would settle it. Plan: add it in M8 (deployed
  verification) or in a follow-up step that runs against the production database.
- **R5 — up to one minute of remaining access.** A disabled or demoted administrator keeps
  cached rights for at most one minute (`tenancy.cacheDuration = "00:01:00"`). Eviction
  after admin changes would only cover one instance, so this is the accepted residual.
- **R6 — error-page text accepted.** `/error?message=<text>` is content spoofing, not
  injection. The text is escaped, can carry no link, and the only button goes to `/`. Ship
  a state-based message in a later step.
- **Logging — check telemetry settings in Azure (M8).** No Application Insights package
  is referenced in the repo. Verify that telemetry does not record invitation tokens once
  the app is deployed.
- **C4 — effect on an unregistered app.** An app that has never been registered used to
  read 404 as "no memberships" from `ManagementApiTenantDirectory.cs:60-63`; it now reads
  403, which the directory reports as `directory unavailable`. Failures are not cached, so
  it works as soon as the app is registered. Documented for operators.
- **M7c2 (from `06-replan.report.md`) — remaining race, accepted.** An accept that lands
  between `CreateInvitationAsync`'s user read and its open-invitation query can leave an
  open invitation for a user that is now bound. Accepting it is refused with
  `already_bound`. The current user is correct, so nothing is broken; the stale
  invitation expires. Not worth a retry for one row.
- **Concurrent edit and accept.** If a user accepts an invitation while an administrator
  edits that user, the edit can answer 500 because the change tracker sees the new bound
  state. Nothing is saved; trying again works. Accepted as a transient.

## Test counts after the step

Management 97, platform 250, WebApp 63, 0 warnings on `dotnet build AppPlatform.slnx -c
Release` and on the WebApp production build.
