using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using PS.AppPlatform.Data;
using PS.AppPlatform.Endpoints;
using PS.AppPlatform.Hosting;
using PS.AppPlatform.Signals;
using PS.AppPlatform.Tasks;
using PS.AppPlatform.Tenancy;
using Xunit;

namespace PS.AppPlatform.Tests;

public class TaskSignalTests
{
    private static readonly Guid TenantA = Guid.NewGuid();

    public class TestDbContext(DbContextOptions<TestDbContext> options, PlatformAssemblies assemblies)
        : PlatformDbContext(options, assemblies);

    private static readonly IConfiguration Config = new ConfigurationBuilder().Build();

    private static ServiceProvider Services(TenancyMode mode, ISignalPublisher signals)
    {
        var dbName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddSingleton(new PlatformAssemblies());
        services.AddSingleton(typeof(TenancyMode), mode);
        services.AddSingleton(signals);
        services.AddDbContext<TestDbContext>(o => o.UseInMemoryDatabase(dbName), ServiceLifetime.Scoped, ServiceLifetime.Singleton);
        services.AddScoped<IScopedDbContextFactory<TestDbContext>, ScopedDbContextFactory<TestDbContext>>();
        services.AddScoped<IUnscopedDbContextFactory<TestDbContext>, UnscopedDbContextFactory<TestDbContext>>();
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        return services.BuildServiceProvider();
    }

    private static BackgroundTaskService<TestDbContext> Service(IServiceProvider scope) => new(
        scope.GetRequiredService<IScopedDbContextFactory<TestDbContext>>(),
        scope.GetRequiredService<IUnscopedDbContextFactory<TestDbContext>>(),
        scope, Config, NullLogger<BackgroundTaskService<TestDbContext>>.Instance);

    [Fact]
    public async Task Create_progress_and_status_signal_the_tenant_of_the_task()
    {
        var signals = Substitute.For<ISignalPublisher>();
        await using var provider = Services(TenancyMode.Multi, signals);
        await using var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(TenantA);
        var service = Service(scope.ServiceProvider);

        var id = await service.CreateTaskAsync("t", 1, "", false);
        await service.UpdateStatusAsync(id, BackgroundTaskStatus.Running);
        await service.UpdateProgressAsync(id, 10);
        await service.UpdateProgressAsync(id, 20); // within the same second: no signal
        await service.UpdateStatusAsync(id, BackgroundTaskStatus.Completed);

        await signals.Received(4).RaiseAsync(PlatformTopics.Tasks, SignalTarget.Tenant(TenantA), Arg.Any<CancellationToken>());
        await signals.DidNotReceive().RaiseAsync(Arg.Any<SignalTopic>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Resume_signals()
    {
        var signals = Substitute.For<ISignalPublisher>();
        await using var provider = Services(TenancyMode.Multi, signals);
        await using var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(TenantA);
        var service = Service(scope.ServiceProvider);
        var id = await service.CreateTaskAsync("t", 1, "", false);
        await service.UpdateStatusAsync(id, BackgroundTaskStatus.Paused);
        signals.ClearReceivedCalls();

        Assert.True(await service.ResumeTaskAsync(id));

        await signals.Received(1).RaiseAsync(PlatformTopics.Tasks, SignalTarget.Tenant(TenantA), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(TenancyMode.None, 1)]
    [InlineData(TenancyMode.Multi, 0)]
    public async Task Task_without_a_tenant_signals_only_without_tenancy(TenancyMode mode, int expected)
    {
        var signals = Substitute.For<ISignalPublisher>();
        await using var provider = Services(mode, signals);
        await using var scope = provider.CreateAsyncScope();

        await Service(scope.ServiceProvider).CreateTaskAsync("t", 1, "", false);

        await signals.Received(expected).RaiseAsync(PlatformTopics.Tasks, Arg.Any<CancellationToken>());
        await signals.DidNotReceive().RaiseAsync(Arg.Any<SignalTopic>(), Arg.Any<SignalTarget>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task With_signals_off_a_task_is_created_and_no_table_is_opened()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        new SignalsServiceBuilder().BuildServices(services, Config); // no settings: off
        services.AddSingleton<ISignalTransport>(_ => throw new InvalidOperationException("a table was opened"));
        await using var off = services.BuildServiceProvider();
        await using var offScope = off.CreateAsyncScope();
        await using var provider = Services(TenancyMode.Multi, offScope.ServiceProvider.GetRequiredService<ISignalPublisher>());
        await using var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetSystem(TenantA);
        var service = Service(scope.ServiceProvider);

        var id = await service.CreateTaskAsync("t", 1, "", false);
        await service.UpdateStatusAsync(id, BackgroundTaskStatus.Completed);

        Assert.Equal(BackgroundTaskStatus.Completed, Assert.Single(await service.GetAllTasksAsync()).Status);
    }

    [Fact]
    public void Tasks_topic_is_always_known_and_an_app_cannot_register_it()
    {
        Assert.Equal(PlatformTopics.Tasks, new SignalTopicRegistry([], TenancyMode.None).Find("tasks"));
        Assert.Throws<InvalidOperationException>(() => new SignalTopicRegistry([PlatformTopics.Tasks], TenancyMode.None));
    }

    [Fact]
    public async Task Only_the_check_endpoint_runs_tasks_and_a_closed_tab_does_not_cancel_it()
    {
        var manager = Substitute.For<ITaskExecutionManager>();
        var endpoints = new BackgroundTaskEndpoints(
            Substitute.For<IBackgroundTaskService>(), manager, Substitute.For<ITaskHandlerRegistry>(),
            Substitute.For<IDbContextFactory<PlatformDbContext>>(), Config, Substitute.For<ILogger<BackgroundTaskEndpoints>>());
        var request = new DefaultHttpContext().Request;
        using var tab = new CancellationTokenSource();

        await endpoints.GetAllAsync(request, tab.Token);
        await endpoints.GetByIdAsync(request, Guid.NewGuid().ToString(), tab.Token);
        await endpoints.GetNotificationsAsync(request, tab.Token);
        await manager.DidNotReceive().CheckAndStartTasksAsync(Arg.Any<CancellationToken>());

        await endpoints.CheckAsync(request, tab.Token);
        await manager.Received(1).CheckAndStartTasksAsync(CancellationToken.None);
    }

    /// <summary>Hands out one task per claim, as SQL Server does with one free slot.</summary>
    private sealed class OneSlotManager(IServiceProvider scope, IBackgroundTaskManagementService service, Queue<BackgroundTask> queue)
        : TaskExecutionManager<TestDbContext>(
            service, new TaskHandlerRegistry(), scope.GetRequiredService<IServiceScopeFactory>(), Config,
            NullLogger<TaskExecutionManager<TestDbContext>>.Instance,
            scope.GetRequiredService<IUnscopedDbContextFactory<TestDbContext>>(), new ExecutionManagerIdentity(), new TaskCheckGate())
    {
        internal override Task<List<BackgroundTask>> ClaimTasksAsync(CancellationToken ct) =>
            Task.FromResult(queue.TryDequeue(out var task) ? new List<BackgroundTask> { task } : []);
    }

    [Fact]
    public async Task One_check_runs_the_whole_queue_when_slots_come_free()
    {
        await using var provider = Services(TenancyMode.None, Substitute.For<ISignalPublisher>());
        await using var scope = provider.CreateAsyncScope();
        var service = Service(scope.ServiceProvider);
        for (var i = 0; i < 3; i++) await service.CreateTaskAsync("no-handler", 1, "", false);
        var manager = new OneSlotManager(scope.ServiceProvider, service, new(await service.GetAllTasksAsync()));

        await manager.CheckAndStartTasksAsync();

        // No handler is registered for them, so running a task means that it fails.
        Assert.All(await service.GetAllTasksAsync(), t => Assert.Equal(BackgroundTaskStatus.Failed, t.Status));
    }
}
