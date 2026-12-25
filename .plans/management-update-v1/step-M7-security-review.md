# Step M7: FINAL management security review

**Depends on:** M5.
**Container plan:** M7, M-S5.
**Approval needed:** no.

## Goal

Every security-relevant part of `apps/Management` is reviewed once, each confirmed finding is fixed with a
regression test or has a recorded reason, and a test pins which functions are exempt from the admin role.

This step **does** ask for a code review (process.md §5.4, case 2): a read-only reviewer first, then the
planner confirms each finding against the code, then an executor fixes the confirmed ones.

## Files

| File | Change |
|---|---|
| `.plans/management-update-v1/M7-review.md` | new: the record |
| `tests/Management.Tests/FunctionPolicyTests.cs` | new |
| `apps/Management/Registry/*`, `apps/Management/Api/*`, `tests/Management.Tests/*` | fixes with tests |

## Tasks

### 1. Review (read-only)

Scope: `apps/Management/Api`, `apps/Management/Registry`, `Program.cs`, `ManagementServiceBuilder.cs`,
`ManagementCommands.cs`, and in the WebApp `guards`, `pages/accept-invite`, `pages/no-access`, `app.config.ts`.

| # | Question |
|---|---|
| 1 | `RegistryCallers`: can a caller from another tenant, or a principal that is not trusted, register an app or look up memberships? |
| 2 | `RegistryEndpoints`: what does an unauthorised caller learn from the answers? What can a trusted deployer break? |
| 3 | Invitations: token strength, hashing, single use (also with two requests at the same time), expiry, revocation, binding of `oid` and `tid` |
| 4 | `AdminFunctions`, `InvitationFunctions`: is every `api/admin/*` function admin-only? |
| 5 | `last_admin`: is there any way left to end up without an administrator who can sign in? |
| 6 | `BootstrapAdminCommand`, `SelfRegistrationStep`: safe to repeat, no secrets in the output? |
| 7 | `LocalRegistryTenantDirectory`, `MembershipQuery`: disabled users, tenants, applications and deprecated roles give no access |
| 8 | WebApp: no token content used, no HTML injection, no open redirect (`/error?message=`, `/invite/:token`) |

### 2. Candidates found while planning

Check each one against the code. Expected fix when confirmed:

| ID | Where | Suspicion | Expected fix |
|---|---|---|---|
| C1 | `RegistryService.AcceptInvitationAsync` | Two identities that accept the same link at the same time both pass the checks; the last one to save gets the account. The link is then not single use | In `RegistryDbContext`, `e.Property(i => i.AcceptedUtc).IsConcurrencyToken()` on `Invitation` and `e.Property(u => u.BoundUtc).IsConcurrencyToken()` on `User`. No schema change. Catch `DbUpdateConcurrencyException` before `DbUpdateException` and throw `invitation_used`. Test with two contexts on one in-memory database: load the invitation in the second context first, accept in the first, then accept in the second → `invitation_used`, and the user keeps the first identity |
| C2 | `RegistryEndpoints.RegisterAsync` | A trusted deployer can register the key `management`. That can deprecate the `admin` role, and then nobody has access | Refuse the key `management` with 403 `caller_not_allowed` (the app registers itself in `SelfRegistrationStep`). Test: the answer is 403 and the `admin` role is not deprecated |
| C3 | `RegistryService.UpdateTenantAsync` | Disabling or renaming the `Default` tenant of the management application locks every administrator out: `MembershipQuery` skips disabled tenants, and `AssertNotLastAdminAsync` and `EnsureAdminAsync` look the tenant up by name | Throw `RegistryConflictException(ManagementErrors.CannotDisableManagement)` for `isDisabled: true`, and a new code `cannot_rename_management` for a different name, when the tenant belongs to the application with key `management`. Add the text to `error-messages.ts`. Test both, and that another application's tenant can still be changed |
| C4 | `RegistryEndpoints.GetMembershipsAsync` | An unknown key answers 404 before the caller is checked, so any signed-in account can find out which applications exist | Check the caller first with `app?.ServicePrincipalId`; a null id is refused, so an unknown key answers 403. Test. A trusted app always asks for its own key, so running apps see no difference |
| C5 | `RegistryEndpoints.RegisterAsync` | A Multi to Single change with several enabled tenants, and a body without `roles`, end in a 500 | 409 with a new code `tenancy_downgrade` (a `RegistryConflictException` in `UpsertApplicationAsync` instead of `InvalidOperationException`), and 400 `invalid_body`. `error-messages.spec.ts` lists registry API codes: add `tenancy_downgrade` there. Update an existing test that expects `InvalidOperationException` |
| C6 | `AdminEndpoints` | `appId` and `tenantId` in the URL are not compared with the item that is changed | Probably no finding: an administrator manages every application (container plan D7), so no boundary is crossed. Record the reason |

### 3. Record

`.plans/management-update-v1/M7-review.md`, in the form of `.plans/platform-update-v1/P11-review.md`:
method, a table with ID, file and line, verdict (`CONFIRMED` or `REJECTED`), severity, reason and fix; the
rows without findings; open items. No ids, names or email addresses of real people.

### 4. `tests/Management.Tests/FunctionPolicyTests.cs` (new)

```csharp
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Azure.Functions.Worker;
using PS.AppPlatform.Auth;
using Xunit;

namespace PS.Management.Tests;

/// <summary>
/// Everything needs the admin role (authentication:requiredRole) unless a function opts out. These lists
/// are the opt-outs. A new entry is a security decision, not a test fix.
/// </summary>
public class FunctionPolicyTests
{
    private static readonly List<(string Name, string? Route, MethodInfo Method)> Functions =
        typeof(Program).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            .Select(m => (Attribute: m.GetCustomAttribute<FunctionAttribute>(), Method: m))
            .Where(x => x.Attribute != null)
            .Select(x => (x.Attribute!.Name, Route(x.Method), x.Method))
            .ToList();

    private static string? Route(MethodInfo method) =>
        method.GetParameters()
            .Select(p => p.GetCustomAttribute<HttpTriggerAttribute>()?.Route)
            .FirstOrDefault(r => r != null);

    private static IEnumerable<T> On<T>(MethodInfo method) where T : Attribute =>
        method.GetCustomAttributes<T>().Concat(method.DeclaringType!.GetCustomAttributes<T>());

    [Fact]
    public void AnyAuthenticatedUser_MayCallOnlyThese() =>
        Assert.Equal(
            ["AcceptInvitation", "GetMyTenants", "GetUserMemberships", "PreviewInvitation", "RegisterApplication"],
            Functions
                .Where(f => On<AuthorizeAttribute>(f.Method).Any(a => a.Policy == PlatformPolicies.AuthenticatedOnly))
                .Select(f => f.Name).Order(StringComparer.Ordinal));

    [Fact]
    public void AnonymousCallers_MayCallOnlyThese() =>
        Assert.Equal(
            ["GetHealth", "GetWebAppConfiguration", "StaticContent"],
            Functions
                .Where(f => On<AllowAnonymousAttribute>(f.Method).Any())
                .Select(f => f.Name).Order(StringComparer.Ordinal));

    [Fact]
    public void EveryAdminFunction_KeepsTheAdminRequirement()
    {
        var admin = Functions.Where(f => f.Route?.StartsWith("api/admin/", StringComparison.Ordinal) == true).ToList();

        Assert.Equal(23, admin.Count);
        Assert.All(admin, f =>
        {
            Assert.Empty(On<AllowAnonymousAttribute>(f.Method));
            Assert.DoesNotContain(On<AuthorizeAttribute>(f.Method), a => a.Policy != null);
        });
    }
}
```

Count the functions with a route under `api/admin/` in `AdminFunctions.cs` and `InvitationFunctions.cs`;
if there are not 23, use the counted number and mention it in the report.

## Verify

Run both blocks of the README. Prove once that the policy test works: put
`[Authorize(Policy = PlatformPolicies.AuthenticatedOnly)]` on `GetApplications`, run
`dotnet test tests/Management.Tests -c Release --filter FullyQualifiedName~FunctionPolicyTests`
(it must fail), and remove it again.

**Expected:** 0 warnings; every test passes, including one regression test per confirmed finding.

## Done when

- [ ] `M7-review.md` answers all 8 questions and gives a verdict for C1 to C6 and every further finding.
- [ ] Every confirmed finding has a fix and a test that failed before the fix, or a recorded reason.
- [ ] `FunctionPolicyTests` pins the exceptions.

## Commit

```
M7: management security review; findings fixed, function policies pinned by a test
```
