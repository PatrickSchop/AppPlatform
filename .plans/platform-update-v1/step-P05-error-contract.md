# Step P5: One error contract, no exception text in responses

**Depends on:** P4.
**Container plan:** S1.3, S4.
**Working directory:** `C:\Dev\AppPlatform`.

## Goal

Every platform error response has the body:

```json
{ "error": "<snake_case_code>", "message": "<optional human-readable text>" }
```

- `error` is a stable code that clients branch on. The client already reads it
  (`clients/app-client/src/api-client.ts`, `onErrorCode`, `ApiError.code`).
- `message` is optional and fixed text written by us.
- **Neither field ever contains exception text** (`ex.Message`), which can leak server names,
  connection details or SQL.

Today the platform breaks this rule in four places:

| Where | Today |
|---|---|
| `BackgroundTaskEndpoints` | English sentences in `error` (`"Invalid task ID format"`, `$"Unknown taskType: {…}"`) |
| `DatabaseEndpoints` | sentence in `error` when disabled; `message = ex.Message` and `message = result.Message` (which embeds `ex.Message` from `DatabaseMigrator`) on failure |
| `HealthEndpoints` | `message = ex.Message` on a 500 (this endpoint is anonymous) |
| codes | spread as string literals over `FunctionAuthorizationMiddleware` and `TenantResolver` |

**This changes response bodies** of the task endpoints and the database endpoint. It goes into
release 0.3.0 with a note (P12). No client in this repo branches on the old sentences. Check with the
grep in task 6.

## Tasks

### 1. `src/PS.AppPlatform/Endpoints/PlatformErrors.cs` (new)

```csharp
namespace PS.AppPlatform.Endpoints;

/// <summary>
/// The error codes the platform returns, in the body { "error": "&lt;code&gt;", "message": "..." }.
/// Apps reuse these where they fit and add their own codes in the same snake_case style.
/// The "error" field is a stable code; "message" is optional fixed text. Neither ever carries
/// exception text. See docs/creating-an-app.md, "Returning errors".
/// </summary>
public static class PlatformErrors
{
    // Authentication and authorization (FunctionAuthorizationMiddleware)
    public const string Unauthorized = "unauthorized";
    public const string Forbidden = "forbidden";

    // Tenancy (TenantResolver)
    public const string NotRegistered = "not_registered";
    public const string TenantForbidden = "tenant_forbidden";
    public const string TenantRequired = "tenant_required";
    public const string RegistryUnavailable = "registry_unavailable";

    // Request validation
    public const string InvalidBody = "invalid_body";
    public const string BodyRequired = "body_required";

    // Background tasks
    public const string InvalidTaskId = "invalid_task_id";
    public const string TaskNotFound = "task_not_found";
    public const string TaskTypeRequired = "task_type_required";
    public const string UnknownTaskType = "unknown_task_type";

    // Database endpoint
    public const string ApiMigrationDisabled = "api_migration_disabled";
    public const string MigrationFailed = "migration_failed";

    /// <summary>The body for an error response.</summary>
    public static object Body(string code, string? message = null) =>
        message is null ? new { error = code } : new { error = code, message };
}
```

### 2. Point the existing codes at it

- In `src/PS.AppPlatform/Tenancy/TenantResolver.cs`, the class `TenantErrors` stays: it is public,
  and apps or tests may use it. Change its values to reference `PlatformErrors`:

  ```csharp
  public const string NotRegistered = PlatformErrors.NotRegistered;
  ```

  Do the same for `TenantForbidden`, `TenantRequired` and `RegistryUnavailable`. Add
  `using PS.AppPlatform.Endpoints;`. If that creates a circular-namespace concern, there is none
  (same assembly), so go ahead.
- In `src/PS.AppPlatform/Auth/FunctionAuthorizationMiddleware.cs`, replace
  `new { error = "unauthorized" }` with `PlatformErrors.Body(PlatformErrors.Unauthorized)` and
  `new { error = "forbidden" }` with `PlatformErrors.Body(PlatformErrors.Forbidden)`. The tenancy
  stop already serializes `new { error = stop.Error }`; change it to `PlatformErrors.Body(stop.Error)`.

`JsonSerializer.Serialize(object)` serializes the runtime type of the anonymous object, so the
output is unchanged (`{"error":"unauthorized"}`).

### 3. `BackgroundTaskEndpoints.cs`

Replace each error result as follows (keep the status code types):

| Old | New |
|---|---|
| `new { error = "Invalid task ID format" }` | `PlatformErrors.Body(PlatformErrors.InvalidTaskId, "The task id is not a valid GUID.")` |
| `new { error = "Task not found" }` | `PlatformErrors.Body(PlatformErrors.TaskNotFound)` |
| `new { error = "Request body is required" }` | `PlatformErrors.Body(PlatformErrors.BodyRequired)` |
| `new { error = "Invalid request format" }` | `PlatformErrors.Body(PlatformErrors.InvalidBody)` |
| `new { error = "taskType is required" }` | `PlatformErrors.Body(PlatformErrors.TaskTypeRequired, "taskType is required.")` |
| `new { error = $"Unknown taskType: {createRequest.TaskType}" }` | `PlatformErrors.Body(PlatformErrors.UnknownTaskType)` |

The unknown task type deliberately does not echo the type back, since echoing request input into
responses invites reflected-content problems.

Also check: does `JsonSerializer.Deserialize<CreateTaskRequest>` throw on malformed JSON? It does
(`JsonException`), and the outer `catch` returns a plain 500. Add a
`catch (JsonException) { return new BadRequestObjectResult(PlatformErrors.Body(PlatformErrors.InvalidBody)); }`
before the generic `catch (Exception ex)` in `CreateAsync`, so a bad body is a 400, not a 500.

### 4. `DatabaseEndpoints.cs`

- Disabled: `new ObjectResult(PlatformErrors.Body(PlatformErrors.ApiMigrationDisabled, "Database migration over the API is disabled.")) { StatusCode = 403 }`.
- Success: unchanged. The success `message` comes from fixed strings ("Database is up to date",
  "Successfully applied …").
- Failure (`!result.Success`): log the detail and return a code only:

  ```csharp
  _logger.LogError("Database migration over the API failed: {Message}", result.Message);
  return new ObjectResult(PlatformErrors.Body(PlatformErrors.MigrationFailed, "The migration failed; see the application log.")) { StatusCode = 500 };
  ```

- `catch (Exception ex)`: keep `_logger.LogError(ex, ...)` and return the same `MigrationFailed`
  body as the failure case.

### 5. `HealthEndpoints.cs`

In the `catch`, replace `new { status = "error", message = ex.Message }` with
`new { status = "error" }`. The `_logger.LogError(ex, ...)` line stays.

### 6. Check for remaining leaks and old consumers

```bash
grep -rn "ex.Message\|exception.Message" src/PS.AppPlatform/Endpoints src/PS.AppPlatform/Auth src/PS.AppPlatform/Tenancy src/PS.AppPlatform/StaticContent
grep -rn "Invalid task ID format\|Task not found\|taskType is required\|Unknown taskType\|migration over the API is disabled" --include=*.ts --include=*.tsx --include=*.cs --include=*.html clients starters apps samples templates/content tests src | grep -v node_modules | grep -v /bin/ | grep -v /obj/ | grep -v /dist/
```

- The first grep may only print lines that pass `ex` to a logger (`_logger.Log...(ex, ...)`),
  never into a response object. Fix any other hit the same way as above.
- The second grep may only print the new `message` texts you wrote in task 3/4, and test assertions
  you are about to update. Any client code that branches on an old sentence must switch to the code.

### 7. Tests

1. Update the existing tests that assert the old bodies. Find them with the second grep above,
   limited to `tests/`. In `tests/Management.Tests/AdminEndpointTests.cs`, only change assertions on
   **platform** responses, such as the middleware's `unauthorized`/`forbidden`, which keep their
   values. Management's own codes are not part of this step.
2. New test class `tests/PS.AppPlatform.Tests/ErrorContractTests.cs`:
   - `BackgroundTaskEndpoints.GetByIdAsync` with id `"not-a-guid"` → `BadRequestObjectResult` whose
     value serializes (with `JsonSerializer.Serialize`) to JSON containing `"error":"invalid_task_id"`.
     Construct the endpoint the way the existing endpoint tests do (look in `EndpointTests.cs` and
     `TaskContractTests.cs` for how `BackgroundTaskEndpoints` is built). If it has many
     dependencies, use NSubstitute substitutes.
   - `CreateAsync` with body `{` (malformed) → 400 with `"error":"invalid_body"`.
   - `CreateAsync` with `{"taskType":"nope"}` and a registry that does not know `nope` → 400,
     `"error":"unknown_task_type"`, and the serialized body does **not** contain `nope`.
   - `DatabaseEndpoints.InitializeAsync` with `database:apiMigration:enable=true` and a migrator that
     throws `new InvalidOperationException("Server=secret-host;Password=x")` → 500, body contains
     `"error":"migration_failed"`, and does **not** contain `secret-host`.
   - Same with a migrator returning `new MigrationResult { Success = false, Message = "Error applying 101_x.sql: Server=secret-host" }`
     → body does not contain `secret-host`.
   - `HealthEndpoints.GetHealthAsync` where `IHostingEnvironment.EnvironmentType` throws
     `new Exception("secret-host")` (substitute) → 500, body does not contain `secret-host`.
   - `PlatformErrors.Body("x")` serializes to `{"error":"x"}`, and `Body("x","y")` to
     `{"error":"x","message":"y"}`.

### 8. Documentation

- `docs/creating-an-app.md`: add a section "Returning errors" with:
  - the JSON shape;
  - "use `PlatformErrors.Body(code, message?)`";
  - "codes are snake_case and stable; clients branch on them";
  - "never put `ex.Message` or request input in a response: log it instead";
  - a two-line example from an endpoint;
  - "on the client, `describeApiError(error, { codeMessages })` turns a code into text" (link to
    the client README).
- `docs/security.md`: add a short section "Error responses" with the same rule and why: exception
  text leaks infrastructure details, and echoed input enables reflected content.
- `clients/app-client/README.md`: the "Showing errors" section from P4 states the contract. Check
  that it matches this step.

## Verify

```bash
cd /c/Dev/AppPlatform
dotnet build AppPlatform.slnx -c Release
dotnet test AppPlatform.slnx -c Release --no-build
grep -rn "message = ex.Message" src/PS.AppPlatform    # prints nothing
```

**Expected:** build with 0 warnings; all tests pass, including `ErrorContractTests` and
`Management.Tests`; the grep prints nothing.

## Done when

- [ ] `PlatformErrors` exists, and middleware, resolver and endpoints use it.
- [ ] No platform response contains exception text or echoed input (tested).
- [ ] A malformed task body is a 400 `invalid_body`.
- [ ] Docs describe the contract.

## Commit

```
P5: platform error contract { error, message? } with PlatformErrors; no exception text in responses
```
