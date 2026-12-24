using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PS.AppPlatform.Data;

namespace PS.AppPlatform.Endpoints;

/// <summary>
/// The database check behind GET /api/health. The endpoint is anonymous, so the number of SQL
/// connections it opens must not follow the request rate: one probe runs at a time per instance, and
/// its result is reused (ok for 30 seconds, unavailable for 3). See docs/security.md.
/// </summary>
public sealed class DatabaseHealthProbe
{
    public static readonly TimeSpan OkTtl = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan UnavailableTtl = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<DatabaseHealthProbe> _logger;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private Task<string>? _inFlight;
    private string? _last;
    private DateTimeOffset _expires;

    public DatabaseHealthProbe(IServiceScopeFactory scopes, ILogger<DatabaseHealthProbe> logger, TimeProvider? timeProvider = null)
    {
        _scopes = scopes;
        _logger = logger;
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <summary>"ok", "unavailable", or "skipped" when the app has no database.</summary>
    public Task<string> GetStatusAsync()
    {
        lock (_gate)
        {
            if (_last != null && _time.GetUtcNow() < _expires)
            {
                return Task.FromResult(_last);
            }

            if (_inFlight is { IsCompleted: false })
            {
                return _inFlight;
            }

            var task = RunAsync();
            _inFlight = task;
            return task;
        }
    }

    private async Task<string> RunAsync()
    {
        string status;
        try
        {
            using var scope = _scopes.CreateScope();
            var migrator = scope.ServiceProvider.GetService<IDatabaseMigrator>();
            if (migrator == null)
            {
                status = "skipped";
            }
            else
            {
                // Not linked to any request: the probe is shared, so one caller's abort must not cancel it.
                using var cts = new CancellationTokenSource(ProbeTimeout);
                status = await migrator.CanConnectAsync(cts.Token) ? "ok" : "unavailable";
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Database health probe failed");
            status = "unavailable";
        }

        lock (_gate)
        {
            _last = status;
            _expires = _time.GetUtcNow() + (status == "unavailable" ? UnavailableTtl : OkTtl);
            _inFlight = null;
        }

        return status;
    }
}
