# Step P05: reading tasks no longer runs them; task changes raise signals

**Depends on:** P04.
**Container plan:** D5, D6, D8, A5.
**Start patch:** `runs/P05/start.patch`, the tested code of this step. Apply it, then complete and test it; do not type the
code below again. It covers the code and the tests. Not in it: the class summary of `BackgroundTaskEndpoints.cs` and the
comment in `IBackgroundTaskEndpoints.cs` (task 4), the samples (task 9) and the documentation (task 10).
**Planner:** not needed.
**Approval needed:** no.

## Goal

The three `GET` task endpoints become pure reads. The client starts work with `POST /api/tasks/check`
without waiting for the answer: on start, when the user returns, after creating or resuming a task, with
each slow refresh, and while it still sees a queued task. Creating a task, its status changes and its
progress (at most once a second per task) raise the `tasks` topic. In an app with signals off (D8) that does
nothing: `ISignalPublisher` returns at once, and the platform's own topic does not count as a registered one, so
the host starts.

This breaks older client packages (D5, accepted). It also repairs what the old poll hid: items 2, 3 and 4
under "Choices and deviations" in the README. The timer still exists after this step; P06 removes it.

## Risks

None.

## Files

| File | Change |
|---|---|
| `src/PS.AppPlatform/Signals/PlatformTopics.cs` | new |
| `src/PS.AppPlatform/Signals/SignalTopicRegistry.cs` | knows the platform's topics |
| `src/PS.AppPlatform/Tasks/BackgroundTaskService.cs` | raises it |
| `src/PS.AppPlatform/Tasks/TaskExecutionManager.cs` | the gate covers the claim only; free slots are refilled |
| `src/PS.AppPlatform/Endpoints/BackgroundTaskEndpoints.cs`, `IBackgroundTaskEndpoints.cs` | reads do not check |
| `tests/PS.AppPlatform.Tests/TaskSignalTests.cs` | new |
| `clients/app-client/src/task-poller.ts`, `index.ts`, `index.test.ts` | calls `tasks/check` |
| `clients/app-client-react/src/hooks.ts` | `expectTaskStart` |
| `samples/SampleApp/wwwroot/index.html`, `samples/SampleApp/docs/background-tasks.md`, `samples/MultiTenantSample/gate-d.ps1` | use `tasks/check` |
| `clients/app-client/README.md`, `docs/creating-an-app.md`, `docs/multi-tenancy.md` | documentation |

## Tasks

### 1. `src/PS.AppPlatform/Signals/PlatformTopics.cs` (new)

```csharp
namespace PS.AppPlatform.Signals;

/// <summary>
/// The topics the platform itself raises. Every app has them, also an app without signals, so they do not
/// count as topics that the app registered.
/// </summary>
public static class PlatformTopics
{
    /// <summary>A background task of the tenant was created or changed. Without tenancy: any task.</summary>
    public static readonly SignalTopic Tasks = new("tasks", SignalScope.Tenant);

    internal static readonly IReadOnlyList<SignalTopic> All = [Tasks];
}
```

In the constructor of `SignalTopicRegistry`, change `foreach (var topic in topics)` to:

```csharp
        foreach (var topic in PlatformTopics.All.Concat(topics))
```

Do not register the topic with `AddSignalTopic`: `SignalTopicCheck` would then refuse to start every app that has
signals off.

### 2. `src/PS.AppPlatform/Tasks/BackgroundTaskService.cs`

```diff
--- src/PS.AppPlatform/Tasks/BackgroundTaskService.cs
+++ src/PS.AppPlatform/Tasks/BackgroundTaskService.cs
@@ -2,8 +2,10 @@
 using Microsoft.Extensions.Configuration;
 using Microsoft.Extensions.DependencyInjection;
 using Microsoft.Extensions.Logging;
+using System.Collections.Concurrent;
 using System.Text.Json;
 using PS.AppPlatform.Data;
+using PS.AppPlatform.Signals;
 using PS.AppPlatform.Tenancy;

 namespace PS.AppPlatform.Tasks;
@@ -16,6 +18,9 @@
     private readonly ITenantContext? _tenantContext;
     private readonly ILogger<BackgroundTaskService<TContext>> _logger;
     private readonly int _leaseSeconds;
+    private readonly ISignalPublisher? _signals;
+    private readonly TenancyMode _tenancyMode;
+    private readonly ConcurrentDictionary<Guid, long> _progressRaisedAt = new();

     public BackgroundTaskService(
         IScopedDbContextFactory<TContext> scopedFactory,
@@ -27,6 +32,8 @@
         _scopedFactory = scopedFactory;
         _unscopedFactory = unscopedFactory;
         _tenantContext = serviceProvider.GetService<ITenantContext>();
+        _signals = serviceProvider.GetService<ISignalPublisher>();
+        _tenancyMode = serviceProvider.GetService(typeof(TenancyMode)) as TenancyMode? ?? TenancyMode.None;
         _logger = logger;

         _leaseSeconds = configuration.GetValue("backgroundTasks:leaseSeconds", 300);
@@ -59,6 +66,7 @@
         await context.SaveChangesAsync(ct);

         _logger.LogInformation("Created background task {TaskId} of type {TaskType}", task.Id, taskType);
+        await RaiseChangedAsync(task.TenantId);

         return task.Id;
     }
@@ -109,6 +117,7 @@
         await context.SaveChangesAsync(ct);

         _logger.LogInformation("Resumed task {TaskId}", taskId);
+        await RaiseChangedAsync(task.TenantId);

         return true;
     }
@@ -127,6 +136,11 @@
             task.CompletionPercentage = percentage;
             task.UpdatedDate = DateTime.UtcNow;
             await context.SaveChangesAsync();
+
+            if (MayRaiseProgress(taskId))
+            {
+                await RaiseChangedAsync(task.TenantId);
+            }
         }
     }

@@ -165,7 +179,38 @@
             await context.SaveChangesAsync();

             _logger.LogInformation("Updated task {TaskId} status to {Status}", taskId, status);
-        }
+            await RaiseChangedAsync(task.TenantId);
+        }
+    }
+
+    /// <summary>
+    /// Tells waiting clients of the task's tenant. The tenant comes from the task, not from the request:
+    /// one request may run tasks of several tenants.
+    /// </summary>
+    private Task RaiseChangedAsync(Guid? tenantId)
+    {
+        if (_signals is null)
+        {
+            return Task.CompletedTask;
+        }
+        if (tenantId is Guid id)
+        {
+            return _signals.RaiseAsync(PlatformTopics.Tasks, SignalTarget.Tenant(id));
+        }
+        // With tenancy, a task without a tenant is invisible to every user.
+        return _tenancyMode == TenancyMode.None ? _signals.RaiseAsync(PlatformTopics.Tasks) : Task.CompletedTask;
+    }
+
+    /// <summary>At most one progress signal a second per task. One instance of this service follows a task from start to end.</summary>
+    private bool MayRaiseProgress(Guid taskId)
+    {
+        var now = Environment.TickCount64;
+        if (_progressRaisedAt.TryGetValue(taskId, out var last) && now - last < 1000)
+        {
+            return false;
+        }
+        _progressRaisedAt[taskId] = now;
+        return true;
     }

     public async Task RenewLeaseAsync(Guid taskId, CancellationToken ct = default)
```

### 3. `src/PS.AppPlatform/Tasks/TaskExecutionManager.cs`

```diff
--- src/PS.AppPlatform/Tasks/TaskExecutionManager.cs
+++ src/PS.AppPlatform/Tasks/TaskExecutionManager.cs
@@ -2,6 +2,7 @@
 using Microsoft.Extensions.Configuration;
 using Microsoft.Extensions.DependencyInjection;
 using Microsoft.Extensions.Logging;
+using System.Diagnostics;
 using System.Reflection;
 using System.Text.Json;
 using PS.AppPlatform.Data;
@@ -12,6 +13,12 @@
 public class TaskExecutionManager<TContext> : ITaskExecutionManager
     where TContext : PlatformDbContext
 {
+    /// <summary>
+    /// After this time a check starts no more tasks, so that a long queue does not run into the function
+    /// timeout. The client asks again while tasks are queued.
+    /// </summary>
+    private static readonly TimeSpan RefillWindow = TimeSpan.FromMinutes(2);
+
     private readonly IBackgroundTaskManagementService _taskService;
     private readonly ITaskHandlerRegistry _handlerRegistry;
     private readonly IServiceScopeFactory _scopeFactory;
@@ -34,12 +41,8 @@
     {
         _taskService = taskService;
         _handlerRegistry = handlerRegistry;
-        // IServiceScopeFactory, not IServiceProvider: CheckAndStartTasksAsync schedules
-        // ExecuteTaskAsync fire-and-forget, so it keeps running after the HTTP/timer
-        // invocation that triggered it returns and its DI scope is disposed. The factory is
-        // a framework singleton rooted at the container, safe to create fresh scopes from
-        // long after the invocation that resolved it has gone away; the scoped IServiceProvider
-        // itself would already be disposed by the time a queued Task.Run body runs.
+        // IServiceScopeFactory, not IServiceProvider: each task runs in a scope of its own, with
+        // its own tenant, not in the scope of the request that triggered the check.
         _scopeFactory = scopeFactory;
         _logger = logger;
         _dbContextFactory = dbContextFactory;
@@ -52,38 +55,54 @@
         _logger.LogInformation("TaskExecutionManager initialized with ID {ExecutionManagerId}", _identity.Id);
     }

+    /// <summary>
+    /// Runs queued tasks and returns when they have finished. Awaited, not detached: a detached task
+    /// raced against the end of the triggering invocation and could stall before it started.
+    /// </summary>
     public async Task CheckAndStartTasksAsync(CancellationToken ct = default)
     {
-        using var gateRelease = await _gate.AcquireAsync(ct);
-
+        await ClaimAndRunAsync(Stopwatch.StartNew(), ct);
+    }
+
+    private async Task ClaimAndRunAsync(Stopwatch elapsed, CancellationToken ct)
+    {
+        List<BackgroundTask> claimedTasks;
         try
         {
-            using var context = await _dbContextFactory.CreateDbContextAsync(ct);
-
-            var strategy = context.Database.CreateExecutionStrategy();
-            var claimedTasks = await strategy.ExecuteAsync(async () =>
-            {
-                await ReclaimExpiredLeasesAsync(context, ct);
-                var tasks = await ClaimAndUpdateTasksAsync(context, ct);
-                return tasks;
-            });
-
-            // Awaited, not fire-and-forget: a detached Task.Run here used to race against the
-            // triggering HTTP/timer invocation tearing down (its DI scope disposing, and the
-            // Functions Worker's invocation-correlated logger going away under it), which
-            // could silently stall a claimed task before it ever started. Running the claimed
-            // batch inside this invocation removes that race entirely. Concurrency within the
-            // batch (bounded by maxConcurrentTasks) still comes from each task getting its own
-            // DI scope and running via Task.WhenAll; what changed is that the caller (the
-            // check endpoint or the timer) now waits for the batch instead of returning first.
-            // Nothing here keeps the app "running" between invocations -- there is still no
-            // standing loop, only work done inside an invocation that was already happening.
-            await Task.WhenAll(claimedTasks.Select(task => ExecuteTaskAsync(task, ct)));
+            // The gate covers the claim only. A second check on this instance can then start new
+            // tasks in the free slots while earlier tasks still run.
+            using (await _gate.AcquireAsync(ct))
+            {
+                claimedTasks = await ClaimTasksAsync(ct);
+            }
         }
         catch (Exception ex)
         {
             _logger.LogError(ex, "Error checking and starting tasks");
-        }
+            return;
+        }
+
+        await Task.WhenAll(claimedTasks.Select(async task =>
+        {
+            await ExecuteTaskAsync(task, ct);
+            if (elapsed.Elapsed < RefillWindow)
+            {
+                await ClaimAndRunAsync(elapsed, ct); // this task's slot is free for the next one
+            }
+        }));
+    }
+
+    /// <summary>Takes over expired leases and claims tasks for the free slots. Virtual for tests: it needs SQL Server.</summary>
+    internal virtual async Task<List<BackgroundTask>> ClaimTasksAsync(CancellationToken ct)
+    {
+        using var context = await _dbContextFactory.CreateDbContextAsync(ct);
+
+        var strategy = context.Database.CreateExecutionStrategy();
+        return await strategy.ExecuteAsync(async () =>
+        {
+            await ReclaimExpiredLeasesAsync(context, ct);
+            return await ClaimAndUpdateTasksAsync(context, ct);
+        });
     }

     private async Task ReclaimExpiredLeasesAsync(TContext context, CancellationToken ct = default)
@@ -118,7 +137,7 @@
     SELECT COUNT(*)
     FROM [dbo].[BackgroundTasks]
     WHERE [ExecutionManagerId] = @ExecutionManagerId
-    AND [Status] = {(int)BackgroundTaskStatus.Running}
+    AND [Status] IN ({(int)BackgroundTaskStatus.NotStarted}, {(int)BackgroundTaskStatus.Running})
 );

 DECLARE @AvailableSlots INT = @MaxConcurrentTasks - @RunningCount;
```

`TaskCheckGate` itself does not change. `NotStarted` counts as running now, because a second check can come
between the claim and the change to `Running`.

### 4. `src/PS.AppPlatform/Endpoints/BackgroundTaskEndpoints.cs`

- Remove the line `await _executionManager.CheckAndStartTasksAsync(ct);` and the empty line after it from
  `GetNotificationsAsync`, `GetAllAsync` and `GetByIdAsync`.
- In `CheckAsync`, replace that line by:

```csharp
            // Not the request's token: a client that closes its tab must not cancel the tasks it started.
            await _executionManager.CheckAndStartTasksAsync(CancellationToken.None);
```

- Replace the summary comment of the class by:

```csharp
/// <summary>
/// The read endpoints only read. Tasks run inside POST /api/tasks/check, which answers when the tasks it
/// started have finished; clients call it without waiting for the answer. There is no standing
/// background loop, so an unused app costs nothing.
/// </summary>
```

In `IBackgroundTaskEndpoints.cs`, replace "Manually trigger task checking and execution." by
"Run queued tasks. Answers when the tasks it started have finished."

### 5. `tests/PS.AppPlatform.Tests/TaskSignalTests.cs` (new)

```csharp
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
```

### 6. `clients/app-client/src/task-poller.ts`

```diff
--- clients/app-client/src/task-poller.ts
+++ clients/app-client/src/task-poller.ts
@@ -20,7 +20,16 @@
   activeIntervalMs?: number;
   expectTaskStartMs?: number;
   autoStart?: boolean;
+  /** Whether the server may be asked to run tasks now. False while nobody is signed in. */
+  canCheck?: () => boolean;
 }
+
+/** A task that is still queued makes the poller ask again, at most this often. */
+const RECHECK_MS = 5_000;
+
+/** The task still has work ahead, so its status will change. */
+const isPending = (task: BackgroundTask): boolean =>
+  task.status === 'New' || task.status === 'Resumed' || task.status === 'NotStarted' || task.status === 'Running';

 export class TaskPoller extends EventTarget {
   private api: ApiClient;
@@ -35,6 +44,8 @@
   private expectTaskStartTimer: ReturnType<typeof setTimeout> | null = null;
   private isVisible = true;
   private running = false;
+  private canCheck: () => boolean;
+  private lastCheckAt = Number.NEGATIVE_INFINITY;

   readonly tasks!: readonly BackgroundTask[];

@@ -45,6 +56,7 @@
     this.activeIntervalMs = options.activeIntervalMs ?? 1000;
     this.expectTaskStartMs = options.expectTaskStartMs ?? 10000;
     this.currentIntervalMs = this.idleIntervalMs;
+    this.canCheck = options.canCheck ?? (() => true);

     Object.defineProperty(this, 'tasks', {
       get: () => this._tasks,
@@ -60,6 +72,7 @@

   start(): void {
     this.running = true;
+    this.check();
     if (this.pollTimer !== null) return;
     this.schedulePoll();
   }
@@ -80,8 +93,16 @@
     await this.poll();
   }

+  /**
+   * Call this after your own endpoint created or resumed a task: it makes the server run the task and
+   * polls quickly for a while. createTask() does it for you.
+   */
   expectTaskStart(): void {
+    this.check();
     this.currentIntervalMs = this.activeIntervalMs;
+    if (this.pollTimer !== null) {
+      this.schedulePoll(); // the pending timer still has the slow interval
+    }
     if (this.expectTaskStartTimer !== null) {
       clearTimeout(this.expectTaskStartTimer);
     }
@@ -97,14 +118,14 @@
     description = '',
     requiresNotification = false
   ): Promise<string> {
-    const response = await this.api.post<{ id: string }>('tasks', {
+    const response = await this.api.post<{ taskId: string }>('tasks', {
       taskType,
       taskData,
       description,
       requiresNotification,
     });
     this.expectTaskStart();
-    return response.id;
+    return response.taskId;
   }

   subscribe(listener: (tasks: readonly BackgroundTask[]) => void): () => void {
@@ -117,12 +138,29 @@
     return () => this.removeEventListener('tasks', handler);
   }

+  /**
+   * Asks the server to run waiting tasks, and to take over tasks whose worker stopped. Reading tasks
+   * does not do that. Not awaited: the answer comes only when the tasks it started have finished.
+   */
+  private check(): void {
+    if (!this.canCheck()) return;
+    this.lastCheckAt = Date.now();
+    void this.api.post('tasks/check').catch(() => {});
+  }
+
   private async poll(): Promise<void> {
     if (this.pollInFlight) return;
     this.pollInFlight = true;

     try {
-      const tasks = await this.api.get<BackgroundTask[]>('tasks');
+      const reading = this.api.get<BackgroundTask[]>('tasks');
+      if (Date.now() - this.lastCheckAt >= this.idleIntervalMs) {
+        this.check();
+      }
+      const tasks = await reading;
+      if (tasks.some(t => t.status === 'New' || t.status === 'Resumed') && Date.now() - this.lastCheckAt >= RECHECK_MS) {
+        this.check(); // still queued: the server had no free slot, or nobody asked it
+      }
       this._tasks = tasks.sort((a, b) =>
         new Date(b.createdDate).getTime() - new Date(a.createdDate).getTime()
       );
@@ -139,8 +177,7 @@
   }

   private updatePollingInterval(): void {
-    const hasRunning = this._tasks.some(t => t.status === 'Running');
-    this.currentIntervalMs = hasRunning ? this.activeIntervalMs : this.idleIntervalMs;
+    this.currentIntervalMs = this._tasks.some(isPending) ? this.activeIntervalMs : this.idleIntervalMs;
   }

   private schedulePoll(): void {
@@ -159,6 +196,7 @@
     this.isVisible = !document.hidden;
     // A poller that was never started, or was stopped, must stay quiet when the tab comes back.
     if (this.isVisible && this.running) {
+      this.check();
       this.poll().finally(() => {
         if (this.pollTimer === null && this.isVisible) {
           this.schedulePoll();
```

`clients/app-client/src/index.ts`:

```diff
--- clients/app-client/src/index.ts
+++ clients/app-client/src/index.ts
@@ -74,7 +74,8 @@
   });

   // Polling waits for a selected tenant, or it would poll into 409s.
-  const tasks = new TaskPoller({ api, autoStart: !tenancy });
+  const signedIn = () => !auth || auth.isSignedIn();
+  const tasks = new TaskPoller({ api, autoStart: !tenancy, canCheck: signedIn });

   if (tenancy) {
     const account = auth?.getAccount();
```

`canCheck` prevents a sign-in redirect as soon as a public page opens, because a 401 starts the sign-in.

### 7. `clients/app-client/src/index.test.ts`

In the test `createTask POSTs to tasks under the API root`, change the fake answer from
`{ id: 'task-123' }` to `{ taskId: 'task-123' }`: that is what the server sends. Then add at the end of the
file:

```ts
describe('TaskPoller and tasks/check', () => {
  const task = (status: BackgroundTask['status'], id = '1') =>
    ({ id, status, createdDate: '2026-09-29' }) as BackgroundTask;

  /** A fake server: counts the calls per path and answers GET tasks with the current list. */
  function server(tasks: BackgroundTask[] = []) {
    const state = { tasks, reads: 0, checks: 0 };
    const mockFetch = vi.fn(async (url: string, init: RequestInit) => {
      if (url.endsWith('/tasks/check')) state.checks++;
      else if (init.method === 'POST') return json({ taskId: 'new' });
      else state.reads++;
      return json(url.endsWith('/tasks/check') ? {} : state.tasks);
    });
    const api = new ApiClient({ baseUrl: '/api', fetch: mockFetch as any });
    return { state, api };
  }

  beforeEach(() => {
    vi.useFakeTimers();
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  it('checks on start, and again with every slow refresh', async () => {
    const { state, api } = server();
    const poller = new TaskPoller({ api });
    await vi.advanceTimersByTimeAsync(0);
    expect(state).toMatchObject({ checks: 1, reads: 0 });

    await vi.advanceTimersByTimeAsync(30_000);
    expect(state).toMatchObject({ checks: 2, reads: 1 });
    poller.stop();
  });

  it('does not wait for the check before it reads', async () => {
    const reads: string[] = [];
    const api = new ApiClient({
      baseUrl: '/api',
      fetch: vi.fn((url: string) => {
        if (url.endsWith('/check')) return new Promise(() => {}); // a task that keeps running
        reads.push(url);
        return Promise.resolve(json([]));
      }) as any,
    });
    const poller = new TaskPoller({ api });
    await poller.refresh();
    expect(reads).toEqual(['/api/tasks']);
    poller.stop();
  });

  it('checks after creating a task and then polls quickly', async () => {
    const { state, api } = server([task('Running')]);
    const poller = new TaskPoller({ api });
    await vi.advanceTimersByTimeAsync(0);

    await expect(poller.createTask('t', {})).resolves.toBe('new');
    expect(state.checks).toBe(2);

    await vi.advanceTimersByTimeAsync(3_000);
    expect(state.reads).toBe(3);
    expect(state.checks).toBe(2); // reading a running task does not check
    poller.stop();
  });

  it('checks again while a task stays queued, at most every 5 seconds', async () => {
    const { state, api } = server([task('New')]);
    const poller = new TaskPoller({ api });
    poller.expectTaskStart();
    await vi.advanceTimersByTimeAsync(0);
    const before = state.checks;
    await vi.advanceTimersByTimeAsync(11_000);
    expect(state.checks - before).toBeGreaterThanOrEqual(2);
    expect(state.checks - before).toBeLessThanOrEqual(3);
    poller.stop();
  });

  it('checks when the tab becomes visible again', async () => {
    const { state, api } = server();
    const poller = new TaskPoller({ api });
    await vi.advanceTimersByTimeAsync(0);
    document.dispatchEvent(new Event('visibilitychange'));
    await vi.advanceTimersByTimeAsync(0);
    expect(state).toMatchObject({ checks: 2, reads: 1 });
    poller.stop();
  });

  it('does not check while canCheck is false', async () => {
    const { state, api } = server();
    const poller = new TaskPoller({ api, canCheck: () => false });
    await vi.advanceTimersByTimeAsync(60_000);
    expect(state.checks).toBe(0);
    poller.stop();
  });
});
```

### 8. `clients/app-client-react/src/hooks.ts`

In the object that `useBackgroundTasks` returns, after `refresh`:

```ts
    /** Call this after your own endpoint created or resumed a task. */
    expectTaskStart: () => poller.expectTaskStart(),
```

### 9. Samples

`samples/MultiTenantSample/gate-d.ps1`, check 15, after the line
`$taskId = ($r.Content | ConvertFrom-Json).taskId`:

```powershell
# Reading tasks does not run them; this call does, and answers when they have finished.
$null = Invoke-Api -Method POST -Path "/api/tasks/check" -Headers $headerC
```

`samples/SampleApp/wwwroot/index.html`, in `startWordCount`, before `pollTaskProgress(taskId);`:

```js
                // Runs the task. Not awaited: it answers when the task has finished.
                fetch(`${apiRoot}/tasks/check`, { method: 'POST' }).catch(() => {});
```

In `pollTaskProgress` the page expects other names and values than the API sends:

| Replace | By |
|---|---|
| `task.progressPercent` | `task.completionPercentage` |
| `if (task.status === 2 \|\| task.status === 32) { // Completed or Failed` | `if (task.status === 'Completed' \|\| task.status === 'Failed') {` |
| `task.status === 2 ?` | `task.status === 'Completed' ?` |

(The `\|` is only an escape in this table; write `|`.)

`samples/SampleApp/docs/background-tasks.md`:

- replace the bullet **Polling drives it.** by:

```markdown
- **`POST /api/tasks/check` runs tasks.** It claims queued tasks, runs them, refills slots that come free,
  and answers when they have finished. Call it without waiting for the answer. `TaskPoller` does so when
  the app opens, when the user returns, after `createTask()`, with each slow refresh and while a task
  stays queued.
- **Reading never runs a task.** `GET /api/tasks`, `GET /api/tasks/{id}` and
  `GET /api/tasks/notifications` answer at once, also while tasks run.
- **After your own endpoint created or resumed a task**, call `expectTaskStart()` on the poller (Angular:
  `BackgroundTaskService`, React: `useBackgroundTasks()`). Otherwise the task waits for the next refresh.
```

- remove the bullet that says that `POST /api/tasks/check` "exists for a caller that wants to nudge
  processing"; leave the timer bullet, which P06 replaces;
- in "Polling for Progress", replace `myTask.progressPercent` by `myTask.completionPercentage`, and replace
  "Task statuses:" with its list by: `The status is one of New, Resumed, NotStarted, Running, Paused,
  Completed and Failed.`

### 10. Documentation

- `clients/app-client/README.md`, section "API endpoints": change "four endpoints" to "these endpoints", and
  add this row after `POST /api/tasks`:

```markdown
| `POST` | `/api/tasks/check` | Run queued tasks; the client does not wait for the answer |
```

- `docs/creating-an-app.md`, replace the row "Start a background task" by:

```markdown
| Start a background task | `BackgroundTaskService.createTask(type, data)`; progress appears in the top bar. When your own endpoint creates the task, call `BackgroundTaskService.expectTaskStart()` afterwards |
```

- `docs/multi-tenancy.md`, section "Background tasks", after the paragraph that starts with "The platform
  endpoints":

```markdown
`POST /api/tasks/check` runs the queued tasks of every tenant, each in its own tenant. It returns no task data.
```

## Verify

Run the .NET block and the client block of the standard commands.

**Expected:**
- build 0 warnings; Management.Tests 97; PS.AppPlatform.Tests 312 passed, 0 skipped (8 new);
- app-client 88 passed (6 new); app-client-angular 56; app-client-react 24.

The claim is raw SQL, which the unit tests do not run. Check it on SQL Server: start SampleApp as the README
describes, then:

```bash
B=http://localhost:7071/api; H='Content-Type: application/json'
for i in 1 2 3 4 5 6; do curl -s -o /dev/null -w "%{http_code} " -X POST -H "$H" -d '{"Title":"t","Body":"a b c"}' $B/notes; done   # 200, six times
ID=$(curl -s -X POST $B/notes/wordcount | grep -oE '[0-9a-f-]{36}')
sleep 3; curl -s $B/tasks/$ID | grep -oE '"status":"[A-Za-z]+"'      # New: reading does not run it
curl -s -X POST -m 1 $B/tasks/check                                  # gives up after 1 s, as a closed tab does
sleep 1; curl -s $B/tasks/$ID | grep -oE '"(status|completionPercentage)":[^,]+'   # Running, above 0
sleep 6; curl -s $B/tasks/$ID | grep -oE '"status":"[A-Za-z]+"'      # Completed, not Failed
```

The task takes half a second per note in the database, so notes from earlier runs make it longer. If the notes
are refused, look at `samples/SampleApp/Data/Note.cs` for the names.

## Done when

- [ ] The task completes although the client that started it left.
- [ ] `grep -c "CheckAndStartTasksAsync" src/PS.AppPlatform/Endpoints/BackgroundTaskEndpoints.cs` prints 1.
- [ ] `With_signals_off_a_task_is_created_and_no_table_is_opened` passes.
- [ ] CI is green.

## Commit

```
P05: reading tasks no longer runs them (breaking); clients call tasks/check and task changes raise signals
```
