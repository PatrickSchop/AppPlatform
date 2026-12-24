# Step P6: Options validation helper; fail closed on startup

**Depends on:** P5.
**Container plan:** S3.
**Working directory:** `C:\Dev\AppPlatform`.

## Goal

Configuration that gates access must stop the app **at startup** when it is missing or wrong, not
fail later or, worse, pass silently. Management's `Program.cs` shows the anti-pattern: its check on
`registry:trustedTenantId` passes when the key is absent. This step adds one helper, and the
platform's own options use it. The management plan applies it to `RegistryOptions` later.

## Background you need

- **Development detection.** `src/PS.AppPlatform/Hosting/HostingEnvironment.cs` treats the app as
  Development when the configuration value `DEV_ENVIRONMENT` is `development` (case-insensitive).
  Every `local.settings.json` in the repo sets it. Deployed apps do not.
- **`ValidateOnStart()`** registers a check that runs in `IHost.StartAsync()`. An Azure Functions
  isolated worker is a generic host, so this works there.
- **Command-line runs** (`PlatformCommandLine.RunAsync`) build a plain `ServiceProvider`, not a
  host, so `ValidateOnStart` never runs there. Validation happens when `IOptions<T>.Value` is first
  read (it throws `OptionsValidationException`). That is enough: commands read their options before
  doing anything.

## Tasks

### 1. `src/PS.AppPlatform/Hosting/PlatformOptionsExtensions.cs` (new)

```csharp
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace PS.AppPlatform.Hosting;

public static class PlatformEnvironment
{
    /// <summary>Same rule as <see cref="HostingEnvironment"/>: DEV_ENVIRONMENT=development.</summary>
    public static bool IsDevelopment(IConfiguration configuration) =>
        string.Equals(configuration["DEV_ENVIRONMENT"], "development", StringComparison.OrdinalIgnoreCase);
}

public static class PlatformOptionsExtensions
{
    /// <summary>
    /// Binds <typeparamref name="T"/> to <paramref name="sectionName"/> and validates it when the host
    /// starts (and on first use outside a host). <paramref name="validate"/> returns every problem;
    /// an empty result means valid. The second argument says whether the app runs in Development.
    /// </summary>
    public static OptionsBuilder<T> AddValidatedOptions<T>(
        this IServiceCollection services,
        IConfiguration configuration,
        string sectionName,
        Func<T, bool, IEnumerable<string>> validate)
        where T : class
    {
        var isDevelopment = PlatformEnvironment.IsDevelopment(configuration);
        services.AddSingleton<IValidateOptions<T>>(
            new DelegateOptionsValidator<T>(options => validate(options, isDevelopment).ToList(), sectionName));
        return services.AddOptions<T>()
            .Bind(configuration.GetSection(sectionName))
            .ValidateOnStart();
    }

    /// <summary>Reads (and so validates) <typeparamref name="T"/> now; throws OptionsValidationException when invalid.</summary>
    public static T ValidateNow<T>(this IServiceProvider services) where T : class =>
        services.GetRequiredService<IOptions<T>>().Value;
}

internal sealed class DelegateOptionsValidator<T>(Func<T, IReadOnlyList<string>> validate, string sectionName)
    : IValidateOptions<T> where T : class
{
    public ValidateOptionsResult Validate(string? name, T options)
    {
        var failures = validate(options);
        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures.Select(f => $"{sectionName}: {f}"));
    }
}
```

### 2. Tenancy options

In `src/PS.AppPlatform/Tenancy/TenancyServiceBuilder.cs`:

**a)** Replace `services.Configure<TenancyOptions>(configuration.GetSection(TenancyOptions.SectionName));`
with:

```csharp
        services.AddValidatedOptions<TenancyOptions>(configuration, TenancyOptions.SectionName, ValidateTenancy);
```

and add this method to the class:

```csharp
    private static readonly string[] KnownDirectories = ["config", "management", "local"];

    private static IEnumerable<string> ValidateTenancy(TenancyOptions o, bool isDevelopment)
    {
        if (!KnownDirectories.Contains(o.Directory))
            yield return $"directory must be one of {string.Join(", ", KnownDirectories)}, not '{o.Directory}'.";
        if (o.Directory == "config" && !isDevelopment)
            yield return "directory 'config' reads memberships from configuration and is for local development only.";
        if (o.CacheDuration <= TimeSpan.Zero)
            yield return "cacheDuration must be positive.";
        if (string.IsNullOrWhiteSpace(o.TenantHeader))
            yield return "tenantHeader is required.";
    }
```

> **Check before you add the `config` rule.** Search for apps and tests that run `directory=config`
> outside Development: `grep -rn '"directory": "config"\|directory=config\|Directory = "config"' samples apps templates/content tests`.
>
> - `samples/MultiTenantSample` runs locally with `DEV_ENVIRONMENT=development`, which is fine.
> - Tests that build a host with `directory=config` must add `["DEV_ENVIRONMENT"] = "development"`
>   to their in-memory configuration.
> - If a deployed configuration uses `config`, stop and report: that would be a production app
>   reading memberships from its own settings.

**b)** In the `case "management":` branch, replace the manual validation block (from
`// Validate Url and Audience at startup` through the `throw`) and the
`services.Configure<ManagementDirectoryOptions>(...)` line with:

```csharp
                services.AddValidatedOptions<ManagementDirectoryOptions>(
                    configuration, ManagementDirectoryOptions.SectionName, ValidateManagementDirectory);
```

and add:

```csharp
    private static IEnumerable<string> ValidateManagementDirectory(ManagementDirectoryOptions o, bool isDevelopment)
    {
        if (!Uri.TryCreate(o.Url, UriKind.Absolute, out var url))
            yield return "url is required and must be an absolute URL.";
        else if (url.Scheme != Uri.UriSchemeHttps && !isDevelopment)
            yield return "url must use https outside Development.";
        if (string.IsNullOrWhiteSpace(o.Audience))
            yield return "audience is required.";
        if (o.Timeout <= TimeSpan.Zero)
            yield return "timeout must be positive.";
    }
```

**c)** `PlatformCommandLine.RunAsync` registers
`services.Configure<ManagementDirectoryOptions>(...)` for `--register`. Replace that line with:

```csharp
        services.AddValidatedOptions<ManagementDirectoryOptions>(
            configuration, ManagementDirectoryOptions.SectionName, TenancyServiceBuilder.ValidateManagementDirectory);
```

For that, make `ValidateManagementDirectory` `internal static` instead of `private static`.
`RegisterCommand` reads `IOptions<ManagementDirectoryOptions>.Value` before calling the registry, so
an invalid configuration now throws `OptionsValidationException` at that point. Check
`RegisterCommand.RunAsync`: if it does not catch exceptions, `PlatformCommandLine.RunAsync` lets it
escape and the process exits non-zero with the message, which is acceptable. Better: in
`PlatformCommandLine.RunAsync`, add next to `catch (OperationCanceledException)`:

```csharp
        catch (OptionsValidationException ex)
        {
            Console.Error.WriteLine($"Invalid configuration: {string.Join(" ", ex.Failures)}");
            return 1;
        }
```

(`using Microsoft.Extensions.Options;`)

### 3. Authentication: reject the placeholder client id outside Development

In `src/PS.AppPlatform/Auth/PlatformAuthExtensions.cs`, `AddPlatformAuthentication` already throws
for a missing `tenantId`/`clientId` and for `tenantId == clientId`. Add after the
`tenantId == clientId` check:

```csharp
        if (!PlatformEnvironment.IsDevelopment(configuration)
            && Guid.TryParse(entraId.ClientId, out var clientGuid) && clientGuid == Guid.Empty)
        {
            throw new InvalidOperationException(
                "authentication:azureEntraId:clientId is the all-zero placeholder. Set the API registration's " +
                "client id in the app settings (see docs/auth-setup.md), or set DEV_ENVIRONMENT=development for local runs.");
        }
```

(`using PS.AppPlatform.Hosting;`)

This stays an immediate throw, consistent with the checks around it.

**Then run the whole test suite.** Tests that build services with an `authentication` section
holding the zero GUID and no `DEV_ENVIRONMENT` will now throw. For each failing test, add
`["DEV_ENVIRONMENT"] = "development"` to its in-memory configuration. **Do not** change the check.
Also check `samples/*/appsettings.json`, `apps/Management/appsettings.json` and
`templates/content/tinyapp/appsettings.json`:
- they hold the zero GUID;
- their `local.settings.json` sets `DEV_ENVIRONMENT=development`, so `func start` still works;
- deployed apps get real ids from app settings.

The template's `appsettings.deployment.json` is used by the `--migrate` step of the deploy, which
does not call `AddPlatformAuthentication`. Confirm with
`grep -n "AddPlatformAuth" src/PS.AppPlatform/Hosting/PlatformCommandLine.cs`, which must print
nothing.

### 4. Tests: `tests/PS.AppPlatform.Tests/OptionsValidationTests.cs` (new)

Validate through a **started host**, not through resolving a service. This follows the v1 §5
lesson: tests that only asserted construction missed real failures.

```csharp
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Hosting;
using Xunit;

public class OptionsValidationTests
{
    private sealed class Sample { public string? Url { get; set; } }

    private static IHost Build(Dictionary<string, string?> settings, Action<IServiceCollection, IConfiguration> register)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new HostBuilder()
            .ConfigureServices(services => register(services, configuration))
            .Build();
    }
    // ...
}
```

If `HostBuilder` does not resolve, the test project lacks `Microsoft.Extensions.Hosting`:
- add `<PackageReference Include="Microsoft.Extensions.Hosting" />` to
  `tests/PS.AppPlatform.Tests/PS.AppPlatform.Tests.csproj`;
- if it is not yet in `Directory.Packages.props`, add a `PackageVersion` there, using the same
  major version as the other `Microsoft.Extensions.*` packages already in that file (run
  `grep -n "Microsoft.Extensions" Directory.Packages.props` to see them).

Cases:

1. `AddValidatedOptions<Sample>(config, "sample", (o, dev) => o.Url is null ? ["url is required."] : [])`
   with no `sample:url` → `await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync())`,
   and the message contains `sample: url is required.`.
2. The same with `sample:url = "x"` → `StartAsync` succeeds (then `StopAsync`).
3. `isDevelopment` is `true` when `DEV_ENVIRONMENT=development` and `false` otherwise (capture it
   in the delegate).
4. `ValidateNow<Sample>()` on a plain `ServiceCollection().BuildServiceProvider()` throws for the
   invalid case.
5. Tenancy, through the real `AddPlatformTenancy`. See how
   `tests/PS.AppPlatform.Tests/TenancyContractTests.cs` sets up `PlatformAssemblies` and a manifest,
   and reuse that setup.
   - `tenancy:directory = "nonsense"` → `StartAsync` throws, and the message names `directory`.
   - `tenancy:directory = "management"` with no `tenancy:management:url` → throws, message names
     `url`.
   - `tenancy:management:url = "http://x"` without Development → throws (`https`); with
     `DEV_ENVIRONMENT=development` it does not.
   - `tenancy:directory = "config"` without Development → throws.
6. Authentication: `AddPlatformAuthentication` with `tenantId=common`, `clientId=00000000-0000-0000-0000-000000000000`
   - without Development → `Assert.Throws<InvalidOperationException>` and the message contains
     `placeholder`;
   - with `DEV_ENVIRONMENT=development` → no throw.

Existing tests that asserted the **old immediate throw** for a missing management URL
(`grep -rn "tenancy:management:url and tenancy:management:audience are required" tests`) must now
assert the failure at `StartAsync` instead. Rewrite them; do not delete them.

### 5. Docs

- `docs/multi-tenancy.md`, operator runbook: one paragraph saying that tenancy settings are
  validated when the app starts. Name the rules (directory values, `config` is Development-only,
  management `url` https and `audience` required).
- `docs/auth-setup.md`: add one line that the zero-GUID placeholder is rejected outside Development.
- `docs/creating-an-app.md`: a short section "Validating your own settings" showing
  `services.AddValidatedOptions<MyOptions>(configuration, "mySection", (o, dev) => ...)`.

## Verify

```bash
cd /c/Dev/AppPlatform
dotnet build AppPlatform.slnx -c Release
dotnet test AppPlatform.slnx -c Release --no-build
grep -n "are required when tenancy:directory is 'management'" src/PS.AppPlatform/Tenancy/TenancyServiceBuilder.cs   # prints nothing
```

**Expected:** 0 warnings; all tests pass (Management.Tests included); the grep prints nothing.

**Run check.** Start SampleApp locally (`func start` in `samples/SampleApp`, with Azurite running)
to prove Development still starts. Then set `DEV_ENVIRONMENT` to `production` in a **temporary**
copy of the environment (`DEV_ENVIRONMENT=production func start`) and confirm that the host refuses
to start with the placeholder message. Note both results in the progress file. If `func` or Azurite
is not available, record that the run check was skipped.

## Done when

- [ ] `AddValidatedOptions<T>` and `ValidateNow<T>` exist, and their behaviour through a started host is tested.
- [ ] Tenancy and management-directory options are validated on start; command-line runs report invalid configuration with exit code 1.
- [ ] The placeholder client id is rejected outside Development.
- [ ] Docs updated.

## Commit

```
P6: AddValidatedOptions helper; tenancy and auth configuration validated on start (fail closed)
```
