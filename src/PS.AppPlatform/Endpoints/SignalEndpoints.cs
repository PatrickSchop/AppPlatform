using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Signals;
using PS.AppPlatform.Tenancy;

namespace PS.AppPlatform.Endpoints;

/// <summary>
/// The client names topics; the tenant and user come from the request context only, and the resource of a
/// resource topic comes from the app's own resolver, never from the topic name. This endpoint must not
/// touch the database: waiting clients would keep a serverless database awake. The hub is resolved only
/// when signals are on, because it opens the table.
/// </summary>
internal sealed class SignalEndpoints(
    SignalTopicRegistry registry,
    IOptions<SignalOptions> options,
    IServiceProvider services,
    ILogger<SignalEndpoints> logger) : ISignalEndpoints
{
    private const int MaxTopics = 20;
    private const int MaxAnonymousTopics = 5;
    private const int MaxVersionLength = 64;

    public Task<IActionResult> WaitAsync(HttpRequest request, CancellationToken ct = default) =>
        WaitCoreAsync(request, ct, MaxTopics, anonymous: false);

    public Task<IActionResult> WaitAnonymousAsync(HttpRequest request, CancellationToken ct = default) =>
        WaitCoreAsync(request, ct, MaxAnonymousTopics, anonymous: true);

    private async Task<IActionResult> WaitCoreAsync(HttpRequest request, CancellationToken ct, int limit, bool anonymous)
    {
        request.HttpContext.Response.Headers.CacheControl = "no-store";

        if (!options.Value.Enabled)
        {
            return new NotFoundObjectResult(PlatformErrors.Body(
                PlatformErrors.SignalsDisabled, "This app does not use signals (setting signals:enabled)."));
        }

        var asked = new Dictionary<string, string>(StringComparer.Ordinal);
        var names = new List<string>();
        foreach (var value in request.Query["topic"])
        {
            var parts = (value ?? "").Split(':', 2);
            if (!SignalTopic.IsValidName(parts[0]) || (parts.Length == 2 && parts[1].Length > MaxVersionLength))
            {
                return InvalidTopics(limit);
            }
            if (!asked.ContainsKey(parts[0]))
            {
                names.Add(parts[0]);
            }
            asked[parts[0]] = parts.Length == 2 ? parts[1] : "";
        }
        if (asked.Count == 0 || asked.Count > limit)
        {
            return InvalidTopics(limit);
        }

        var unknown = names.Where(name => !IsAccepted(registry.Find(name), anonymous)).ToList();
        if (unknown.Count > 0)
        {
            // The names let the client drop these topics and go on with the others.
            return new BadRequestObjectResult(new { error = PlatformErrors.UnknownTopic, topics = unknown });
        }

        var mode = services.GetService(typeof(TenancyMode)) as TenancyMode? ?? TenancyMode.None;
        // The anonymous endpoint does not read the tenant context: it serves only resource topics,
        // which need no tenant.
        var context = anonymous ? null : services.GetService<ITenantContext>();
        var known = new Dictionary<SignalKey, string>();
        var resources = new List<(string Name, SignalTopic Topic, string Version)>();
        foreach (var name in names)
        {
            var version = asked[name];
            var topic = registry.Find(name)!;
            if (topic.Scope == SignalScope.Resource)
            {
                resources.Add((name, topic, version));
                continue;
            }
            if (SignalKey.Resolve(topic, mode, context?.TenantId, context?.UserId) is not SignalKey key)
            {
                return new ObjectResult(PlatformErrors.Body(PlatformErrors.Forbidden)) { StatusCode = StatusCodes.Status403Forbidden };
            }
            known[key] = version;
        }

        try
        {
            var refused = new List<string>();
            // The resolver is scoped, so it is taken from this request's scope, and only when a resource
            // topic was asked for: an app without resource topics has no resolver.
            var resolver = resources.Count > 0 ? services.GetService<ISignalResourceResolver>() : null;
            foreach (var (name, topic, version) in resources)
            {
                // One after another: the resolver may hold a DbContext, which cannot be used in parallel.
                var resourceId = resolver is null
                    ? null
                    : await resolver.ResolveAsync(request, topic, ct);
                if (SignalKey.Resolve(topic, mode, null, null, resourceId) is SignalKey key)
                {
                    known[key] = version;
                }
                else
                {
                    // Every resource topic is resolved, also after a refusal, so that the answer names
                    // every refused topic.
                    refused.Add(name);
                }
            }
            if (refused.Count > 0)
            {
                // Nothing is read from the store for a refused topic.
                return new ObjectResult(new { error = PlatformErrors.Forbidden, topics = refused })
                {
                    StatusCode = StatusCodes.Status403Forbidden
                };
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new NoContentResult(); // the client is gone; nobody reads this
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            return new NoContentResult(); // the client is gone; nobody reads this
        }
        catch (Exception ex)
        {
            // The resolver failed. Its message is never in the answer.
            logger.LogError(ex, "Error resolving a signal resource");
            return new StatusCodeResult(500);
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

    /// <summary>
    /// A signed-in client may wait for every registered topic. An anonymous client may wait only for a
    /// resource topic that allows anonymous clients; every other name gets the same answer as a name
    /// that does not exist, so that the endpoint shows nothing about which topics exist.
    /// </summary>
    private static bool IsAccepted(SignalTopic? topic, bool anonymous) =>
        topic is not null && (!anonymous || (topic.Scope == SignalScope.Resource && topic.AllowAnonymous));

    private static BadRequestObjectResult InvalidTopics(int limit) =>
        new(PlatformErrors.Body(PlatformErrors.InvalidTopics, $"Give 1 to {limit} topics as topic=name:version."));
}
