using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Signals;
using PS.AppPlatform.Tenancy;

namespace PS.AppPlatform.Endpoints;

/// <summary>
/// The client names topics; the tenant and user come from the request context only. This endpoint must
/// not touch the database: waiting clients would keep a serverless database awake. The hub is resolved only
/// when signals are on, because it opens the table.
/// </summary>
internal sealed class SignalEndpoints(
    SignalTopicRegistry registry,
    IOptions<SignalOptions> options,
    IServiceProvider services,
    ILogger<SignalEndpoints> logger) : ISignalEndpoints
{
    private const int MaxTopics = 20;
    private const int MaxVersionLength = 64;

    public async Task<IActionResult> WaitAsync(HttpRequest request, CancellationToken ct = default)
    {
        request.HttpContext.Response.Headers.CacheControl = "no-store";

        if (!options.Value.Enabled)
        {
            return new NotFoundObjectResult(PlatformErrors.Body(
                PlatformErrors.SignalsDisabled, "This app does not use signals (setting signals:enabled)."));
        }

        var asked = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var value in request.Query["topic"])
        {
            var parts = (value ?? "").Split(':', 2);
            if (!SignalTopic.IsValidName(parts[0]) || (parts.Length == 2 && parts[1].Length > MaxVersionLength))
            {
                return InvalidTopics();
            }
            asked[parts[0]] = parts.Length == 2 ? parts[1] : "";
        }
        if (asked.Count is 0 or > MaxTopics)
        {
            return InvalidTopics();
        }

        var unknown = asked.Keys.Where(name => registry.Find(name) is null).ToList();
        if (unknown.Count > 0)
        {
            // The names let the client drop these topics and go on with the others.
            return new BadRequestObjectResult(new { error = PlatformErrors.UnknownTopic, topics = unknown });
        }

        var mode = services.GetService(typeof(TenancyMode)) as TenancyMode? ?? TenancyMode.None;
        var context = services.GetService<ITenantContext>();
        var known = new Dictionary<SignalKey, string>();
        foreach (var (name, version) in asked)
        {
            if (SignalKey.Resolve(registry.Find(name)!, mode, context?.TenantId, context?.UserId) is not SignalKey key)
            {
                return new ObjectResult(PlatformErrors.Body(PlatformErrors.Forbidden)) { StatusCode = StatusCodes.Status403Forbidden };
            }
            known[key] = version;
        }

        try
        {
            var changed = await services.GetRequiredService<SignalHub>()
                .WaitAsync(known, TimeSpan.FromSeconds(options.Value.WaitSeconds), ct);
            return changed.Count == 0
                ? new NoContentResult()
                : new OkObjectResult(new { topics = changed.ToDictionary(c => c.Key.Topic, c => c.Value) });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new NoContentResult(); // the client is gone; nobody reads this
        }
        catch (SignalsUnavailableException)
        {
            // Logged by the hub. The client backs off, and the task list falls back to polling.
            return new ObjectResult(PlatformErrors.Body(PlatformErrors.SignalsUnavailable))
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error waiting for signals");
            return new StatusCodeResult(500);
        }
    }

    private static BadRequestObjectResult InvalidTopics() =>
        new(PlatformErrors.Body(PlatformErrors.InvalidTopics, "Give 1 to 20 topics as topic=name:version."));
}
