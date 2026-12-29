# Step P03: `GET /api/signals/wait`, with scoping, and the state in `/configuration.json`

**Depends on:** P02.
**Container plan:** D3, D4, D8, A3.
**Start patch:** `runs/P03/start.patch`, the tested code of this step. Apply it, then complete and test it; do not type the
code below again. It covers the code and the tests. The documentation and the change to `templates/test-template.sh` are not in it.
**Planner:** not needed.
**Approval needed:** no.

## Goal

A client can wait for the topics that the app registered (`AddSignalTopic`, P02) over HTTP. The client sends only
names and versions; the tenant and user come from the request context. Tests prove that nobody can listen to
another tenant or user. `/configuration.json` always says whether signals are on:
`"signals": { "enabled": false }`.

Contract: `GET /api/signals/wait?topic=notes:<version>&topic=tasks:<version>`, with an empty version the
first time. Answers:

| Status | Body | When |
|---|---|---|
| 200 | `{ "topics": { "notes": "<version>" } }` | the topics that changed |
| 204 | none | nothing changed in 30 seconds |
| 400 | `{ "error": "invalid_topics", ... }` | none, more than 20, or malformed |
| 400 | `{ "error": "unknown_topic", "topics": ["x"] }` | not registered |
| 403 | `{ "error": "forbidden" }` | the scope needs a tenant or user that is not there |
| 404 | `{ "error": "signals_disabled", ... }` | signals are off (D8). Checked first, and no table client is created |
| 503 | `{ "error": "signals_unavailable" }` | the table cannot be reached (D8), at the start of the wait or during it |

The endpoint must never touch SQL: waiting clients would keep a serverless database awake.

**Do not rename the function `GetSignals`.** `StaticContent` has the catch-all route `{*path}`, and the Functions host
gives it precedence over a GET function whose name sorts after `StaticContent`. As `WaitForSignals` the endpoint answered
with the front-end's HTML page, status 200, while all unit tests passed. Found by running two local hosts.

## Risks

None.

## Files

| File | Change |
|---|---|
| `src/PS.AppPlatform/Endpoints/ConfigurationEndpoints.cs` | publishes `signals.enabled` |
| `src/PS.AppPlatform/Endpoints/ISignalEndpoints.cs`, `SignalEndpoints.cs` | new |
| `src/PS.AppPlatform/Endpoints/EndpointsServiceBuilder.cs`, `PlatformErrors.cs` | registration; four codes |
| `src/PS.AppPlatform.Functions/endpoints/SignalFunctions.cs` | new shim |
| `src/PS.AppPlatform.Functions/README.md` | list the function |
| `docs/multi-tenancy.md`, `docs/creating-an-app.md` | `signals` in `/configuration.json` |
| `templates/test-template.sh` | check that generated apps have it |
| `tests/PS.AppPlatform.Tests/SignalEndpointTests.cs` | new |

## Tasks

### 1. `src/PS.AppPlatform/Endpoints/ConfigurationEndpoints.cs`

In `GetWebAppConfigurationAsync`, directly before `return Task.FromResult<IActionResult>(new OkObjectResult(result));`:

```csharp
            // Tells the client whether it may wait for signals. Only this value: the other settings are private.
            if (result.ContainsKey("signals"))
            {
                _logger.LogWarning("webApp:signals is reserved by the platform and will be overwritten");
            }

            result["signals"] = new Dictionary<string, object>
            {
                ["enabled"] = _configuration.GetValue<bool>("signals:enabled")
            };

```

### 2. Error codes

In `src/PS.AppPlatform/Endpoints/PlatformErrors.cs`, after the "Background tasks" constants:

```csharp
    // Signals
    public const string InvalidTopics = "invalid_topics";
    public const string UnknownTopic = "unknown_topic";
    public const string SignalsDisabled = "signals_disabled";
    public const string SignalsUnavailable = "signals_unavailable";
```

### 3. The endpoint

`src/PS.AppPlatform/Endpoints/ISignalEndpoints.cs` (new):

```csharp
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
```

`src/PS.AppPlatform/Endpoints/SignalEndpoints.cs` (new):

```csharp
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
public sealed class SignalEndpoints(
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
```

In `EndpointsServiceBuilder.AddEndpointServices`, after the `IStaticContentEndpoints` line:

```csharp
        services.AddScoped<ISignalEndpoints, SignalEndpoints>();
```

### 4. `src/PS.AppPlatform.Functions/endpoints/SignalFunctions.cs` (new)

```csharp
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using PS.AppPlatform.Endpoints;

namespace PS.AppPlatform.Generated;

public class SignalFunctions(ISignalEndpoints inner)
{
    [Function("GetSignals")]
    [Authorize]
    public Task<IActionResult> Wait(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/signals/wait")] HttpRequest req)
        => inner.WaitAsync(req, req.HttpContext.RequestAborted);
}
```

Plain `[Authorize]`: the same sign-in, role and tenant check as other endpoints. Do not add
`[TenantOptional]` or a policy.

In `src/PS.AppPlatform.Functions/README.md`, under "What's included", after the background task line:

```markdown
- `GetSignals`: long polling for signals (`GET /api/signals/wait`)
```

### 5. Documentation

`docs/multi-tenancy.md`, at the end of the section "### `/configuration.json`":

```markdown
The platform also adds `"signals": { "enabled": true | false }`, in every mode. That key is reserved too.
```

`docs/creating-an-app.md`, after the paragraph that starts with "You do not set `webApp:tenancy`":

```markdown
The same goes for `webApp:signals`: it tells the client whether the app uses signals (`signals:enabled`).
```

### 6. `templates/test-template.sh`

After the line `[ -n "$metadata" ] || fail "no functions.metadata for $tenancy"`:

```bash
  has "$metadata" GetSignals
```

### 7. `tests/PS.AppPlatform.Tests/SignalEndpointTests.cs` (new)

```csharp
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Endpoints;
using PS.AppPlatform.Signals;
using PS.AppPlatform.Tenancy;
using Xunit;

namespace PS.AppPlatform.Tests;

public class SignalEndpointTests
{
    private static readonly SignalTopic Notes = new("notes", SignalScope.Tenant);
    private static readonly SignalTopic Mine = new("mine", SignalScope.User);
    private static readonly SignalTopic All = new("all", SignalScope.App);
    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid TenantB = Guid.NewGuid();
    private static readonly Guid UserA = Guid.NewGuid();
    private static readonly Guid UserB = Guid.NewGuid();

    private static ServiceProvider Host(TenancyMode mode, params SignalTopic[] topics) =>
        Host(new MemorySignalTransport(), mode, topics);

    private static ServiceProvider Host(ISignalTransport transport, TenancyMode mode, params SignalTopic[] topics)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(typeof(TenancyMode), mode);
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<ISignalEndpoints, SignalEndpoints>();
        new SignalsServiceBuilder().BuildServices(services, new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DEV_ENVIRONMENT"] = "development",
                ["signals:enabled"] = "true",
                ["signals:connectionString"] = "UseDevelopmentStorage=true",
                ["signals:waitSeconds"] = "1"
            }).Build());
        services.AddSingleton(transport);
        foreach (var topic in topics) services.AddSignalTopic(topic);
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static ServiceProvider MultiHost() => Host(TenancyMode.Multi, Notes, Mine, All);

    private static async Task<(int Status, JsonElement Body)> Wait(
        ServiceProvider host, string query, Guid? tenantId, Guid? userId, CancellationToken ct = default)
    {
        await using var scope = host.CreateAsyncScope();
        if (tenantId is Guid t) scope.ServiceProvider.GetRequiredService<TenantContext>().Set(userId!.Value, t, [], []);
        var http = new DefaultHttpContext();
        http.Request.QueryString = new QueryString(query);

        var result = await scope.ServiceProvider.GetRequiredService<ISignalEndpoints>().WaitAsync(http.Request, ct);

        Assert.Equal("no-store", http.Response.Headers.CacheControl.ToString());
        return result switch
        {
            ObjectResult o => (o.StatusCode ?? 200, JsonSerializer.SerializeToElement(o.Value)),
            StatusCodeResult s => (s.StatusCode, default),
            _ => throw new InvalidOperationException(result.GetType().Name)
        };
    }

    private static async Task Raise(ServiceProvider host, SignalTopic topic, SignalTarget target)
    {
        await using var scope = host.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ISignalPublisher>().RaiseAsync(topic, target);
    }

    [Fact]
    public async Task First_wait_answers_at_once_with_the_current_version_and_the_next_one_waits()
    {
        await using var host = MultiHost();

        var (status, body) = await Wait(host, "?topic=notes:&topic=all", TenantA, UserA);
        Assert.Equal(200, status);
        Assert.Equal("0", body.GetProperty("topics").GetProperty("notes").GetString());
        Assert.Equal("0", body.GetProperty("topics").GetProperty("all").GetString());

        (status, _) = await Wait(host, "?topic=notes:0&topic=all:0", TenantA, UserA);
        Assert.Equal(204, status);
    }

    [Fact]
    public async Task A_change_answers_with_the_changed_topic_only()
    {
        await using var host = MultiHost();
        var wait = Wait(host, "?topic=notes:0&topic=all:0", TenantA, UserA);

        await Raise(host, Notes, SignalTarget.Tenant(TenantA));

        var (status, body) = await wait;
        Assert.Equal(200, status);
        Assert.Equal("notes", Assert.Single(body.GetProperty("topics").EnumerateObject()).Name);
    }

    [Fact]
    public async Task A_client_never_hears_another_tenant()
    {
        await using var host = MultiHost();
        var wait = Wait(host, "?topic=notes:0", TenantB, UserB);
        await Raise(host, Notes, SignalTarget.Tenant(TenantA));
        Assert.Equal(204, (await wait).Status);
    }

    [Fact]
    public async Task A_client_never_hears_another_user_of_the_same_tenant()
    {
        await using var host = MultiHost();
        var wait = Wait(host, "?topic=mine:0", TenantA, UserB);
        await Raise(host, Mine, SignalTarget.User(UserA));
        Assert.Equal(204, (await wait).Status);
    }

    [Theory]
    [InlineData("?topic=notes:0&tenant={0}")]
    [InlineData("?topic=notes:0&tenantId={0}&partition=tenant-{0}")]
    public async Task A_tenant_in_the_query_changes_nothing(string query)
    {
        await using var host = MultiHost();
        var wait = Wait(host, string.Format(query, TenantA.ToString("N")), TenantB, UserB);
        await Raise(host, Notes, SignalTarget.Tenant(TenantA));
        Assert.Equal(204, (await wait).Status);
    }

    [Fact]
    public async Task Unknown_topic_is_refused_and_named()
    {
        await using var host = MultiHost();
        var (status, body) = await Wait(host, "?topic=notes:0&topic=secret:0", TenantA, UserA);
        Assert.Equal(400, status);
        Assert.Equal("unknown_topic", body.GetProperty("error").GetString());
        Assert.Equal("secret", Assert.Single(body.GetProperty("topics").EnumerateArray()).GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("?topic=")]
    [InlineData("?topic=tenant-1/notes:0")]
    [InlineData("?topic=notes:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task Malformed_topics_are_refused(string query)
    {
        await using var host = MultiHost();
        var (status, body) = await Wait(host, query, TenantA, UserA);
        Assert.Equal(400, status);
        Assert.Equal("invalid_topics", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task More_than_20_topics_are_refused()
    {
        await using var host = MultiHost();
        var query = "?" + string.Join('&', Enumerable.Range(0, 21).Select(i => $"topic=t{i}:0"));
        Assert.Equal(400, (await Wait(host, query, TenantA, UserA)).Status);
    }

    [Fact]
    public async Task Tenant_topic_without_a_resolved_tenant_is_forbidden()
    {
        await using var host = MultiHost();
        Assert.Equal(403, (await Wait(host, "?topic=notes:0", null, null)).Status);
    }

    [Fact]
    public async Task Without_tenancy_a_tenant_topic_works_app_wide()
    {
        await using var host = Host(TenancyMode.None, Notes);
        Assert.Equal(200, (await Wait(host, "?topic=notes:", null, null)).Status);
    }

    [Fact]
    public async Task A_client_that_leaves_ends_its_wait()
    {
        await using var host = MultiHost();
        using var cts = new CancellationTokenSource(100);
        Assert.Equal(204, (await Wait(host, "?topic=notes:0", TenantA, UserA, cts.Token)).Status);
        Assert.Equal(0, host.GetRequiredService<SignalHub>().WaiterCount);
    }

    [Fact]
    public async Task Unreachable_store_answers_503()
    {
        await using var host = Host(new MemorySignalTransport { Down = true }, TenancyMode.Multi, Notes);
        var (status, body) = await Wait(host, "?topic=notes:0", TenantA, UserA);
        Assert.Equal(503, status);
        Assert.Equal("signals_unavailable", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Off_answers_404_and_opens_no_table()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ISignalEndpoints, SignalEndpoints>();
        new SignalsServiceBuilder().BuildServices(services, new ConfigurationBuilder().Build());
        services.AddSingleton(typeof(TenancyMode), TenancyMode.None);
        services.AddSingleton<ISignalTransport>(_ => throw new InvalidOperationException("a table was opened"));
        await using var host = services.BuildServiceProvider(validateScopes: true);

        var (status, body) = await Wait(host, "?topic=notes:0", null, null);

        Assert.Equal(404, status);
        Assert.Equal("signals_disabled", body.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    public async Task Configuration_tells_the_client_whether_signals_are_on(string? setting, bool expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["signals:enabled"] = setting,
            ["signals:tableServiceUri"] = "https://x.table.core.windows.net",
            ["webApp:signals"] = "reserved, so overwritten"
        }).Build();
        var endpoints = new ConfigurationEndpoints(
            NullLogger<ConfigurationEndpoints>.Instance, configuration, TenancyMode.None, Options.Create(new TenancyOptions()));

        var result = await endpoints.GetWebAppConfigurationAsync(new DefaultHttpContext().Request);

        var signals = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value).GetProperty("signals");
        Assert.Equal(expected, signals.GetProperty("enabled").GetBoolean());
        Assert.Single(signals.EnumerateObject()); // the storage address stays private
    }
}
```

## Verify

Run the .NET block of the standard commands, then:

```bash
grep -c '"name": "GetSignals"' samples/SampleApp/bin/Release/net10.0/functions.metadata   # prints 1
grep -nE "DbContext|IBackgroundTask" src/PS.AppPlatform/Endpoints/SignalEndpoints.cs         # prints nothing
bash templates/test-template.sh | tail -1    # prints: All tenancy variants and the Angular front-end are as expected.
```

**Expected:**
- build: 0 warnings;
- Management.Tests: 97 passed. `FunctionPolicyTests` must pass unchanged: the new function has no opt-out;
- PS.AppPlatform.Tests: 304 passed, 0 skipped (21 new).

## Done when

- [ ] `A_client_never_hears_another_tenant`, `A_client_never_hears_another_user_of_the_same_tenant` and
      `A_tenant_in_the_query_changes_nothing` pass.
- [ ] `Off_answers_404_and_opens_no_table`, `Unreachable_store_answers_503` and
      `Configuration_tells_the_client_whether_signals_are_on` pass.
- [ ] `Failed_poll_does_not_end_the_wait_of_a_client_that_came_later` passes: a failed poll ends only the waits
      that were there when it began (repair of `SignalHub` from P02).
- [ ] CI is green, including the template job.

## Commit

```
P03: GET /api/signals/wait, scoped by the server; configuration.json says whether signals are on
```
