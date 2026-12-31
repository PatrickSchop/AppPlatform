# Versioning Policy

## Overview

Both packages (`PS.AppPlatform` and `PS.AppPlatform.Functions`) use **semantic versioning** and are released together as a lockstep.

## Version Source

`VersionPrefix` in `Directory.Build.props` is the single source of truth for version numbers. All packages derive their version from this property.

Local builds append `-local` suffix (via `VersionSuffix`), so local packages are never confused with published releases.

## Release Process

- **Patch (0.x.Z)**: Bug fixes to platform code, schema migration fixes. No API surface changes.
- **Minor (0.Y.0)**: New endpoints added to `endpoints/` directory, new public services. **Consuming apps pick up new shims on upgrade without code changes** â€” this is the payoff of source injection over code generation.
- **Major (X.0.0)**: Breaking changes to public interfaces (`IXxxEndpoint` contracts, endpoint signatures, data layer conventions).

## The Lockstep Rule: Critical

**Both packages must be released at the same version number.**

### Why

An app's `packages.lock.json` can contain:
```json
"PS.AppPlatform": "0.3.0",
"PS.AppPlatform.Functions": "0.2.0"
```

If the Functions package was injected at version 0.2.0 but the platform was upgraded to 0.3.0, a breaking change in 0.3.0's public interface will cause **compilation errors in the injected source**.

### Enforcement

The MSBuild targets file can validate version equality at build time:

```xml
<Target Name="ValidatePlatformVersions" BeforeTargets="Build">
  <Error Condition="'$(PS_AppPlatform_Version)' != '$(PS_AppPlatform_Functions_Version)'"
         Text="PS.AppPlatform and PS.AppPlatform.Functions must have the same version." />
</Target>
```

(Not yet implemented; consider adding if version mismatches become common.)

## Publishing

1. Update `VersionPrefix` in `Directory.Build.props`
2. Run `dotnet pack -c Release -o artifacts`
3. Push both `.nupkg` files to NuGet.org with the same version

The GitHub Actions publish workflow enforces this by packing both projects in one action.

## Release History

### 0.5.0

Adds team names and signals for one resource. An app that uses neither behaves as before.

**New:**
- `ITenantContext.Teams` and `TenantMembership.Teams` give the user's teams with id and name. `TeamIds` stays what access
  checks use. `Teams` is empty when the management app is older than 0.5.0: update that first
  ([multi-tenancy.md](multi-tenancy.md)).
- A signal topic can belong to one resource, also for people who are not signed in: `SignalScope.Resource`,
  `ISignalResourceResolver` and `GET /api/signals/anonymous/wait` ([signals.md](signals.md)).
- `SignalClient`: headers per subscription, `anonymous` and `keepAlive()`. A topic that the server refuses is no longer asked
  for, until it is subscribed again.

**When you update:**
- Every app gets the function `GetAnonymousSignals`. Without a resource topic that allows anonymous clients it refuses every
  request. If your app has a test that lists its anonymous functions, add it.
- `PlatformSignals` has a new member, `keepAlive()`. A test fake with that type needs it.
- Update the NuGet and npm packages together.

### 0.4.1

Repairs three defects. The first and third were also in 0.3.0 and 0.4.0, the second in 0.4.0. Nothing is breaking
compared with 0.4.0; coming from 0.3.0, read 0.4.0 below first.

- `--migrate` of an app with tenant data failed on Azure SQL with a managed identity (error 18456), after it had
  applied the migrations. The deployment stopped there. Update the packages and deploy again; the database is intact.
- The README of a generated app now gives the complete code to turn signals on.
- The template package left out `.gitignore`, `WebApp/.gitignore`, `WebApp/.npmrc`, `WebApp/.editorconfig` and
  `WebApp/.prettierrc`. In an app generated before, add `WebApp/.npmrc` with the line
  `@patrickschop:registry=https://npm.pkg.github.com`, and a `.gitignore` that lists `bin/`, `obj/`,
  `local.settings.json` and, with a front-end, `node_modules/`, `dist/` and `.angular/`. Check that none of these was
  committed.

### 0.4.0

Adds signals: a front-end hears within about a second that something changed ([signals.md](signals.md)). They are
off by default, and an app that does not use them gets no table.

**Breaking:**
- The packages need .NET 10 and Entity Framework Core 10. Set `TargetFramework` to `net10.0`, and raise pinned 9.x
  versions of Entity Framework Core and `Microsoft.AspNetCore.Authentication.JwtBearer` to 10.0.16 or later.
- `GET /api/tasks*` no longer runs tasks; `POST /api/tasks/check` does. The 0.4.0 clients call it. A front-end
  on an older client package never starts its tasks, so update the NuGet and npm packages together.
- The task timer (`ScheduledTaskCheck`) is gone. Tasks run only while someone uses the app. Remove the package
  `Microsoft.Azure.Functions.Worker.Extensions.Timer`, unless the app has its own timer, and the setting
  `backgroundTasks__checkSchedule`.

**Also changed:**
- When the server refuses the selected tenant, the client reads the user's tenants again, with a growing pause between
  tries. `onErrorCode` of `ApiClient` gets the request headers as a third argument.
- `MultiTenantSample` no longer lists `CheckTasks` under `authentication:anonymousFunctions`. Remove it from an app that
  copied it: the client sends its token.
- One check runs queued tasks one after another, and starts new ones for up to 2 minutes. With a `functionTimeout` of
  5 minutes a task can have only about 3. Let a handler finish within 3 minutes, or make it safe to run again.

**To turn signals on in an existing app:** before you deploy code that registers a topic, add two app settings:
`signals__enabled` = `true` and `signals__tableServiceUri` = `https://<app>storage.table.core.windows.net`. The app
creates the table itself. Deploying `infra/app.bicep` again with `signalsEnabled=true` also works, but it replaces all
app settings: pass the app's own parameters, and set again every setting that was added by hand.

An app does not start when it registers a topic while signals are off, or when signals are on with a missing or invalid
storage setting or table name. The error names the setting.

### 0.3.0

Changes the response body of task and database endpoints: `error` is now a stable code (see `PlatformErrors`), not a sentence. This is a breaking change to response bodies, allowed in a 0.x minor per this policy. Also adds database health probing, shared UI (toast, `describeApiError`), `AddValidatedOptions<T>()`, `AddTenantDirectory<T>()`, typed client tokens, `platform.css`, in-repo app targets, and a free-offer alert.
