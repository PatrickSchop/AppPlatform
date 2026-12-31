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
    /// At most 20 topics; 400 invalid_topics for a malformed or missing topic, 400 unknown_topic for a name
    /// that the app did not register.
    /// 403 { "error": "forbidden" } when a topic needs a tenant or user that the request does not have, and
    /// 403 { "error": "forbidden", "topics": [names] } when the app's resolver refuses a resource topic.
    /// </summary>
    Task<IActionResult> WaitAsync(HttpRequest request, CancellationToken ct = default);

    /// <summary>
    /// Wait until one of the resource topics changes, without signing in.
    /// GET /api/signals/anonymous/wait?topic=name:version (repeat topic; leave the version empty the first time)
    /// 200 { "topics": { "name": "version" } } with the changed topics, or 204 when nothing changed in time.
    /// 404 signals_disabled when signals are off; 503 signals_unavailable when their store cannot be reached.
    /// At most 5 topics; 400 invalid_topics for a malformed or missing topic, and 400 unknown_topic for every
    /// name that is not a resource topic which allows anonymous clients: a tenant topic and a name that does
    /// not exist get the same answer.
    /// 403 { "error": "forbidden", "topics": [names] } when the app's resolver refuses a resource topic.
    /// </summary>
    Task<IActionResult> WaitAnonymousAsync(HttpRequest request, CancellationToken ct = default);
}
