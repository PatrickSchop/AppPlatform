using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Auth;
using PS.AppPlatform.Hosting;
using PS.AppPlatform.Tenancy;
using Xunit;

namespace PS.AppPlatform.Tests;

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

    // ── 1. Invalid config → StartAsync throws ────────────────────────────────

    [Fact]
    public async Task AddValidatedOptions_InvalidConfig_ThrowsAtStartAsync()
    {
        using var host = Build(
            new Dictionary<string, string?>(),
            (services, config) => services.AddValidatedOptions<Sample>(config, "sample",
                (o, _) => o.Url is null ? ["url is required."] : []));
        var ex = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
        Assert.Contains("sample: url is required.", ex.Message);
    }

    // ── 2. Valid config → StartAsync succeeds ────────────────────────────────

    [Fact]
    public async Task AddValidatedOptions_ValidConfig_StartsSuccessfully()
    {
        using var host = Build(
            new Dictionary<string, string?> { ["sample:url"] = "x" },
            (services, config) => services.AddValidatedOptions<Sample>(config, "sample",
                (o, _) => o.Url is null ? ["url is required."] : []));
        await host.StartAsync();
        await host.StopAsync();
    }

    // ── 3. isDevelopment flag ────────────────────────────────────────────────

    [Fact]
    public void IsDevelopment_IsTrue_WhenDevEnvironmentIsSet()
    {
        bool? captured = null;
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DEV_ENVIRONMENT"] = "development",
                ["sample:url"] = "x",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddValidatedOptions<Sample>(config, "sample", (_, dev) =>
        {
            captured = dev;
            return [];
        });
        // Trigger validation by reading the value
        _ = services.BuildServiceProvider().GetRequiredService<IOptions<Sample>>().Value;
        Assert.True(captured);
    }

    [Fact]
    public void IsDevelopment_IsFalse_WhenDevEnvironmentNotSet()
    {
        bool? captured = null;
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["sample:url"] = "x" })
            .Build();
        var services = new ServiceCollection();
        services.AddValidatedOptions<Sample>(config, "sample", (_, dev) =>
        {
            captured = dev;
            return [];
        });
        _ = services.BuildServiceProvider().GetRequiredService<IOptions<Sample>>().Value;
        Assert.False(captured);
    }

    // ── 4. ValidateNow – throws on plain ServiceProvider ─────────────────────

    [Fact]
    public void ValidateNow_ThrowsForInvalidOptions()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
        var services = new ServiceCollection();
        services.AddValidatedOptions<Sample>(config, "sample",
            (o, _) => o.Url is null ? ["url is required."] : []);
        var sp = services.BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() => sp.ValidateNow<Sample>());
    }

    // ── 5. Tenancy (through AddPlatformTenancy) ───────────────────────────────

    private static Dictionary<string, string?> MultiTenancyBase() => new()
    {
        ["tenancy:mode"] = "multi",
    };

    private static void RegisterTenancy(IServiceCollection services, IConfiguration config)
    {
        var assemblies = new PlatformAssemblies();
        assemblies.Add(typeof(OptionsValidationTests).Assembly);
        services.AddSingleton(assemblies);
        services.AddPlatformTenancy(config);
    }

    [Fact]
    public async Task Tenancy_UnknownDirectory_ThrowsAtStartup_WithDirectoryMessage()
    {
        var settings = MultiTenancyBase();
        settings["tenancy:directory"] = "nonsense";
        using var host = Build(settings, RegisterTenancy);
        var ex = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
        Assert.Contains("directory", ex.Message);
    }

    [Fact]
    public async Task Tenancy_ManagementDirectory_NoUrl_ThrowsAtStartup_WithUrlMessage()
    {
        var settings = MultiTenancyBase();
        settings["tenancy:directory"] = "management";
        using var host = Build(settings, RegisterTenancy);
        var ex = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
        Assert.Contains("url", ex.Message);
    }

    [Fact]
    public async Task Tenancy_ManagementDirectory_HttpUrl_OutsideDev_ThrowsHttps()
    {
        var settings = MultiTenancyBase();
        settings["tenancy:directory"] = "management";
        settings["tenancy:management:url"] = "http://x";
        settings["tenancy:management:audience"] = "some-audience";
        using var host = Build(settings, RegisterTenancy);
        var ex = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
        Assert.Contains("https", ex.Message);
    }

    [Fact]
    public async Task Tenancy_ManagementDirectory_HttpUrl_InDev_StartsSuccessfully()
    {
        var settings = MultiTenancyBase();
        settings["tenancy:directory"] = "management";
        settings["tenancy:management:url"] = "http://x";
        settings["tenancy:management:audience"] = "some-audience";
        settings["DEV_ENVIRONMENT"] = "development";
        using var host = Build(settings, RegisterTenancy);
        await host.StartAsync();
        await host.StopAsync();
    }

    [Fact]
    public async Task Tenancy_ConfigDirectory_OutsideDev_Throws()
    {
        var settings = MultiTenancyBase();
        settings["tenancy:directory"] = "config";
        using var host = Build(settings, RegisterTenancy);
        var ex = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
        Assert.Contains("directory", ex.Message);
    }

    // ── 6. Authentication – zero-GUID placeholder ─────────────────────────────

    [Fact]
    public void Auth_ZeroGuidClientId_OutsideDev_ThrowsWithPlaceholderMessage()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["authentication:azureEntraId:tenantId"] = "common",
            ["authentication:azureEntraId:clientId"] = "00000000-0000-0000-0000-000000000000",
        }).Build();
        var ex = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddPlatformAuthentication(config));
        Assert.Contains("placeholder", ex.Message);
    }

    [Fact]
    public void Auth_ZeroGuidClientId_InDev_DoesNotThrow()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["authentication:azureEntraId:tenantId"] = "common",
            ["authentication:azureEntraId:clientId"] = "00000000-0000-0000-0000-000000000000",
            ["DEV_ENVIRONMENT"] = "development",
        }).Build();
        // Should not throw
        new ServiceCollection().AddPlatformAuthentication(config);
    }
}
