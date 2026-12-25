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
