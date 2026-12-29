using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace SignalSpike;

/// <summary>What this instance did. Holds the shared loop that A2 needs, to see whether it keeps running.</summary>
public sealed class Waits
{
    private readonly object _lock = new();
    private int _active;
    private bool _looping;

    public string Instance { get; } = Guid.NewGuid().ToString("N")[..8];
    public ConcurrentDictionary<string, string> Outcomes { get; } = new();
    public int Active { get { lock (_lock) return _active; } }
    public int MaxActive { get; private set; }
    public long Ticks { get; private set; }
    public long LongestGapMs { get; private set; }

    public void Enter()
    {
        lock (_lock)
        {
            MaxActive = Math.Max(MaxActive, ++_active);
            if (_looping) return;
            _looping = true;
        }
        using (ExecutionContext.SuppressFlow()) _ = Task.Run(LoopAsync);
    }

    public void Leave() { lock (_lock) _active--; }

    private async Task LoopAsync()
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            lock (_lock) if (_active == 0) { _looping = false; return; }
            await Task.Delay(250);
            Ticks++;
            LongestGapMs = Math.Max(LongestGapMs, clock.ElapsedMilliseconds);
            clock.Restart();
        }
    }
}

public class Functions(Waits waits)
{
    [Function("Wait")]
    public async Task<IActionResult> Wait(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "api/wait")] HttpRequest req)
    {
        var id = req.Query["id"].ToString();
        var clock = Stopwatch.StartNew();
        waits.Enter();
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), req.HttpContext.RequestAborted);
            waits.Outcomes[id] = $"completed after {clock.ElapsedMilliseconds} ms";
        }
        catch (OperationCanceledException)
        {
            waits.Outcomes[id] = $"aborted after {clock.ElapsedMilliseconds} ms";
        }
        finally
        {
            waits.Leave();
        }
        return new OkObjectResult(new { waits.Instance });
    }

    [Function("Stats")]
    public IActionResult Stats(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "api/stats")] HttpRequest req) =>
        new OkObjectResult(new
        {
            waits.Instance,
            waits.Active,
            waits.MaxActive,
            waits.Ticks,
            waits.LongestGapMs,
            outcome = waits.Outcomes.GetValueOrDefault(req.Query["id"].ToString())
        });
}
