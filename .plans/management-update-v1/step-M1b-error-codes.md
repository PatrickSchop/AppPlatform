# Step M1b: One set of error codes

**Depends on:** M1a.
**Container plan:** M1 (`ManagementErrors`), M-S3.
**Approval needed:** no.

## Goal

Every error answer of Management has the body `{ "error": "<code>" }`, with codes from one class.
Today the codes are literals, `InvitationEndpoints` answers `{ "code": ... }` or an empty body,
`RegistryEndpoints` puts an English sentence in `error`, and three cases answer 500 by accident:
disabling the management application, creating a tenant in an unknown application, and an id in an
invitation URL that is not a GUID.

## Files

| File | Change |
|---|---|
| `apps/Management/Api/ManagementErrors.cs` | new |
| `apps/Management/Api/AdminEndpoints.cs`, `InvitationEndpoints.cs`, `RegistryEndpoints.cs`, `InvitationFunctions.cs` | use it |
| `apps/Management/Registry/RegistryService.cs`, `RegistryCallers.cs` | use it |
| `tests/Management.Tests/RegistryEndpointTests.cs` | result types, one assertion |
| `tests/Management.Tests/ManagementErrorTests.cs` | new |

## Tasks

### 1. `apps/Management/Api/ManagementErrors.cs` (new)

```csharp
namespace PS.Management.Api;

/// <summary>
/// Error codes of the management app, next to the platform's PlatformErrors. Every error answer has the
/// body PlatformErrors.Body(code, message?). The WebApp maps the codes to text in
/// WebApp/src/app/shared/error-messages.ts: keep the two in step.
/// </summary>
public static class ManagementErrors
{
    // Requests
    public const string NotFound = "not_found";
    public const string InvalidAppId = "invalid_app_id";
    public const string InvalidIds = "invalid_ids";
    public const string Validation = "validation";
    public const string ActorNotRegistered = "actor_not_registered";

    // Applications and roles
    public const string CannotDisableManagement = "cannot_disable_management";
    public const string RoleNotDeprecated = "role_not_deprecated";
    public const string RoleInUse = "role_in_use";

    // Tenants and teams
    public const string SingleTenantApp = "single_tenant_app";
    public const string LastTenant = "last_tenant";
    public const string DefaultTeam = "default_team";

    // Users and members
    public const string LastAdmin = "last_admin";
    public const string TeamNotFound = "team_not_found";
    public const string TeamNotInApplication = "team_not_in_application";
    public const string TeamRequired = "team_required";
    public const string InvalidRoles = "invalid_roles";
    public const string DeprecatedRole = "deprecated_role";
    public const string CrossAppRole = "cross_app_role";

    // Invitations
    public const string InvitationExpired = "invitation_expired";
    public const string InvitationUsed = "invitation_used";
    public const string AlreadyBound = "already_bound";
    public const string IdentityAlreadyRegistered = "identity_already_registered";

    // Registry API (called by apps and deployers)
    public const string CallerNotAllowed = "caller_not_allowed";
    public const string KeyMismatch = "key_mismatch";
    public const string InvalidManifest = "invalid_manifest";
    public const string TidRequired = "tid_required";
}
```

`invalid_body` comes from `PlatformErrors.InvalidBody` (`PS.AppPlatform.Endpoints`).

### 2. `AdminEndpoints.cs`

Add `using PS.AppPlatform.Endpoints;`. Replace every literal, keeping the result types:

| Old | New |
|---|---|
| `new { error = "invalid_app_id" }` | `PlatformErrors.Body(ManagementErrors.InvalidAppId)` |
| `new { error = "invalid_ids" }` | `PlatformErrors.Body(ManagementErrors.InvalidIds)` |
| `new { error = "invalid_body" }` | `PlatformErrors.Body(PlatformErrors.InvalidBody)` |
| `new { error = "not_found" }` | `PlatformErrors.Body(ManagementErrors.NotFound)` |
| `new { error = "actor_not_registered" }` | `PlatformErrors.Body(ManagementErrors.ActorNotRegistered)` |
| `new { error = ex.Code }` | `PlatformErrors.Body(ex.Code)` |
| `new { error = ex.Message, field = ex.Field }` (in `CreateUserAsync`) | `new { error = ex.Message, field = ex.Field }`: keep. `RegistryValidationException.Message` is a code from `ManagementErrors`, and `field` is extra information |
| `new { error = "validation", details }` (twice) | `new { error = ex.Message, field = ex.Field }`, and delete the `details` line above it. The answer now names the actual problem (`deprecated_role`, `cross_app_role`) |

`ManagementErrors.Validation` is then unused: remove that constant.

Replace `new UnauthorizedResult()` with
`new UnauthorizedObjectResult(PlatformErrors.Body(PlatformErrors.Unauthorized))` everywhere in the file.

Add the two missing catches:

- `PatchApplicationAsync`: after the `RegistryNotFoundException` catch, add
  ```csharp
        catch (RegistryConflictException ex)
        {
            return new ObjectResult(PlatformErrors.Body(ex.Code)) { StatusCode = 409 };
        }
  ```
- `CreateTenantAsync`: before the `RegistryConflictException` catch, add
  ```csharp
        catch (RegistryNotFoundException)
        {
            return new NotFoundObjectResult(PlatformErrors.Body(ManagementErrors.NotFound));
        }
  ```

### 3. `InvitationEndpoints.cs`

Add `using PS.AppPlatform.Endpoints;`, then:

| Old | New |
|---|---|
| `new UnauthorizedResult()` | `new UnauthorizedObjectResult(PlatformErrors.Body(PlatformErrors.Unauthorized))` |
| `new NotFoundResult()` | `new NotFoundObjectResult(PlatformErrors.Body(ManagementErrors.NotFound))` |
| `new { error = "actor_not_registered" }` | `PlatformErrors.Body(ManagementErrors.ActorNotRegistered)` |
| `new { code = ex.Code }` | `PlatformErrors.Body(ex.Code)` |
| `if (ex.Code == "invitation_expired" \|\| ex.Code == "invitation_used") return new StatusCodeResult(StatusCodes.Status410Gone);` | `if (ex.Code is ManagementErrors.InvitationExpired or ManagementErrors.InvitationUsed) return new ObjectResult(PlatformErrors.Body(ex.Code)) { StatusCode = StatusCodes.Status410Gone };` |

### 4. `InvitationFunctions.cs`

`Guid.Parse` throws on a bad id, which is a 500. In the three admin functions, write (example for the
first; do the same for `GetUserInvitations` with `userId` and `RevokeInvitation` with `invitationId`):

```csharp
        => Guid.TryParse(userId, out var id)
            ? inner.CreateInvitationAsync(req, id, req.HttpContext.RequestAborted)
            : InvalidId();
```

and add to the class (with `using PS.AppPlatform.Endpoints;`):

```csharp
    private static Task<IActionResult> InvalidId() =>
        Task.FromResult<IActionResult>(new BadRequestObjectResult(PlatformErrors.Body(ManagementErrors.InvalidIds)));
```

### 5. `RegistryEndpoints.cs`

Add `using PS.AppPlatform.Endpoints;`, then:

| Old | New |
|---|---|
| `new { error = authError }` (twice) | `PlatformErrors.Body(authError)` |
| `new { error = "invalid_body" }` (twice) | `PlatformErrors.Body(PlatformErrors.InvalidBody)` |
| `new { error = "key_mismatch" }` | `PlatformErrors.Body(ManagementErrors.KeyMismatch)` |
| `new { error = ex.Message }` | `PlatformErrors.Body(ManagementErrors.InvalidManifest, ex.Message)` |
| `new { error = "tid_required" }` (twice) | `PlatformErrors.Body(ManagementErrors.TidRequired)` |
| `new NotFoundResult()` (twice) | `new NotFoundObjectResult(PlatformErrors.Body(ManagementErrors.NotFound))` |

`ex.Message` stays here, in `message`: it is the fixed text of `AppManifestValidator` that tells a
deployer which role name is wrong, and only a trusted deployer reaches that line. Put that reason in a
one-line comment above it.

The platform client of this endpoint (`ManagementApiTenantDirectory`) looks only at the status code of
a 404, so the new body changes nothing for running apps.

### 6. `RegistryService.cs` and `RegistryCallers.cs`

Add `using PS.Management.Api;`. Replace each literal in `throw new RegistryConflictException("...")` and
in the second argument of `throw new RegistryValidationException("...", "...")` with its constant, and
`return "caller_not_allowed";` with `return ManagementErrors.CallerNotAllowed;`. Leave
`RegistryNotFoundException`, `InvalidOperationException` and the field names (`"teamId"`, `"roleIds"`)
as they are.

### 7. Tests

`tests/Management.Tests/RegistryEndpointTests.cs`: the 404 answers now have a body.
Replace `NotFoundResult` with `NotFoundObjectResult` (three tests). In
`RegisterThenGetMemberships_WithServicePrincipalId_DoesNotReturn403` replace
`Assert.IsNotType<ObjectResult>(getResult);` plus the line after it with
`Assert.IsType<NotFoundObjectResult>(getResult);  // no memberships yet: 404, not 403`.
`RegisterAsync_InvalidRoleName_Returns400` stays as it is and must still pass (the body names `UPPER`).

`tests/Management.Tests/ManagementErrorTests.cs` (new). Use the in-memory context from
`CreateInvitedUserTests.CreateContext` (`CreateInvitedUserTests.cs:14`) and requests like
`RegistryEndpointTests.CreateRequestWithClaimsAndBody` (`RegistryEndpointTests.cs:46`); copy both helpers
into the new class. Build the endpoints directly:

```csharp
new AdminEndpoints(svc, db, Options.Create(options), new MockLogger<AdminEndpoints>())
new InvitationEndpoints(svc, db, Options.Create(options))
```

Read the code of a result with:

```csharp
private static (int Status, string? Error) Read(IActionResult result)
{
    var body = Assert.IsAssignableFrom<ObjectResult>(result);
    using var json = JsonDocument.Parse(JsonSerializer.Serialize(body.Value));
    return (body.StatusCode ?? 200, json.RootElement.GetProperty("error").GetString());
}
```

Cases:

1. `PatchApplicationAsync` with `{ isDisabled: true }` on the application with key `management` →
   409, `cannot_disable_management`.
2. `CreateTenantAsync` with an unknown application id and `{ name: "x" }` → 404, `not_found`.
3. `PreviewInvitationAsync` with an unknown token → 404, `not_found`.
4. `PreviewInvitationAsync` after `ExpiresUtc` was set to the past → 410, `invitation_expired`.
5. `AcceptInvitationAsync` a second time with the same token → 410, `invitation_used`. Set
   `context.RequestServices = new ServiceCollection().BuildServiceProvider()` on the request.
6. `AcceptInvitationAsync` by an identity that already belongs to another user → 409,
   `identity_already_registered`.
7. `new InvitationFunctions(endpoints).RevokeInvitation(request, "not-a-guid")` → 400, `invalid_ids`.
8. `AddMemberAsync` with a deprecated role id → 400, `deprecated_role`.
9. Every constant of `ManagementErrors` (by reflection, `GetFields(BindingFlags.Public | BindingFlags.Static)`)
   matches `^[a-z]+(_[a-z]+)*$`, and no two are equal.

## Verify

Run the ".NET" block of the README, then:

```bash
grep -nE "error = \"|code = |NotFoundResult\(|UnauthorizedResult\(|StatusCodeResult\(" apps/Management/Api/*.cs   # prints nothing
grep -nE "Exception\(\"[a-z_]+\"\)|, \"[a-z]+_[a-z_]+\"\)" apps/Management/Registry/RegistryService.cs               # prints nothing
```

**Expected:** 0 warnings, all tests pass, both greps print nothing.

## Done when

- [ ] Every error answer of the three endpoint classes has an `error` code from `ManagementErrors` or
      `PlatformErrors`.
- [ ] Disabling the management application answers 409.
- [ ] A bad id in an invitation URL answers 400.

## Commit

```
M1b: ManagementErrors; every Management error answer is { error: code }
```
