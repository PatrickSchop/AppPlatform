using System.Diagnostics;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using PS.AppPlatform.Data;
using PS.AppPlatform.Hosting;
using PS.AppPlatform.Signals;
using PS.AppPlatform.Tenancy;
using Xunit;

namespace PS.AppPlatform.Tests;

public class SignalTests
{
    private static readonly SignalTopic Notes = new("notes", SignalScope.Tenant);
    private static readonly SignalTopic Mine = new("mine", SignalScope.User);
    private static readonly SignalTopic Game = new("game", SignalScope.Resource);
    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid TenantB = Guid.NewGuid();
    private static readonly Guid UserA = Guid.NewGuid();
    private static readonly Guid GameA = Guid.NewGuid();
    private static readonly Guid GameB = Guid.NewGuid();
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(10);

    /// <summary>One app instance: its own container, as two servers of one app have.</summary>
    private static ServiceProvider Host(string? table = null, ISignalTransport? transport = null, ILoggerProvider? logs = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["DEV_ENVIRONMENT"] = "development",
            ["signals:enabled"] = "true",
            ["signals:connectionString"] = "UseDevelopmentStorage=true",
            ["signals:tableName"] = table ?? "unused"
        };

        var services = new ServiceCollection();
        services.AddLogging(b => { if (logs != null) b.AddProvider(logs); });
        services.AddSingleton(typeof(TenancyMode), TenancyMode.Multi);
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        new SignalsServiceBuilder().BuildServices(services, new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        if (table is null)
        {
            services.AddSingleton(transport ?? new MemorySignalTransport());
        }
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static async Task Raise(
        ServiceProvider host, SignalTopic topic, Guid? tenantId = null, Guid? userId = null, Guid? resourceId = null)
    {
        await using var scope = host.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
        if (userId is Guid u && tenantId is Guid ut) context.Set(u, ut, [], []);
        else if (tenantId is Guid t) context.SetSystem(t);
        var publisher = scope.ServiceProvider.GetRequiredService<ISignalPublisher>();
        if (resourceId is Guid r) await publisher.RaiseAsync(topic, SignalTarget.Resource(r));
        else await publisher.RaiseAsync(topic);
    }

    private static SignalKey Key(SignalTopic topic, Guid? tenantId = null, Guid? userId = null, Guid? resourceId = null) =>
        SignalKey.Resolve(topic, TenancyMode.Multi, tenantId, userId, resourceId)!.Value;

    private static Task<IReadOnlyDictionary<SignalKey, string>> Wait(
        ServiceProvider host, SignalKey key, TimeSpan timeout, string known = ISignalTransport.NeverRaised, CancellationToken ct = default) =>
        host.GetRequiredService<SignalHub>().WaitAsync(new Dictionary<SignalKey, string> { [key] = known }, timeout, ct);

    private static async Task Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), "condition not met within 5 seconds");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Same_instance_wakes_a_waiting_client()
    {
        await using var host = Host();
        var wait = Wait(host, Key(Notes, TenantA), Long);

        await Raise(host, Notes, TenantA);

        var changed = await wait;
        Assert.NotEqual(ISignalTransport.NeverRaised, Assert.Single(changed).Value);
    }

    [Fact]
    public async Task Change_between_two_waits_is_not_missed()
    {
        await using var host = Host();
        await Raise(host, Notes, TenantA);

        Assert.Single(await Wait(host, Key(Notes, TenantA), Long));
    }

    [Fact]
    public async Task Known_version_waits_until_the_timeout()
    {
        await using var host = Host();
        await Raise(host, Notes, TenantA);
        var version = (await Wait(host, Key(Notes, TenantA), Long)).Values.Single();

        Assert.Empty(await Wait(host, Key(Notes, TenantA), Short, version));
    }

    [Fact]
    public async Task Other_tenant_is_not_woken()
    {
        await using var host = Host();
        var wait = Wait(host, Key(Notes, TenantB), Short);

        await Raise(host, Notes, TenantA);

        Assert.Empty(await wait);
    }

    [Fact]
    public async Task User_topic_wakes_only_that_user()
    {
        await using var host = Host();
        var mine = Wait(host, Key(Mine, TenantA, UserA), Long);
        var other = Wait(host, Key(Mine, TenantA, Guid.NewGuid()), Short);

        await Raise(host, Mine, TenantA, UserA);

        Assert.Single(await mine);
        Assert.Empty(await other);
    }

    [Fact]
    public async Task Target_names_the_tenant_without_a_request()
    {
        await using var host = Host();
        await using var scope = host.CreateAsyncScope();
        var wait = Wait(host, Key(Notes, TenantA), Long);

        await scope.ServiceProvider.GetRequiredService<ISignalPublisher>().RaiseAsync(Notes, SignalTarget.Tenant(TenantA));

        Assert.Single(await wait);
    }

    [Fact]
    public async Task Cancelled_request_still_raises_the_signal()
    {
        await using var host = Host();
        await using var scope = host.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<ISignalPublisher>()
            .RaiseAsync(Notes, SignalTarget.Tenant(TenantA), new CancellationToken(canceled: true));

        Assert.Single(await Wait(host, Key(Notes, TenantA), Long));
    }

    [Theory]
    [InlineData(SignalScope.Tenant)]
    [InlineData(SignalScope.User)]
    public void Missing_tenant_or_user_resolves_to_nobody(SignalScope scope) =>
        Assert.Null(SignalKey.Resolve(new SignalTopic("x", scope), TenancyMode.Multi, null, null));

    [Fact]
    public void Without_tenancy_a_tenant_topic_is_app_wide_and_a_user_topic_is_nobody()
    {
        Assert.Equal(new SignalKey("app", "notes"), SignalKey.Resolve(Notes, TenancyMode.None, null, null));
        Assert.Null(SignalKey.Resolve(Mine, TenancyMode.None, null, UserA));
    }

    [Fact]
    public async Task Raise_without_a_tenant_and_with_the_wrong_target_does_not_throw()
    {
        await using var host = Host();
        await Raise(host, Notes);
        await using var scope = host.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ISignalPublisher>().RaiseAsync(Notes, SignalTarget.User(UserA));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Notes")]
    [InlineData("a/b")]
    [InlineData("1a")]
    public void Invalid_topic_names_are_refused(string name) =>
        Assert.Throws<ArgumentException>(() => new SignalTopic(name, SignalScope.App));

    [Fact]
    public async Task Cancelled_wait_leaves_no_waiter()
    {
        await using var host = Host();
        using var cts = new CancellationTokenSource();
        var wait = Wait(host, Key(Notes, TenantA), Long, ct: cts.Token);

        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
        Assert.Equal(0, host.GetRequiredService<SignalHub>().WaiterCount);
    }

    [Fact]
    public async Task Unreachable_store_logs_an_error_without_failing_the_caller()
    {
        var logger = Substitute.For<ILogger>();
        var logs = Substitute.For<ILoggerProvider>();
        logs.CreateLogger(Arg.Any<string>()).Returns(logger);
        await using var host = Host(transport: new MemorySignalTransport { Down = true }, logs: logs);

        await Raise(host, Notes, TenantA);

        Assert.Single(logger.ReceivedCalls(), c => c.GetMethodInfo().Name == "Log" && c.GetArguments()[0] is LogLevel.Error);
    }

    [Fact]
    public async Task Unreachable_store_ends_a_wait_with_an_error()
    {
        var transport = new MemorySignalTransport { Down = true };
        await using var host = Host(transport: transport);
        await Assert.ThrowsAsync<SignalsUnavailableException>(() => Wait(host, Key(Notes, TenantA), Long));

        // Also when it goes down during the wait.
        transport.Down = false;
        var wait = Wait(host, Key(Notes, TenantA), Long);
        await Task.Delay(100);
        Assert.False(wait.IsCompleted);
        transport.Down = true;
        await Assert.ThrowsAsync<SignalsUnavailableException>(() => wait);

        // And it recovers.
        transport.Down = false;
        wait = Wait(host, Key(Notes, TenantA), Long);
        await Raise(host, Notes, TenantA);
        Assert.Single(await wait);
    }

    [Fact]
    public async Task Failed_poll_does_not_end_the_wait_of_a_client_that_came_later()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = new MemorySignalTransport
        {
            MarkerRead = () =>
            {
                started.TrySetResult();
                return answer.Task;
            }
        };
        await using var host = Host(transport: transport);

        var early = Wait(host, Key(Notes, TenantA), Long);
        await started.Task.WaitAsync(Long);
        var late = Wait(host, Key(Notes, TenantB), Long); // the poll for the first client is still reading

        transport.MarkerRead = null; // the next poll reads normally
        answer.SetException(new IOException("down"));
        await Assert.ThrowsAsync<SignalsUnavailableException>(() => early);

        // Written to the store only, without waking this instance: the next poll has to deliver it.
        await transport.PublishAsync(Key(Notes, TenantB), "1", CancellationToken.None);
        Assert.Equal("1", Assert.Single(await late).Value);
    }

    /// <summary>Starts a real host with these settings ("key=value") and topics.</summary>
    private static async Task<Exception?> StartHost(
        string[] settings,
        SignalTopic[] topics,
        TenancyMode mode = TenancyMode.Multi,
        Action<IServiceProvider>? whenStarted = null,
        Action<IServiceCollection>? configure = null)
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateEmptyApplicationBuilder(null);
        builder.Configuration.AddInMemoryCollection(
            settings.Select(s => s.Split('=', 2)).ToDictionary(p => p[0], p => (string?)p[1]));
        builder.Services.AddSingleton(typeof(TenancyMode), mode);
        builder.Services.AddScoped<ITenantContext, TenantContext>();
        new SignalsServiceBuilder().BuildServices(builder.Services, builder.Configuration);
        foreach (var topic in topics) builder.Services.AddSignalTopic(topic);
        configure?.Invoke(builder.Services);

        using var host = builder.Build();
        var error = await Record.ExceptionAsync(() => host.StartAsync());
        if (error is null)
        {
            whenStarted?.Invoke(host.Services);
            await host.StopAsync();
        }
        return error;
    }

    [Theory]
    [InlineData]
    [InlineData("signals:enabled=false", "signals:tableServiceUri=not a url")]
    public async Task Off_without_topics_starts_and_raising_opens_no_table(params string[] settings)
    {
        Task? raised = null;
        Assert.Null(await StartHost(settings, [], whenStarted: services =>
        {
            using var scope = services.CreateScope();
            raised = scope.ServiceProvider.GetRequiredService<ISignalPublisher>().RaiseAsync(Notes, SignalTarget.Tenant(TenantA));
            // The table client cannot be made without a storage setting, so creating it would have failed.
            Assert.ThrowsAny<Exception>(() => services.GetRequiredService<ISignalTransport>());
        }));
        Assert.True(raised!.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Off_with_a_topic_does_not_start_and_names_the_topic_and_the_setting()
    {
        var error = await StartHost([], [Notes]);
        Assert.Contains("'notes'", error!.Message);
        Assert.Contains("signals:enabled", error.Message);
    }

    [Theory]
    [InlineData("tableServiceUri")]
    [InlineData("tableServiceUri", "signals:tableServiceUri=")]
    [InlineData("tableServiceUri", "signals:tableServiceUri=http://x.table.core.windows.net")]
    [InlineData("tableServiceUri", "signals:tableServiceUri=x")]
    [InlineData("connectionString", "signals:connectionString=UseDevelopmentStorage=true")]
    [InlineData("pollIntervalMs", "signals:tableServiceUri=https://x.table.core.windows.net", "signals:pollIntervalMs=10")]
    [InlineData("waitSeconds", "signals:tableServiceUri=https://x.table.core.windows.net", "signals:waitSeconds=61")]
    [InlineData("tableName", "signals:tableServiceUri=https://x.table.core.windows.net", "signals:tableName=my-signals")]
    [InlineData("tableName", "signals:tableServiceUri=https://x.table.core.windows.net", "signals:tableName=ab")]
    [InlineData("tableName", "signals:tableServiceUri=https://x.table.core.windows.net", "signals:tableName=1signals")]
    [InlineData("tableName", "signals:tableServiceUri=https://x.table.core.windows.net", "signals:tableName=Tables")]
    [InlineData("tableName", "signals:tableServiceUri=https://x.table.core.windows.net", "signals:tableName=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("not a valid storage connection string", "DEV_ENVIRONMENT=development", "signals:connectionString=x")]
    public async Task On_with_missing_or_invalid_settings_does_not_start_and_names_the_setting(string named, params string[] settings)
    {
        var error = await StartHost(["signals:enabled=true", .. settings], []);
        Assert.Contains("signals", Assert.IsType<OptionsValidationException>(error).Message);
        Assert.Contains(named, error.Message);
    }

    [Fact]
    public async Task On_with_storage_and_a_topic_starts() =>
        Assert.Null(await StartHost(
            ["signals:enabled=true", "signals:connectionString=UseDevelopmentStorage=true", "DEV_ENVIRONMENT=development"], [Notes]));

    [Fact]
    public async Task Wrong_topic_registrations_do_not_start()
    {
        string[] on = ["signals:enabled=true", "signals:tableServiceUri=https://x.table.core.windows.net"];
        Assert.Contains("twice", (await StartHost(on, [Notes, new SignalTopic("notes", SignalScope.App)]))!.Message);
        Assert.Contains("per user", (await StartHost(on, [Mine], TenancyMode.None))!.Message);
    }

    [Theory]
    [InlineData(TenancyMode.Multi)]
    [InlineData(TenancyMode.Single)]
    [InlineData(TenancyMode.None)]
    public void A_resource_topic_has_its_own_partition(TenancyMode mode)
    {
        var id = Guid.NewGuid();

        Assert.Equal(new SignalKey($"res-{id:N}", "game"), SignalKey.Resolve(Game, mode, null, null, id)!.Value);
    }

    [Fact]
    public void A_resource_topic_without_a_resource_resolves_to_nobody()
    {
        Assert.Null(SignalKey.Resolve(Game, TenancyMode.Multi, TenantA, UserA));
        Assert.Null(SignalKey.Resolve(Game, TenancyMode.Multi, null, null, Guid.Empty));
    }

    [Theory]
    [InlineData(SignalScope.App)]
    [InlineData(SignalScope.Tenant)]
    [InlineData(SignalScope.User)]
    public void Only_a_resource_topic_may_be_anonymous(SignalScope scope)
    {
        var error = Assert.Throws<ArgumentException>(() => new SignalTopic("x", scope) { AllowAnonymous = true });

        Assert.Contains("'x'", error.Message);
        Assert.Contains("Resource", error.Message);
    }

    [Fact]
    public void A_resource_topic_may_be_anonymous()
    {
        Assert.True(new SignalTopic("x", SignalScope.Resource) { AllowAnonymous = true }.AllowAnonymous);
        Assert.False(new SignalTopic("x", SignalScope.Resource).AllowAnonymous);
    }

    [Fact]
    public async Task A_resource_signal_wakes_only_the_waiter_of_that_resource()
    {
        await using var host = Host();
        var mine = Wait(host, Key(Game, null, null, GameA), Long);
        var other = Wait(host, Key(Game, null, null, GameB), Short);

        await Raise(host, Game, null, null, GameA);

        Assert.Single(await mine);
        Assert.Empty(await other);
    }

    [Fact]
    public async Task Raising_a_resource_topic_without_a_resource_does_nothing_and_warns()
    {
        var logger = Substitute.For<ILogger>();
        var logs = Substitute.For<ILoggerProvider>();
        logs.CreateLogger(Arg.Any<string>()).Returns(logger);
        await using var host = Host(logs: logs);
        var wait = Wait(host, Key(Game, null, null, GameA), Short);

        await Raise(host, Game, TenantA, UserA);
        await using (var scope = host.CreateAsyncScope())
        {
            var publisher = scope.ServiceProvider.GetRequiredService<ISignalPublisher>();
            await publisher.RaiseAsync(Game, SignalTarget.Tenant(GameA));
            await publisher.RaiseAsync(Game, SignalTarget.Resource(Guid.Empty));
        }

        Assert.Empty(await wait);
        Assert.Equal(
            3,
            logger.ReceivedCalls().Count(c => c.GetMethodInfo().Name == "Log" && c.GetArguments()[0] is LogLevel.Warning));
    }

    [Fact]
    public async Task A_resource_topic_without_a_resolver_does_not_start()
    {
        var error = await StartHost(
            ["signals:enabled=true", "signals:connectionString=UseDevelopmentStorage=true", "DEV_ENVIRONMENT=development"],
            [Game]);

        Assert.Contains("'game'", error!.Message);
        Assert.Contains("AddSignalResourceResolver", error.Message);
    }

    [Fact]
    public async Task A_resource_topic_with_a_resolver_starts()
    {
        string[] on = ["signals:enabled=true", "signals:connectionString=UseDevelopmentStorage=true", "DEV_ENVIRONMENT=development"];

        Assert.Null(await StartHost(on, [Game], configure: s => s.AddSignalResourceResolver<RefusingResolver>()));
        Assert.Null(await StartHost(on, [Game], TenancyMode.None, configure: s => s.AddSignalResourceResolver<RefusingResolver>()));
    }

    [Fact]
    public async Task Off_with_a_resource_topic_names_the_setting()
    {
        var error = await StartHost([], [Game]);

        Assert.Contains("'game'", error!.Message);
        Assert.Contains("signals:enabled", error.Message);
    }

    [Fact]
    public void A_second_resolver_is_refused()
    {
        var services = new ServiceCollection();
        services.AddSignalResourceResolver<RefusingResolver>();

        var error = Assert.Throws<InvalidOperationException>(
            () => services.AddSignalResourceResolver<AnotherResolver>());

        Assert.Contains(nameof(RefusingResolver), error.Message);
    }

    private class CommandContext(DbContextOptions<CommandContext> options, PlatformAssemblies assemblies)
        : PlatformDbContext(options, assemblies);

    [Fact]
    public void Command_runs_such_as_migrate_have_no_signal_checks()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["signals:enabled"] = "true", // and no storage setting: the deploy workflow does not have it
            ["database:connectionString"] = "Server=x;Database=x"
        }).Build();

        var services = PlatformCommandLine.BuildCommandServices<CommandContext>(configuration);

        Assert.DoesNotContain(services, s =>
            s.ServiceType.Namespace == typeof(SignalOptions).Namespace || s.ImplementationType == typeof(SignalTopicCheck));
    }

    [AzuriteFact]
    public async Task Two_hosts_signal_each_other_through_the_table()
    {
        var table = "t" + Guid.NewGuid().ToString("N");
        await using var one = Host(table: table);
        await using var two = Host(table: table);
        try
        {
            // The first signal also creates the table.
            var wait = Wait(two, Key(Notes, TenantA), Long);
            await Until(() => two.GetRequiredService<SignalHub>().IsPolling);
            await Raise(one, Notes, TenantA);
            var version = Assert.Single(await wait).Value;

            wait = Wait(two, Key(Notes, TenantA), Long, version);
            await Task.Delay(500);
            Assert.False(wait.IsCompleted);
            var clock = Stopwatch.StartNew();
            await Raise(one, Notes, TenantA);
            Assert.NotEqual(version, Assert.Single(await wait).Value);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"took {clock.ElapsedMilliseconds} ms");

            // Another tenant's change moves the marker but wakes nobody here.
            wait = Wait(two, Key(Notes, TenantB), TimeSpan.FromSeconds(1));
            await Raise(one, Notes, TenantA);
            Assert.Empty(await wait);
        }
        finally
        {
            await new TableServiceClient("UseDevelopmentStorage=true").DeleteTableAsync(table);
        }
    }

    [AzuriteFact]
    public async Task Two_hosts_share_a_resource_topic_through_the_table()
    {
        var table = "t" + Guid.NewGuid().ToString("N");
        await using var one = Host(table: table);
        await using var two = Host(table: table);
        try
        {
            var waitA = Wait(two, Key(Game, null, null, GameA), Long);
            var waitB = Wait(two, Key(Game, null, null, GameB), TimeSpan.FromSeconds(1));
            await Until(() => two.GetRequiredService<SignalHub>().IsPolling);

            // The first signal also creates the table.
            await Raise(one, Game, null, null, GameA);

            Assert.Single(await waitA);
            Assert.Empty(await waitB);
        }
        finally
        {
            await new TableServiceClient("UseDevelopmentStorage=true").DeleteTableAsync(table);
        }
    }

    [AzuriteFact]
    public async Task Polling_stops_with_the_last_client()
    {
        await using var host = Host(table: "t" + Guid.NewGuid().ToString("N"));
        var hub = host.GetRequiredService<SignalHub>();
        Assert.False(hub.IsPolling);

        var first = Wait(host, Key(Notes, TenantA), Short);
        var second = Wait(host, Key(Notes, TenantB), Short);
        await Until(() => hub.IsPolling);
        await Task.WhenAll(first, second);

        await Until(() => !hub.IsPolling);
    }

    /// <summary>A resolver that admits nobody: every resource is refused.</summary>
    private class RefusingResolver : ISignalResourceResolver
    {
        public Task<Guid?> ResolveAsync(HttpRequest request, SignalTopic topic, CancellationToken ct) =>
            Task.FromResult<Guid?>(null);
    }

    /// <summary>A second resolver, to show that an app has only one.</summary>
    private class AnotherResolver : ISignalResourceResolver
    {
        public Task<Guid?> ResolveAsync(HttpRequest request, SignalTopic topic, CancellationToken ct) =>
            Task.FromResult<Guid?>(Guid.NewGuid());
    }
}
