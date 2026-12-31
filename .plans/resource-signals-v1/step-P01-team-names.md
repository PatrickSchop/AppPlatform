# Step P01: Team names

**Depends on:** nothing in this plan. It needs `client-signals-v1` verified and the 0.4.1 fixes on `main`.
**Container plan:** D2, A2.
**Delivers:** R1.
**Approval needed:** no.
**Planner:** not needed.
**Start patch:** none.

## Goal

An app knows only the ids of the teams a user belongs to, so it cannot let the user choose a team by name. After this
step `TenantMembership.Teams` and `ITenantContext.Teams` give id and name. Nothing that compiles today breaks, and
`TeamIds` stays what access checks use.

## Context

**Terms.** A *team* groups users inside a tenant. The *directory* (`ITenantDirectory`) tells which tenants, teams and
roles a signed-in person has. In production an app asks the management app over HTTP (`ManagementApiTenantDirectory`);
in development it reads settings (`ConfigTenantDirectory`); the management app reads its own database
(`LocalRegistryTenantDirectory`, through `MembershipQuery`). `TenantResolver` picks the tenant of a request and fills the
scoped `TenantContext`.

**Read** (only these):

| File and lines | What for | Tasks |
|---|---|---|
| `src/PS.AppPlatform/Tenancy/ITenantDirectory.cs` (all, 20) | the records to extend | 1 |
| `src/PS.AppPlatform/Tenancy/ITenantContext.cs` (all, 69) | interface and `TenantContext` | 2 |
| `src/PS.AppPlatform/Tenancy/TenantResolver.cs:73-107` (end of `ResolveAsync`) | the one call of `context.Set` in the platform's resolver | 2 |
| `src/PS.AppPlatform/Tenancy/ConfigTenantDirectory.cs` (all, 133) | development directory | 3 |
| `apps/Management/Registry/MembershipQuery.cs:39-93` (`GetAsync`) | the teams are already loaded in `teams` | 4 |
| `docs/multi-tenancy.md:51-83`, `:488-512` | places for the documentation | 5 |
| `tests/PS.AppPlatform.Tests/TenancyContractTests.cs:94-123` | example of a `ConfigTenantDirectory` test | 6 |
| `tests/PS.AppPlatform.Tests/ManagementApiTenantDirectoryTests.cs:47-101` | example of a test with a fake HTTP answer | 6 |
| `tests/PS.AppPlatform.Tests/TenantResolutionTests.cs:26-62`, `:82-92`, `:390-480` (`DirectoryConfig`, a test, `Harness`) | example of a resolver test | 6 |
| `tests/Management.Tests/MembershipQueryTests.cs:1-83` | seed (`SeedAsync`: tenant "T1", teams "Team1" and "Team2", one user in both) and example | 6 |
| `tests/Management.Tests/RegistryEndpointTests.cs:20-70`, `:197-229` | helpers `BuildServicesWithManagementAppAsync` and `CreateRequestWithClaimsAndBody`; example of a call as the app itself | 6 |
| `tests/PS.AppPlatform.Tests/StaticContentFallbackTests.cs:32-36` | how a test executes an `IActionResult` and gets the body | 6 |

**Use:**

- `Team` (`apps/Management/Registry/Team.cs:5`): `Guid Id` (from `Entity`), `Guid TenantId`, `string Name`, `bool IsDefault`.
- `TenantContext.SetUser(Guid userId)` and `SetSystem(Guid tenantId)` (`ITenantContext.cs`): a user without a tenant,
  and code without a user (background tasks). Both have no teams.
- `JsonSerializerOptions.Web`: what `ManagementApiTenantDirectory` reads the answer with (camelCase; unknown properties
  are ignored; a missing property keeps its initial value).

**Project rules that apply here:**

- Warnings are errors; nullable is on. Public members that are not self-explanatory get a `<summary>`.
- `ConfigTenantDirectory` skips an invalid entry silently; it does not throw.
- Tests are xUnit; names are sentences with underscores (`Header_selects_a_member_tenant`) or follow the file.
- Keep the line endings and a byte-order mark that a file already has (`docs/multi-tenancy.md` starts with one).

## Files

| File | Change |
|---|---|
| `src/PS.AppPlatform/Tenancy/ITenantDirectory.cs` | `TeamInfo`; `TenantMembership.Teams` |
| `src/PS.AppPlatform/Tenancy/ITenantContext.cs` | `Teams` on the interface and on `TenantContext` |
| `src/PS.AppPlatform/Tenancy/TenantResolver.cs` | passes the teams on |
| `src/PS.AppPlatform/Tenancy/ConfigTenantDirectory.cs` | team names, named teams per membership |
| `apps/Management/Registry/MembershipQuery.cs` | fills `Teams` |
| `docs/multi-tenancy.md` | documentation |
| `tests/PS.AppPlatform.Tests/TenancyContractTests.cs`, `ManagementApiTenantDirectoryTests.cs`, `TenantResolutionTests.cs` | tests |
| `tests/Management.Tests/MembershipQueryTests.cs`, `RegistryEndpointTests.cs` | tests |

## Tasks

### 1. `ITenantDirectory.cs`

```csharp
public sealed record TeamInfo(Guid Id, string Name);

public sealed record TenantMembership(/* the four parameters stay exactly as they are */)
{
    /// <summary>The teams of TeamIds with their names, ordered by name. Empty when the directory gives no names.</summary>
    public IReadOnlyList<TeamInfo> Teams { get; init; } = [];
}
```

`Teams` must not become a constructor parameter: apps and tests construct the record with four arguments.

### 2. `ITenantContext.cs` and `TenantResolver.cs`

- `ITenantContext` gets `IReadOnlyList<TeamInfo> Teams => [];`, a default implementation, so that test fakes of apps
  still compile. Its summary says that `TeamIds` is what access checks use and that `Teams` can be empty.
- `TenantContext` implements it as a public property. `Set` gets an optional last parameter
  `IReadOnlyList<TeamInfo>? teams = null`; null means empty. After `SetUser` and `SetSystem` it is empty.
- `TenantResolver` passes `selected.Teams` to `Set`. Nothing else changes there.

### 3. `ConfigTenantDirectory.cs`

A membership in the settings may list teams:

```json
"memberships": [
  { "tenantId": "...", "roles": ["editor"],
    "teams": [ { "id": "<guid>", "name": "Sales" }, { "id": "<guid>", "name": "Support" } ] }
]
```

- An entry without a valid GUID `id` or without a `name` is skipped.
- With at least one valid entry: `TeamIds` holds those ids in the order of the settings, and the synthetic team is not
  added. `Teams` holds the same teams, ordered by name (`StringComparer.OrdinalIgnoreCase`).
- With none: one synthetic team as today (`DeterministicTeamId`, the same id as now), named `Default`.

### 4. `MembershipQuery.cs`

Set `Teams` on each `TenantMembership`: the teams of `teamIdsInTenant`, each once, with id and name, ordered by name
(`StringComparer.OrdinalIgnoreCase`). Only teams the user is a member of, never the other teams of the tenant. No extra
database query: `teams` is already loaded. `TeamIds` and its order stay as they are.

### 5. `docs/multi-tenancy.md`

- Under "Tenant resolution", after the error table: a short paragraph with an example that returns
  `tenant.Teams` (id and name) from an app's own endpoint. It says: use `TeamIds` for access checks and `Teams` for display;
  `Teams` is empty when the management app is older than 0.5.0; `/api/me/tenants` does not return teams.
- Under "Quick start", where the config directory is explained: the optional `teams` list of a membership (the JSON of
  task 3) and what happens without it.
- Under "Caching and consistency": a renamed team shows its old name for up to `tenancy:cacheDuration`.

### 6. Tests

`TenancyContractTests.cs`:

1. A membership without `teams` → one team, name `Default`, and `Teams[0].Id == TeamIds[0]`.
2. A membership with teams `Support` and `Sales` in that order → `TeamIds` in that order; the names of `Teams` are
   `Sales`, `Support`; no third team.
3. A membership with three entries, one with id `not-a-guid` and one without a name → only the valid one, in both lists.
4. A `new TenantMembership(id, "A", [], [])` and a private `ITenantContext` fake that does not define `Teams` → `Teams`
   is empty on both (read the fake's through the interface).

`ManagementApiTenantDirectoryTests.cs`:

5. The answer is a literal JSON string with `"teamIds":["<guid>"]` and `"teams":[{"id":"<guid>","name":"Sales"}]` →
   `Teams` holds that id and name.
6. The same JSON without `teams` (an older management app) → `Teams` is empty and not null, `TeamIds` has one id.

`TenantResolutionTests.cs` (do not change `DirectoryConfig`, other tests use it):

7. User `v-oid` through the harness → `result.Tenant!.Teams` has one team, named `Default`.
8. A `TenantContext` after `SetUser(id)`, and another after `SetSystem(id)` → `Teams` is empty.

`MembershipQueryTests.cs`:

9. After `SeedAsync` → the names of `Teams` are `Team1`, `Team2`, and its ids equal `TeamIds` as a set.
10. After `SeedAsync`, plus a team `Other` in the same tenant without this user → `Other` is not in `Teams`.

`RegistryEndpointTests.cs` (the answer as it goes over the wire):

11. Register `test-app` with a service principal, as `GetMembershipsAsync_ByAppOwner_Returns200` does. Through the
    `RegistryDbContext` of the services, add a tenant, teams `Support` and `Sales`, and a bound user (`BoundUtc` set) in both, as
    `SeedAsync` does. Call `GetMembershipsAsync` as the app, with the `ObjectId` of the user as `oid` and their `IssuerTenantId`
    as `tid`. Execute the result as `StaticContentFallbackTests` does, so that MVC writes the JSON and not the test. The body
    contains `"teams":[{"id":`, and `JsonSerializer.Deserialize<UserMemberships>(body, JsonSerializerOptions.Web)`, which is
    how `ManagementApiTenantDirectory` reads it, gives `Teams` with the names `Sales`, `Support` and the ids of those teams.

## Risks

- Lines can have moved by the 0.4.1 fixes. Find the named type or function; the content counts. If `TenantMembership`
  or `TenantContext.Set` has other parameters than shown here, stop and report.

## Verify

```bash
dotnet build AppPlatform.slnx -c Release
dotnet test tests/Management.Tests -c Release --no-build --filter "FullyQualifiedName~MembershipQueryTests|FullyQualifiedName~RegistryEndpointTests"
dotnet test tests/PS.AppPlatform.Tests -c Release --no-build --filter "FullyQualifiedName~TenancyContractTests|FullyQualifiedName~ManagementApiTenantDirectoryTests|FullyQualifiedName~TenantResolutionTests"
dotnet test tests/Management.Tests -c Release --no-build
dotnet test tests/PS.AppPlatform.Tests -c Release --no-build
```

The last two may run at the same time. The last needs Azurite's table service (see the step README).

**Expected:**
- build with 0 warnings and 0 errors;
- the new tests above run and pass;
- both full runs pass, 0 failed and 0 skipped: 3 more Management tests and 8 more platform tests than the start counts in
  the step README, when each case above is one test.

## Done when

- [ ] `TenantMembership` still has exactly four constructor parameters, and `Teams` as an init property.
- [ ] `ITenantContext.Teams` has a default implementation; `TestTenantContext` in `BackgroundTaskServiceTests.cs` is unchanged
      and compiles.
- [ ] `MembershipQuery` returns the names of the user's own teams only, without a new query.
- [ ] A test reads the JSON of the membership endpoint back into `UserMemberships`, with the names in `Teams`.
- [ ] A development membership can list named teams; without a list there is one team named `Default`.
- [ ] `docs/multi-tenancy.md` describes `Teams`, the `teams` setting and the delay after renaming.
- [ ] All tests pass.

## Commit

```
P01: an app reads its user's teams with their names
```
