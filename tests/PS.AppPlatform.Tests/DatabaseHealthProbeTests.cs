using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using PS.AppPlatform.Data;
using PS.AppPlatform.Endpoints;
using Xunit;

namespace PS.AppPlatform.Tests;

public class DatabaseHealthProbeTests
{
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task GetStatusAsync_returns_ok_and_caches_result()
    {
        var time = new ManualTime();
        var migrator = Substitute.For<IDatabaseMigrator>();
        migrator.CanConnectAsync(Arg.Any<CancellationToken>()).Returns(true);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(migrator);
        var sp = services.BuildServiceProvider();

        var logger = sp.GetRequiredService<ILogger<DatabaseHealthProbe>>();
        var probe = new DatabaseHealthProbe(
            sp.GetRequiredService<IServiceScopeFactory>(),
            logger,
            time);

        var result1 = await probe.GetStatusAsync();
        var result2 = await probe.GetStatusAsync();

        Assert.Equal("ok", result1);
        Assert.Equal("ok", result2);
        await migrator.Received(1).CanConnectAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetStatusAsync_expires_ok_cache_after_30_seconds()
    {
        var time = new ManualTime();
        var migrator = Substitute.For<IDatabaseMigrator>();
        migrator.CanConnectAsync(Arg.Any<CancellationToken>()).Returns(true);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(migrator);
        var sp = services.BuildServiceProvider();

        var logger = sp.GetRequiredService<ILogger<DatabaseHealthProbe>>();
        var probe = new DatabaseHealthProbe(
            sp.GetRequiredService<IServiceScopeFactory>(),
            logger,
            time);

        // First call at time 0
        var result1 = await probe.GetStatusAsync();
        Assert.Equal("ok", result1);
        await migrator.Received(1).CanConnectAsync(Arg.Any<CancellationToken>());

        // Call at time 20s - still cached (TTL is 30s)
        time.Now = new DateTimeOffset(2020, 1, 1, 0, 0, 20, TimeSpan.Zero);
        var result2 = await probe.GetStatusAsync();
        Assert.Equal("ok", result2);
        await migrator.Received(1).CanConnectAsync(Arg.Any<CancellationToken>());

        // Call at time 60s - cache expired (30 + 20 = 50 < 60)
        time.Now = new DateTimeOffset(2020, 1, 1, 0, 1, 0, TimeSpan.Zero);
        var result3 = await probe.GetStatusAsync();
        Assert.Equal("ok", result3);
        await migrator.Received(2).CanConnectAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetStatusAsync_caches_unavailable_for_3_seconds()
    {
        var time = new ManualTime();
        var migrator = Substitute.For<IDatabaseMigrator>();
        migrator.CanConnectAsync(Arg.Any<CancellationToken>()).Returns(false);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(migrator);
        var sp = services.BuildServiceProvider();

        var logger = sp.GetRequiredService<ILogger<DatabaseHealthProbe>>();
        var probe = new DatabaseHealthProbe(
            sp.GetRequiredService<IServiceScopeFactory>(),
            logger,
            time);

        // First call at time 0
        var result1 = await probe.GetStatusAsync();
        Assert.Equal("unavailable", result1);
        await migrator.Received(1).CanConnectAsync(Arg.Any<CancellationToken>());

        // Call at time 1s - still cached (TTL is 3s)
        time.Now = new DateTimeOffset(2020, 1, 1, 0, 0, 1, TimeSpan.Zero);
        var result2 = await probe.GetStatusAsync();
        Assert.Equal("unavailable", result2);
        await migrator.Received(1).CanConnectAsync(Arg.Any<CancellationToken>());

        // Call at time 10s - cache expired (3 + 0 = 3 < 10)
        time.Now = new DateTimeOffset(2020, 1, 1, 0, 0, 10, TimeSpan.Zero);
        var result3 = await probe.GetStatusAsync();
        Assert.Equal("unavailable", result3);
        await migrator.Received(2).CanConnectAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetStatusAsync_single_flight_multiple_concurrent_calls()
    {
        var time = new ManualTime();
        var migrator = Substitute.For<IDatabaseMigrator>();
        var tcs = new TaskCompletionSource<bool>();
        migrator.CanConnectAsync(Arg.Any<CancellationToken>()).Returns(tcs.Task);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(migrator);
        var sp = services.BuildServiceProvider();

        var logger = sp.GetRequiredService<ILogger<DatabaseHealthProbe>>();
        var probe = new DatabaseHealthProbe(
            sp.GetRequiredService<IServiceScopeFactory>(),
            logger,
            time);

        var tasks = new List<Task<string>>();
        for (int i = 0; i < 10; i++)
        {
            tasks.Add(probe.GetStatusAsync());
        }

        tcs.SetResult(true);
        var results = await Task.WhenAll(tasks);

        Assert.All(results, r => Assert.Equal("ok", r));
        await migrator.Received(1).CanConnectAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetStatusAsync_returns_unavailable_when_exception_thrown()
    {
        var time = new ManualTime();
        var migrator = Substitute.For<IDatabaseMigrator>();
        migrator.When(x => x.CanConnectAsync(Arg.Any<CancellationToken>()))
            .Throw(new InvalidOperationException());

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(migrator);
        var sp = services.BuildServiceProvider();

        var logger = sp.GetRequiredService<ILogger<DatabaseHealthProbe>>();
        var probe = new DatabaseHealthProbe(
            sp.GetRequiredService<IServiceScopeFactory>(),
            logger,
            time);

        var result = await probe.GetStatusAsync();

        Assert.Equal("unavailable", result);
    }

    [Fact]
    public async Task GetStatusAsync_returns_skipped_when_no_migrator_registered()
    {
        var time = new ManualTime();
        var services = new ServiceCollection();
        services.AddLogging();
        var sp = services.BuildServiceProvider();

        var logger = sp.GetRequiredService<ILogger<DatabaseHealthProbe>>();
        var probe = new DatabaseHealthProbe(
            sp.GetRequiredService<IServiceScopeFactory>(),
            logger,
            time);

        var result = await probe.GetStatusAsync();

        Assert.Equal("skipped", result);
    }
}
