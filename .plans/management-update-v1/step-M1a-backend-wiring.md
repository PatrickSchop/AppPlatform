# Step M1a: Backend wiring on platform helpers

**Depends on:** nothing.
**Container plan:** M1 (first two bullets), M-S1.
**Approval needed:** no (the push deploys; the deployed settings were checked on 2026-12-25 and satisfy
the new validation: a GUID tenant, one GUID deployer, an absolute https URL).

## Goal

`Program.cs` registers everything by hand, and its check of the registry settings only fires when the
key is present and empty. After this step the app uses the platform helpers, and it refuses to start
outside Development when a registry setting is missing or wrong.

## Files

| File | Change |
|---|---|
| `apps/Management/ManagementServiceBuilder.cs` | new |
| `apps/Management/Registry/RegistryOptions.cs` | new: the class moves here and gets a validator |
| `apps/Management/Registry/RegistryCallers.cs` | remove the `RegistryOptions` class |
| `apps/Management/Program.cs` | use the helpers |
| `apps/Management/Management.csproj` | shared shim import |
| `tests/Management.Tests/RegistryOptionsTests.cs` | new |
| `tests/Management.Tests/HostStartTests.cs` | new |

## Tasks

### 0. Record the current function list

```bash
dotnet build apps/Management/Management.csproj -c Release
node -e "const a=JSON.parse(require('fs').readFileSync('apps/Management/bin/Release/net9.0/functions.metadata','utf8'));console.log(a.map(f=>f.name+' '+f.entryPoint).sort().join('\n'))" > /tmp/functions-before.txt
wc -l /tmp/functions-before.txt   # 38 functions (wc may print 38; the last line ends with a newline)
```

### 1. `apps/Management/Registry/RegistryOptions.cs` (new)

Remove the class `RegistryOptions` from `RegistryCallers.cs` and create:

```csharp
namespace PS.Management.Registry;

public sealed class RegistryOptions
{
    public const string SectionName = "registry";

    /// <summary>The Entra tenant whose principals may register apps and look up memberships.</summary>
    public string TrustedTenantId { get; set; } = "";

    /// <summary>Object ids of the principals that may register apps.</summary>
    public string[] TrustedDeployers { get; set; } = [];

    /// <summary>Public address of this app; invitation links start with it.</summary>
    public string PublicBaseUrl { get; set; } = "";

    public int InvitationLifetimeMinutes { get; set; } = 10080; // 7 days

    /// <summary>
    /// Every problem with the settings; none in Development, where the registry API and the
    /// invitation links are optional. Ids must have the plain GUID form, because callers are compared
    /// with the text of the token claims.
    /// </summary>
    public static IEnumerable<string> Validate(RegistryOptions o, bool isDevelopment)
    {
        if (isDevelopment)
            yield break;

        if (!IsId(o.TrustedTenantId))
            yield return "trustedTenantId is required and must be a GUID.";
        if (o.TrustedDeployers.Length == 0 || !o.TrustedDeployers.All(IsId))
            yield return "trustedDeployers needs at least one value, and every value must be a GUID.";
        if (!Uri.TryCreate(o.PublicBaseUrl, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
            yield return "publicBaseUrl is required and must be an absolute https URL.";
        if (o.InvitationLifetimeMinutes is < 60 or > 43_200)
            yield return "invitationLifetimeMinutes must be between 60 and 43200 (30 days).";
    }

    private static bool IsId(string value) => Guid.TryParseExact(value, "D", out _);
}
```

### 2. `apps/Management/ManagementServiceBuilder.cs` (new)

The platform finds it by reflection, like `templates/content/tinyapp/AppServiceBuilder.cs`.

```csharp
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PS.AppPlatform.Hosting;
using PS.Management.Api;
using PS.Management.Registry;

namespace PS.Management;

/// <summary>Services of the running app. The command pipeline uses ManagementCommands instead.</summary>
public sealed class ManagementServiceBuilder : ServiceBuilder
{
    public override void BuildServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddValidatedOptions<RegistryOptions>(
            configuration, RegistryOptions.SectionName, RegistryOptions.Validate);

        services.AddScoped<MembershipQuery>();
        services.AddScoped<RegistryService>();
        services.AddScoped<RegistryEndpoints>();
        services.AddScoped<AdminEndpoints>();
        services.AddScoped<InvitationEndpoints>();
    }
}
```

### 3. `apps/Management/Program.cs`

Replace the whole file with:

```csharp
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PS.AppPlatform.Data;
using PS.AppPlatform.Hosting;
using PS.AppPlatform.Tenancy;
using PS.Management.Registry;

namespace PS.Management;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (PlatformCommandLine.IsCommandRun(args))
            return await PlatformCommandLine.RunAsync<RegistryDbContext>(args, configureServices: ManagementCommands.Register);

        var builder = FunctionsApplication.CreateBuilder(args);

        builder.Configuration.AddPlatformConfiguration(typeof(Program).Assembly);

        ConfigureServices(builder.Services, builder.Configuration, new PlatformAssemblies());

        builder.ConfigureFunctionsWebApplication().UsePlatform();

        await builder.Build().RunAsync();
        return 0;
    }

    /// <summary>All service registrations of the running app. Separate from Main so a test can start them.</summary>
    public static void ConfigureServices(
        IServiceCollection services, IConfiguration configuration, PlatformAssemblies assemblies)
    {
        // AddPlatform discovers ManagementServiceBuilder.
        services.AddPlatform(configuration, assemblies);
        services.AddPlatformData<RegistryDbContext>(configuration);
        services.AddPlatformTenancy(configuration);
        services.AddTenantDirectory<LocalRegistryTenantDirectory>();
    }
}
```

`AddPlatform` registers `assemblies` itself, so the separate `AddSingleton(assemblies)` is gone.

### 4. `apps/Management/Management.csproj`

Delete the comment that starts with `ProjectReference does not flow build/*.targets` and the
`<ItemGroup>` below it with the two `<Compile Include="..\..\src\PS.AppPlatform.Functions\endpoints...`
lines. Before `</Project>` add (same as `samples/MultiTenantSample/MultiTenantSample.csproj`):

```xml
  <Import Project="..\..\build\InRepoApp.targets" />

```

`<PlatformTenancy>true</PlatformTenancy>` stays: it now switches the tenancy shims on.

### 5. `apps/Management/ManagementCommands.cs`

No change. The command pipeline does not discover `ServiceBuilder` classes, so its registrations are
not duplicates.

### 6. Tests

`tests/Management.Tests/RegistryOptionsTests.cs`:

```csharp
using PS.Management.Registry;
using Xunit;

namespace PS.Management.Tests;

public class RegistryOptionsTests
{
    private static RegistryOptions Valid() => new()
    {
        TrustedTenantId = "11111111-1111-1111-1111-111111111111",
        TrustedDeployers = ["22222222-2222-2222-2222-222222222222"],
        PublicBaseUrl = "https://example.test",
    };

    [Fact]
    public void ValidSettings_HaveNoProblems() =>
        Assert.Empty(RegistryOptions.Validate(Valid(), isDevelopment: false));

    [Fact]
    public void Development_AcceptsEmptySettings() =>
        Assert.Empty(RegistryOptions.Validate(new RegistryOptions(), isDevelopment: true));

    [Fact]
    public void EmptySettings_ReportEveryProblem() =>
        Assert.Equal(3, RegistryOptions.Validate(new RegistryOptions(), isDevelopment: false).Count());

    [Theory]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("{11111111-1111-1111-1111-111111111111}")]
    public void TrustedTenantId_MustBeAPlainGuid(string value)
    {
        var o = Valid();
        o.TrustedTenantId = value;
        Assert.Contains("trustedTenantId", Assert.Single(RegistryOptions.Validate(o, false)));
    }

    [Fact]
    public void TrustedDeployers_MustAllBeGuids()
    {
        var o = Valid();
        o.TrustedDeployers = ["22222222-2222-2222-2222-222222222222", ""];
        Assert.Contains("trustedDeployers", Assert.Single(RegistryOptions.Validate(o, false)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/invite")]
    [InlineData("http://example.test")]
    public void PublicBaseUrl_MustBeAbsoluteHttps(string value)
    {
        var o = Valid();
        o.PublicBaseUrl = value;
        Assert.Contains("publicBaseUrl", Assert.Single(RegistryOptions.Validate(o, false)));
    }

    [Theory]
    [InlineData(59, false)]
    [InlineData(60, true)]
    [InlineData(43_200, true)]
    [InlineData(43_201, false)]
    public void InvitationLifetime_HasLimits(int minutes, bool valid)
    {
        var o = Valid();
        o.InvitationLifetimeMinutes = minutes;
        Assert.Equal(valid, !RegistryOptions.Validate(o, false).Any());
    }
}
```

`tests/Management.Tests/HostStartTests.cs` starts the real registrations of `Program`:

```csharp
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Hosting;
using PS.AppPlatform.Tenancy;
using Xunit;

namespace PS.Management.Tests;

public class HostStartTests
{
    private static Dictionary<string, string?> Settings() => new()
    {
        ["authentication:azureEntraId:tenantId"] = "common",
        ["authentication:azureEntraId:clientId"] = "33333333-3333-3333-3333-333333333333",
        ["authentication:requiredRole"] = "admin",
        ["database:connectionString"] = "Server=localhost;Database=x",
        ["tenancy:mode"] = "Single",
        ["tenancy:directory"] = "local",
        ["registry:trustedTenantId"] = "11111111-1111-1111-1111-111111111111",
        ["registry:trustedDeployers:0"] = "22222222-2222-2222-2222-222222222222",
        ["registry:publicBaseUrl"] = "https://example.test",
    };

    private static IHost Build(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton<IConfiguration>(configuration);
                Program.ConfigureServices(
                    services, configuration, new PlatformAssemblies().Add(typeof(Program).Assembly));
            })
            .Build();
    }

    [Fact]
    public async Task ValidSettings_Start()
    {
        using var host = Build(Settings());
        await host.StartAsync();
        await host.StopAsync();
    }

    [Theory]
    [InlineData("registry:trustedTenantId", "trustedTenantId")]
    [InlineData("registry:trustedDeployers:0", "trustedDeployers")]
    [InlineData("registry:publicBaseUrl", "publicBaseUrl")]
    public async Task MissingRegistrySetting_StopsTheStart(string key, string named)
    {
        var settings = Settings();
        settings.Remove(key);
        using var host = Build(settings);

        var ex = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
        Assert.Contains(named, ex.Message);
    }

    [Fact]
    public async Task Development_StartsWithoutRegistrySettings()
    {
        var settings = Settings();
        foreach (var key in settings.Keys.Where(k => k.StartsWith("registry:")).ToList()) settings.Remove(key);
        settings["DEV_ENVIRONMENT"] = "development";
        using var host = Build(settings);
        await host.StartAsync();
        await host.StopAsync();
    }

    [Fact]
    public void TenantDirectory_IsTheCachingWrapper()
    {
        using var host = Build(Settings());
        Assert.IsType<CachingTenantDirectory>(host.Services.GetRequiredService<ITenantDirectory>());
    }
}
```

If `Program` is ambiguous in the test project, write `PS.Management.Program`. If the host needs another
setting to start, add it to `Settings()` with a made-up value and mention it in the report.

## Verify

Run the ".NET" block of the README, then:

```bash
node -e "const a=JSON.parse(require('fs').readFileSync('apps/Management/bin/Release/net9.0/functions.metadata','utf8'));console.log(a.map(f=>f.name+' '+f.entryPoint).sort().join('\n'))" > /tmp/functions-after.txt
diff /tmp/functions-before.txt /tmp/functions-after.txt && echo SAME          # prints SAME
grep -n "CachingTenantDirectory\|TrustedTenantId" apps/Management/Program.cs  # prints nothing
```

**Expected:** 0 warnings; all existing tests pass; new tests in `RegistryOptionsTests` and
`HostStartTests` pass; the function list is the same.

## Done when

- [ ] A missing registry setting outside Development stops the start, and the message names it.
- [ ] `Program.cs` has no hand-built `CachingTenantDirectory` and no inline settings check.
- [ ] `functions.metadata` lists the same 38 functions as before (put the diff result in the report).

## Commit

```
M1a: Management uses the platform's wiring helpers; registry settings are validated at start
```
