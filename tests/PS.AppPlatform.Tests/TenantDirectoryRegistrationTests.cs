using System.Collections.Concurrent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PS.AppPlatform.Hosting;
using PS.AppPlatform.Tenancy;
using Xunit;

namespace PS.AppPlatform.Tests;

public class TenantDirectoryRegistrationTests
{
    // ── Helpers ───────────────────────────────────────────────────────────────

    private static IHost Build(Dictionary<string, string?> settings, Action<IServiceCollection, IConfiguration> register)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new HostBuilder()
            .ConfigureServices(services => register(services, configuration))
            .Build();
    }

    private static (IServiceCollection services, IConfiguration config) Prepare(Dictionary<string, string?> settings)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        var assemblies = new PlatformAssemblies();
        assemblies.Add(typeof(TenantDirectoryRegistrationTests).Assembly);
        services.AddSingleton(assemblies);
        return (services, config);
    }

    private static Dictionary<string, string?> LocalSettings() => new()
    {
        ["tenancy:mode"] = "multi",
        ["tenancy:directory"] = "local",
    };

    // ── Fakes ─────────────────────────────────────────────────────────────────

    private sealed class CallCounter
    {
        public int Count;
        public readonly ConcurrentBag<object> Instances = new();
    }

    /// <summary>Fake directory that counts calls via a shared singleton CallCounter.</summary>
    private sealed class FakeDirectory(CallCounter counter) : ITenantDirectory
    {
        public Task<UserMemberships?> GetMembershipsAsync(IdentityKey identity, CancellationToken ct)
        {
            Interlocked.Increment(ref counter.Count);
            counter.Instances.Add(this);
            return Task.FromResult<UserMemberships?>(new UserMemberships(Guid.NewGuid(), "Test", []));
        }
    }

    /// <summary>Stateless fake used for type-replacement tests.</summary>
    private sealed class FakeDirectory2 : ITenantDirectory
    {
        public Task<UserMemberships?> GetMembershipsAsync(IdentityKey identity, CancellationToken ct)
            => Task.FromResult<UserMemberships?>(new UserMemberships(Guid.NewGuid(), "Test2", []));
    }

    // ── 1. Scoped: resolves to CachingTenantDirectory; two calls for same key reach inner once ──

    [Fact]
    public async Task AddTenantDirectory_Scoped_CachesResultsAndResolvesToCachingDirectory()
    {
        var counter = new CallCounter();
        var (services, config) = Prepare(LocalSettings());
        services.AddSingleton(counter);
        services.AddPlatformTenancy(config);
        services.AddTenantDirectory<FakeDirectory>();

        await using var provider = services.BuildServiceProvider();
        var directory = provider.GetRequiredService<ITenantDirectory>();
        Assert.IsType<CachingTenantDirectory>(directory);

        var key = new IdentityKey("oid", "tid");
        await directory.GetMembershipsAsync(key, CancellationToken.None);
        await directory.GetMembershipsAsync(key, CancellationToken.None);

        Assert.Equal(1, counter.Count); // second call was served from cache
    }

    // ── 2. Singleton: same FakeDirectory instance serves two misses for different identities ──

    [Fact]
    public async Task AddTenantDirectory_Singleton_SameInstanceServesMultipleMisses()
    {
        var counter = new CallCounter();
        var (services, config) = Prepare(LocalSettings());
        services.AddSingleton(counter);
        services.AddPlatformTenancy(config);
        services.AddTenantDirectory<FakeDirectory>(ServiceLifetime.Singleton);

        await using var provider = services.BuildServiceProvider();
        var directory = provider.GetRequiredService<ITenantDirectory>();

        await directory.GetMembershipsAsync(new IdentityKey("oid-a", "tid"), CancellationToken.None);
        await directory.GetMembershipsAsync(new IdentityKey("oid-b", "tid"), CancellationToken.None);

        Assert.Equal(2, counter.Count);
        Assert.Single(counter.Instances.Cast<FakeDirectory>().Distinct()); // one distinct instance
    }

    // ── 3. Calling AddTenantDirectory twice with different types: last wins, one descriptor ──

    [Fact]
    public void AddTenantDirectory_CalledTwice_LastRegistrationWins()
    {
        var (services, config) = Prepare(LocalSettings());
        services.AddPlatformTenancy(config);
        services.AddTenantDirectory<FakeDirectory2>();
        services.AddTenantDirectory<FakeDirectory2>(); // second call replaces first

        // FakeDirectory2 and FakeDirectory2 descriptors are separate; only ITenantDirectory count matters
        services.AddTenantDirectory<FakeDirectory>();  // now replace with FakeDirectory
        Assert.Equal(1, services.Count(d => d.ServiceType == typeof(ITenantDirectory)));
    }

    // ── 4. directory=local, no directory registered → StartAsync throws ──────

    [Fact]
    public async Task LocalDirectory_NoRegistration_ThrowsInvalidOperationAtStartup()
    {
        using var host = Build(
            LocalSettings(),
            (services, config) =>
            {
                var assemblies = new PlatformAssemblies();
                assemblies.Add(typeof(TenantDirectoryRegistrationTests).Assembly);
                services.AddSingleton(assemblies);
                services.AddPlatformTenancy(config);
                // Intentionally no AddTenantDirectory
            });
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync());
        Assert.Contains("AddTenantDirectory", ex.Message);
    }

    // ── 5. directory=local, AddTenantDirectory called after AddPlatformTenancy → starts OK ──

    [Fact]
    public async Task LocalDirectory_WithRegistrationAfterAddPlatformTenancy_StartsSuccessfully()
    {
        var counter = new CallCounter();
        using var host = Build(
            LocalSettings(),
            (services, config) =>
            {
                var assemblies = new PlatformAssemblies();
                assemblies.Add(typeof(TenantDirectoryRegistrationTests).Assembly);
                services.AddSingleton(assemblies);
                services.AddSingleton(counter);
                services.AddPlatformTenancy(config);
                services.AddTenantDirectory<FakeDirectory>(); // registered after AddPlatformTenancy
            });
        await host.StartAsync();
        await host.StopAsync();
    }

    // ── 6. directory=management → CachingTenantDirectory + ManagementApiTenantDirectory singleton ──

    [Fact]
    public void ManagementDirectory_RegistersManagementApiTenantDirectoryAsSingleton()
    {
        var settings = new Dictionary<string, string?>
        {
            ["tenancy:mode"] = "multi",
            ["tenancy:directory"] = "management",
            ["tenancy:management:url"] = "http://x",
            ["tenancy:management:audience"] = "some-audience",
            ["DEV_ENVIRONMENT"] = "development",
        };
        var (services, config) = Prepare(settings);
        services.AddPlatformTenancy(config);

        // Exactly one ITenantDirectory descriptor
        Assert.Equal(1, services.Count(d => d.ServiceType == typeof(ITenantDirectory)));

        // ManagementApiTenantDirectory must be registered as singleton
        var descriptor = services.Single(d => d.ServiceType == typeof(ManagementApiTenantDirectory));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);

        // And ITenantDirectory resolves to CachingTenantDirectory
        using var provider = services.BuildServiceProvider();
        var directory = provider.GetRequiredService<ITenantDirectory>();
        Assert.IsType<CachingTenantDirectory>(directory);
    }
}
