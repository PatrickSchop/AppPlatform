using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace PS.AppPlatform.Endpoints;

/// <summary>Long polling for signals.</summary>
public interface ISignalEndpoints
{
    /// <summary>
    /// Wait until one of the topics changes.
    /// GET /api/signals/wait?topic=name:version (repeat topic; leave the version empty the first time)
    /// 200 { "topics": { "name": "version" } } with the changed topics, or 204 when nothing changed in time.
    /// 404 signals_disabled when signals are off; 503 signals_unavailable when their store cannot be reached.
    /// </summary>
    Task<IActionResult> WaitAsync(HttpRequest request, CancellationToken ct = default);
}
