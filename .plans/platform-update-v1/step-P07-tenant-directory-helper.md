# Step P7: `AddTenantDirectory<T>()` and a startup check for `directory=local`

**Depends on:** P6.
**Container plan:** B5.
**Working directory:** `C:\Dev\AppPlatform`.

## Goal

An app with `tenancy:directory=local` brings its own `ITenantDirectory` (Management's
`LocalRegistryTenantDirectory` queries its own database). Today it must also wrap that directory in
`CachingTenantDirectory` by hand. `apps/Management/Program.cs:36-42` copies the five lines from the
`management` branch of `TenancyServiceBuilder`. The `local` sentinel's error message tells apps to do
it differently again (`AddScoped<ITenantDirectory, …>`, with no caching at all).

This step adds one call that registers the directory **and** the cache, uses it for the built-in
`management` directory, and turns a forgotten registration into a startup error.

**Lifetimes:**
- `CachingTenantDirectory` is a singleton, since it holds the cache.
- It resolves the inner directory from a fresh DI scope on every miss (constructor
  `CachingTenantDirectory(IServiceScopeFactory, IOptions<TenancyOptions>, ILogger, Type)`).
- The inner directory may be scoped (it uses a `DbContext`, as Management's does) or a singleton.
  `ManagementApiTenantDirectory` **must** stay a singleton, because it caches its access token in a
  field. Hence the lifetime parameter.

## Tasks

### 1. Add the helper to `src/PS.AppPlatform/Tenancy/TenancyServiceBuilder.cs`

Add this public method to the `TenancyServiceBuilder` class:

```csharp
    /// <summary>
    /// Registers <typeparamref name="TDirectory"/> as the source of memberships, behind the platform's
    /// cache (CachingTenantDirectory: tenancy:cacheDuration, stale-if-error, concurrent miss coalescing).
    /// Use it for tenancy:directory = "local", after AddPlatformTenancy. Scoped suits a directory that
    /// uses a DbContext; use Singleton for one that keeps state such as a token.
    /// </summary>
    public static IServiceCollection AddTenantDirectory<TDirectory>(
        this IServiceCollection services,
        ServiceLifetime directoryLifetime = ServiceLifetime.Scoped)
        where TDirectory : class, ITenantDirectory
    {
        services.Add(new ServiceDescriptor(typeof(TDirectory), typeof(TDirectory), directoryLifetime));
        services.Replace(ServiceDescriptor.Singleton<ITenantDirectory>(sp =>
            new CachingTenantDirectory(
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredService<IOptions<TenancyOptions>>(),
                sp.GetRequiredService<ILogger<CachingTenantDirectory>>(),
                typeof(TDirectory))));
        return services;
    }
```

`Replace` (from `Microsoft.Extensions.DependencyInjection.Extensions`, already imported) makes a
second call win instead of registering two directories.

### 2. Use it in the `management` branch

Replace these lines in `case "management":`:

```csharp
                services.AddSingleton<ManagementApiTenantDirectory>();
                services.AddSingleton<ITenantDirectory>(sp =>
                    new CachingTenantDirectory(
                        sp.GetRequiredService<IServiceScopeFactory>(),
                        sp.GetRequiredService<IOptions<TenancyOptions>>(),
                        sp.GetRequiredService<ILogger<CachingTenantDirectory>>(),
                        typeof(ManagementApiTenantDirectory)));
```

with:

```csharp
                // Singleton: it caches its access token for the management API.
                services.AddTenantDirectory<ManagementApiTenantDirectory>(ServiceLifetime.Singleton);
```

Keep `services.AddHttpClient("ps-registry");` and the options registration from P6.

### 3. Replace the `local` sentinel with a startup check

Replace the whole `case "local":` body (the `TryAdd` of a throwing factory) with:

```csharp
            case "local":
                // The app registers its own directory with services.AddTenantDirectory<T>() after
                // this call. The check runs at host start, so the order of the calls does not matter.
                services.AddHostedService<TenantDirectoryRegistrationCheck>();
                break;
```

Create `src/PS.AppPlatform/Tenancy/TenantDirectoryRegistrationCheck.cs`:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace PS.AppPlatform.Tenancy;

/// <summary>Fails host start when tenancy:directory is "local" but the app registered no ITenantDirectory.</summary>
internal sealed class TenantDirectoryRegistrationCheck(IServiceProvider services) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        if (scope.ServiceProvider.GetService<ITenantDirectory>() is null)
        {
            throw new InvalidOperationException(
                "tenancy:directory is 'local' but no ITenantDirectory was registered. Call " +
                "services.AddTenantDirectory<YourDirectory>() after AddPlatformTenancy (see docs/multi-tenancy.md).");
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
```

If `Microsoft.Extensions.Hosting.Abstractions` (`IHostedService`) does not resolve in
`PS.AppPlatform`, it comes in through `Microsoft.Azure.Functions.Worker`. Check with a build first,
and only then add a package reference.

**Management keeps working unchanged.** It registers `ITenantDirectory` itself, as a singleton
factory, so the check passes. Its move to `AddTenantDirectory` happens in the management plan.

### 4. Tests: `tests/PS.AppPlatform.Tests/TenantDirectoryRegistrationTests.cs` (new)

Reuse the manifest and `PlatformAssemblies` setup from `TenancyContractTests.cs` or
`TenantResolutionTests.cs`, and the `HostBuilder` pattern from P6's `OptionsValidationTests`. Add
`DEV_ENVIRONMENT=development` where a test needs the `config` directory.

1. `AddTenantDirectory<FakeDirectory>()`:
   - `ITenantDirectory` resolves to `CachingTenantDirectory`;
   - two `GetMembershipsAsync` calls for the same `IdentityKey` reach `FakeDirectory` once. Count
     calls in a static or singleton counter, because a scoped directory is a new instance per miss.
2. `AddTenantDirectory<FakeDirectory>(ServiceLifetime.Singleton)`: the same `FakeDirectory` instance
   serves two misses for **different** identities (assert the instance identity through a recorded
   reference).
3. Calling `AddTenantDirectory` twice with different types registers one `ITenantDirectory`, the
   last one: `services.Count(d => d.ServiceType == typeof(ITenantDirectory)) == 1`.
4. `directory=local` with no directory registered: `await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync())`,
   and the message contains `AddTenantDirectory`.
5. `directory=local` with `AddTenantDirectory<FakeDirectory>()` registered **after**
   `AddPlatformTenancy`: `StartAsync` succeeds.
6. `directory=management` with valid options: `ITenantDirectory` is a `CachingTenantDirectory`, and
   `ManagementApiTenantDirectory` is registered as a singleton (inspect the `ServiceDescriptor`).

`FakeDirectory` returns a fixed `UserMemberships`. Look at the record's constructor in
`src/PS.AppPlatform/Tenancy/ITenantDirectory.cs`.

Existing tests that asserted the old sentinel message
(`grep -rn "directory is 'local' but no ITenantDirectory" tests`) must assert the new start-time
failure. Rewrite them; do not delete them.

### 5. Docs

`docs/multi-tenancy.md`: in the section on directories, document `AddTenantDirectory<T>()`:

- when to use it (`directory=local`);
- that it adds the cache (`tenancy:cacheDuration`, default 5 minutes);
- the lifetime parameter, with the rule from this step's background;
- that a missing registration fails at start.

## Verify

```bash
cd /c/Dev/AppPlatform
dotnet build AppPlatform.slnx -c Release
dotnet test AppPlatform.slnx -c Release --no-build
grep -n "new CachingTenantDirectory" src/PS.AppPlatform/Tenancy/TenancyServiceBuilder.cs   # exactly one line (inside AddTenantDirectory)
```

**Expected:** 0 warnings; all tests pass, including `Management.Tests` (Management unchanged); the
grep prints one line.

## Done when

- [ ] `AddTenantDirectory<T>(lifetime)` exists and is used by the `management` branch.
- [ ] `directory=local` without a directory fails at host start with a message naming `AddTenantDirectory`.
- [ ] Tests cover caching, both lifetimes, replacement and the startup check.
- [ ] `docs/multi-tenancy.md` documents it.

## Commit

```
P7: AddTenantDirectory<T>() with built-in caching; startup check for tenancy:directory=local
```
