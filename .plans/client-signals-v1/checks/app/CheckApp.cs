using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using PS.AppPlatform.Tasks;

// Two additions to the generated verification app of step P10. Copied into it, never part of the platform.
namespace SignalsCheck;

/// <summary>
/// Says which instance answered, with a random id made up when it starts. Azure sends no ARRAffinity cookie on the
/// Consumption plan, and checks/latency.mjs has to know that two requests reached different instances.
/// </summary>
public sealed class CheckInstanceMiddleware : IFunctionsWorkerMiddleware
{
    private static readonly string Instance = Guid.NewGuid().ToString("N")[..8];

    public Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        if (context.GetHttpContext() is { } http) http.Response.Headers["X-Check-Instance"] = Instance;
        return next(context);
    }
}

/// <summary>A task of 20 seconds that reports its progress every second.</summary>
public sealed class SlowTaskHandler : ITaskHandler<SlowTaskData>
{
    public async Task HandleAsync(BackgroundTask task, SlowTaskData data, TaskHandlerContext context, CancellationToken ct)
    {
        for (var i = 1; i <= 20; i++)
        {
            await Task.Delay(1000, ct);
            await context.UpdateProgressAsync(i * 5);
        }
        await context.CompleteAsync();
    }
}

public sealed record SlowTaskData;
