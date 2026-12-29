using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using PS.AppPlatform.Data;
using PS.AppPlatform.Tenancy;

namespace PS.AppPlatform.Tasks;

public class TaskExecutionManager<TContext> : ITaskExecutionManager
    where TContext : PlatformDbContext
{
    /// <summary>
    /// After this time a check starts no more tasks, so that a long queue does not run into the function
    /// timeout. The client asks again while tasks are queued.
    /// </summary>
    private static readonly TimeSpan RefillWindow = TimeSpan.FromMinutes(2);

    private readonly IBackgroundTaskManagementService _taskService;
    private readonly ITaskHandlerRegistry _handlerRegistry;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TaskExecutionManager<TContext>> _logger;
    private readonly IUnscopedDbContextFactory<TContext> _dbContextFactory;
    private readonly int _maxConcurrentTasks;
    private readonly int _leaseSeconds;
    private readonly ExecutionManagerIdentity _identity;
    private readonly TaskCheckGate _gate;

    public TaskExecutionManager(
        IBackgroundTaskManagementService taskService,
        ITaskHandlerRegistry handlerRegistry,
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<TaskExecutionManager<TContext>> logger,
        IUnscopedDbContextFactory<TContext> dbContextFactory,
        ExecutionManagerIdentity identity,
        TaskCheckGate gate)
    {
        _taskService = taskService;
        _handlerRegistry = handlerRegistry;
        // IServiceScopeFactory, not IServiceProvider: each task runs in a scope of its own, with
        // its own tenant, not in the scope of the request that triggered the check.
        _scopeFactory = scopeFactory;
        _logger = logger;
        _dbContextFactory = dbContextFactory;
        _identity = identity;
        _gate = gate;

        _maxConcurrentTasks = configuration.GetValue("backgroundTasks:maxConcurrentTasks", 4);
        _leaseSeconds = configuration.GetValue("backgroundTasks:leaseSeconds", 300);

        _logger.LogInformation("TaskExecutionManager initialized with ID {ExecutionManagerId}", _identity.Id);
    }

    /// <summary>
    /// Runs queued tasks and returns when they have finished. Awaited, not detached: a detached task
    /// raced against the end of the triggering invocation and could stall before it started.
    /// </summary>
    public async Task CheckAndStartTasksAsync(CancellationToken ct = default)
    {
        await ClaimAndRunAsync(Stopwatch.StartNew(), ct);
    }

    private async Task ClaimAndRunAsync(Stopwatch elapsed, CancellationToken ct)
    {
        List<BackgroundTask> claimedTasks;
        try
        {
            // The gate covers the claim only. A second check on this instance can then start new
            // tasks in the free slots while earlier tasks still run.
            using (await _gate.AcquireAsync(ct))
            {
                claimedTasks = await ClaimTasksAsync(ct);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error checking and starting tasks");
            return;
        }

        await Task.WhenAll(claimedTasks.Select(async task =>
        {
            await ExecuteTaskAsync(task, ct);
            if (elapsed.Elapsed < RefillWindow)
            {
                await ClaimAndRunAsync(elapsed, ct); // this task's slot is free for the next one
            }
        }));
    }

    /// <summary>Takes over expired leases and claims tasks for the free slots. Virtual for tests: it needs SQL Server.</summary>
    internal virtual async Task<List<BackgroundTask>> ClaimTasksAsync(CancellationToken ct)
    {
        using var context = await _dbContextFactory.CreateDbContextAsync(ct);

        var strategy = context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await ReclaimExpiredLeasesAsync(context, ct);
            return await ClaimAndUpdateTasksAsync(context, ct);
        });
    }

    private async Task ReclaimExpiredLeasesAsync(TContext context, CancellationToken ct = default)
    {
        var reclaimedCount = await context.Database.ExecuteSqlInterpolatedAsync(
            $@"UPDATE [dbo].[BackgroundTasks]
               SET [Status]             = {(int)BackgroundTaskStatus.Resumed},
                   [ExecutionManagerId] = NULL,
                   [LeaseExpiresUtc]    = NULL,
                   [StatusMessage]      = 'Reclaimed after the owning worker stopped responding.',
                   [UpdatedDate]        = GETUTCDATE()
               WHERE [Status] IN ({(int)BackgroundTaskStatus.NotStarted}, {(int)BackgroundTaskStatus.Running})
                 AND [LeaseExpiresUtc] IS NOT NULL
                 AND [LeaseExpiresUtc] < GETUTCDATE()", ct);

        if (reclaimedCount > 0)
        {
            _logger.LogInformation("Reclaimed {Count} expired leases", reclaimedCount);
        }
    }

    private async Task<List<BackgroundTask>> ClaimAndUpdateTasksAsync(TContext context, CancellationToken ct = default)
    {
        FormattableString sql = $@"
DECLARE @ExecutionManagerId UNIQUEIDENTIFIER = {_identity.Id:D};
DECLARE @MaxConcurrentTasks INT = {_maxConcurrentTasks};
DECLARE @LeaseSeconds INT = {_leaseSeconds};
DECLARE @UtcNow DATETIME2 = GETUTCDATE();

-- Calculate running count and available slots
DECLARE @RunningCount INT = (
    SELECT COUNT(*)
    FROM [dbo].[BackgroundTasks]
    WHERE [ExecutionManagerId] = @ExecutionManagerId
    AND [Status] IN ({(int)BackgroundTaskStatus.NotStarted}, {(int)BackgroundTaskStatus.Running})
);

DECLARE @AvailableSlots INT = @MaxConcurrentTasks - @RunningCount;

-- If no slots available, return empty set
IF @AvailableSlots <= 0
BEGIN
    SELECT TOP 0 * FROM [dbo].[BackgroundTasks];
END
ELSE
BEGIN
    -- Atomically update and return the claimed tasks in a single operation
    UPDATE [dbo].[BackgroundTasks]
    SET
        [Status] = {(int)BackgroundTaskStatus.NotStarted},
        [ExecutionManagerId] = @ExecutionManagerId,
        [UpdatedDate] = @UtcNow,
        [LeaseExpiresUtc] = DATEADD(second, @LeaseSeconds, @UtcNow),
        [StartedDate] = CASE WHEN [Status] = {(int)BackgroundTaskStatus.New} THEN @UtcNow ELSE [StartedDate] END
    OUTPUT INSERTED.*
    FROM (
        SELECT TOP (@AvailableSlots)
            [Id]
        FROM [dbo].[BackgroundTasks] WITH (UPDLOCK, ROWLOCK)
        WHERE [Status] IN ({(int)BackgroundTaskStatus.Resumed}, {(int)BackgroundTaskStatus.New})
        ORDER BY CASE WHEN [Status] = {(int)BackgroundTaskStatus.Resumed} THEN 0 ELSE 1 END,
                 [CreatedDate]
    ) AS TasksToClaim
    WHERE [dbo].[BackgroundTasks].[Id] = TasksToClaim.[Id];
END;";

        // IgnoreQueryFilters: BackgroundTask's tenant filter would otherwise force EF to
        // compose a WHERE clause around this raw SQL, which fails because the SQL is a
        // multi-statement batch (DECLARE/IF/UPDATE), not a single composable SELECT. This
        // context already comes from the unscoped factory, so the filter would be a no-op
        // at runtime anyway -- claiming legitimately spans every tenant.
        var claimedTasks = await context.BackgroundTasks
            .FromSqlInterpolated(sql)
            .IgnoreQueryFilters()
            .ToListAsync(ct);

        if (claimedTasks.Count > 0)
        {
            _logger.LogInformation("Claimed {Count} tasks for ExecutionManager {ExecutionManagerId}", claimedTasks.Count, _identity.Id);
        }
        else
        {
            _logger.LogDebug("No tasks available to claim for ExecutionManager {ExecutionManagerId}", _identity.Id);
        }

        return claimedTasks;
    }

    internal async Task ExecuteTaskInternalAsync(BackgroundTask task, CancellationToken ct = default)
    {
        await ExecuteTaskAsync(task, ct);
    }

    private async Task<BackgroundTask?> GetTaskAsync(Guid taskId, CancellationToken ct)
    {
        using var context = await _dbContextFactory.CreateDbContextAsync(ct);
        return await context.BackgroundTasks.FirstOrDefaultAsync(t => t.Id == taskId, ct);
    }

    private async Task ExecuteTaskAsync(BackgroundTask task, CancellationToken ct = default)
    {
        try
        {
            await _taskService.UpdateStatusAsync(task.Id, BackgroundTaskStatus.Running);

            // Unscoped: this execution manager's own scope has no request tenant, and it may be
            // running tasks for several tenants concurrently, so it cannot use the tenant-scoped
            // IBackgroundTaskService reads here.
            var currentTask = await GetTaskAsync(task.Id, ct);
            if (currentTask == null)
            {
                _logger.LogError("Task {TaskId} not found after transition to Running", task.Id);
                await _taskService.UpdateStatusAsync(task.Id, BackgroundTaskStatus.Failed, "Task ID not found");
                return;
            }

            _logger.LogInformation("Executing task {TaskId} of type {TaskType}", currentTask.Id, currentTask.TaskType);

            var handlerType = _handlerRegistry.GetHandlerType(currentTask.TaskType);
            if (handlerType == null)
            {
                _logger.LogError("Handler type not found for task type {TaskType}", currentTask.TaskType);
                await _taskService.UpdateStatusAsync(currentTask.Id, BackgroundTaskStatus.Failed, $"No handler found for task type '{currentTask.TaskType}'");
                return;
            }

            var handlerInterfaceType = handlerType.GetInterface("ITaskHandler`1");
            if (handlerInterfaceType == null)
            {
                _logger.LogError("Handler type {HandlerType} does not implement ITaskHandler<T>", handlerType.Name);
                await _taskService.UpdateStatusAsync(currentTask.Id, BackgroundTaskStatus.Failed, "Invalid handler type");
                return;
            }

            var taskDataType = handlerInterfaceType.GetGenericArguments()[0];

            object? taskData;
            try
            {
                taskData = JsonSerializer.Deserialize(currentTask.TaskData, taskDataType);
                if (taskData == null)
                {
                    _logger.LogError("Failed to deserialize task data for task {TaskId}", currentTask.Id);
                    await _taskService.UpdateStatusAsync(currentTask.Id, BackgroundTaskStatus.Failed, "Invalid task data");
                    return;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deserializing task data for task {TaskId}", currentTask.Id);
                await _taskService.UpdateStatusAsync(currentTask.Id, BackgroundTaskStatus.Failed, "Could not load task data");
                return;
            }

            await using var scope = _scopeFactory.CreateAsyncScope();

            // A per-task scope, so a fresh, unresolved TenantContext can be set to this task's
            // tenant without colliding with other tasks the same execution manager runs at once.
            // A task with no tenant runs with an unresolved context: filtered queries fail
            // closed, and the handler must use the unscoped factory deliberately.
            if (currentTask.TenantId is Guid tid)
            {
                scope.ServiceProvider.GetService<TenantContext>()?.SetSystem(tid);
            }

            var handler = scope.ServiceProvider.GetService(handlerType);
            if (handler == null)
            {
                _logger.LogError("Handler {HandlerType} not registered in DI", handlerType.Name);
                await _taskService.UpdateStatusAsync(currentTask.Id, BackgroundTaskStatus.Failed, "No handler registered");
                return;
            }

            var context = new TaskHandlerContext(_taskService, currentTask.Id, currentTask.TenantId);

            var handleMethod = handlerInterfaceType.GetMethod("HandleAsync");
            if (handleMethod == null)
            {
                _logger.LogError("HandleAsync method not found on handler {HandlerType}", handlerType.Name);
                await _taskService.UpdateStatusAsync(currentTask.Id, BackgroundTaskStatus.Failed, "Invalid handler");
                return;
            }

            using var cancellationTokenSource = new CancellationTokenSource();
            var cancellationToken = cancellationTokenSource.Token;

            try
            {
                var handleTask = (Task)handleMethod.Invoke(handler, new[] { currentTask, taskData, context, cancellationToken })!;
                await handleTask;

                if (context.WasEndedWithoutCompleting())
                {
                    _logger.LogInformation("Task {TaskId} ended without completing as requested by handler", currentTask.Id);
                    return;
                }

                var updatedTask = await GetTaskAsync(currentTask.Id, ct);
                if (updatedTask != null && updatedTask.Status != BackgroundTaskStatus.Completed)
                {
                    _logger.LogWarning("Task {TaskId} completed but status was not set to Completed, setting to Failed", currentTask.Id);
                    await _taskService.UpdateStatusAsync(currentTask.Id, BackgroundTaskStatus.Failed, "Task ended without completing");
                }
                else
                {
                    _logger.LogInformation("Task {TaskId} completed successfully", currentTask.Id);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error executing task {TaskId}", currentTask.Id);
                await _taskService.UpdateStatusAsync(currentTask.Id, BackgroundTaskStatus.Failed, "An error occurred while executing the task");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in task execution for task {TaskId}", task.Id);
            try
            {
                await _taskService.UpdateStatusAsync(task.Id, BackgroundTaskStatus.Failed, "Unable to execute the task");
            }
            catch (Exception updateEx)
            {
                _logger.LogError(updateEx, "Error updating task status to Failed for task {TaskId}", task.Id);
            }
        }
    }
}

