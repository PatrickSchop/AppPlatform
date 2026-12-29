# Step P02: signal contracts, the on/off setting and the table transport

**Depends on:** P01b (and P01, with D3 confirmed).
**Container plan:** D1, D2, D8, A1, A2.
**Start patch:** `runs/P02/start.patch`, the tested code of this step. Apply it, then complete and test it; do not type the
code below again. Two files are not in it: add the `Azure.Data.Tables` line to `Directory.Packages.props` (task 1) and the
Azurite step to `.github/workflows/ci.yaml` (task 7).
**Planner:** not needed.
**Approval needed:** no.

## Goal

Back-end code can say "topic X changed" with `ISignalPublisher`. Clients waiting on the same instance are
woken directly; other instances see it through one Azure Storage table, polled only while a client waits.
The HTTP endpoint comes in P03.

Signals are off unless `signals:enabled` is `true`, and never half on (D8):

| Situation | Behaviour | Test |
|---|---|---|
| Off, no topics registered | the host starts; raising does nothing and creates no table client | `Off_without_topics_starts_and_raising_opens_no_table` |
| Off, but the app registers a topic | the host does not start; the error names the topic and the setting | `Off_with_a_topic_does_not_start_and_names_the_topic_and_the_setting` |
| On, storage setting missing or invalid | the host does not start; the error names the setting | `On_with_missing_or_invalid_settings_does_not_start_and_names_the_setting` |
| On, table unreachable at run time | raising logs an error and does not throw; a wait ends with `SignalsUnavailableException`, which P03 answers with 503 | `Unreachable_store_logs_an_error_without_failing_the_caller`, `Unreachable_store_ends_a_wait_with_an_error` |
| `--migrate` and other commands | no check runs: `PlatformCommandLine` does not load the signal services | `Command_runs_such_as_migrate_have_no_signal_checks` |

How it works: every scoped topic has a random version. A waiter registers with the versions it knows and
then compares them with the stored ones, so a change between two waits is found. One loop per instance
reads a single marker row every 250 ms; only when that row changed does it read the topics somebody waits
for. The writer stores the topic first and the marker second. Do not change either order. Clients on the same
instance are woken only after a successful write.

## Risks

None.

## Files

| File | Change |
|---|---|
| `Directory.Packages.props`, `src/PS.AppPlatform/PS.AppPlatform.csproj` | package `Azure.Data.Tables` |
| `src/PS.AppPlatform/Signals/*.cs` | new: ten files, below |
| `tests/PS.AppPlatform.Tests/AzuriteFactAttribute.cs`, `MemorySignalTransport.cs`, `SignalTests.cs` | new |
| `.github/workflows/ci.yaml` | starts Azurite before the .NET tests |

## Tasks

### 1. The package

In `Directory.Packages.props`, after the `Azure.Storage.Blobs` line:

```xml
    <PackageVersion Include="Azure.Data.Tables" Version="12.11.0" />
```

In `src/PS.AppPlatform/PS.AppPlatform.csproj`, after the `Azure.Storage.Blobs` line:

```xml
    <PackageReference Include="Azure.Data.Tables" />
```

### 2. Contracts

`src/PS.AppPlatform/Signals/SignalTopic.cs` (new):

```csharp
namespace PS.AppPlatform.Signals;

/// <summary>Who shares one version of a topic, and so who is told when it changes.</summary>
public enum SignalScope
{
    /// <summary>Everyone who uses the app.</summary>
    App,
    /// <summary>The members of one tenant. In TenancyMode.None there are no tenants: the same as App.</summary>
    Tenant,
    /// <summary>One registered user. Needs TenancyMode.Single or Multi.</summary>
    User
}

/// <summary>
/// Something a front-end can wait for. The name is what the client sends; the scope decides, on the
/// server, whose changes it hears about.
/// </summary>
public sealed record SignalTopic
{
    public SignalTopic(string name, SignalScope scope)
    {
        if (!IsValidName(name))
        {
            throw new ArgumentException(
                $"'{name}' is not a valid topic name: use 1 to 50 lowercase letters, digits and dashes, starting with a letter.",
                nameof(name));
        }

        Name = name;
        Scope = scope;
    }

    public string Name { get; }
    public SignalScope Scope { get; }

    internal static bool IsValidName(string? name) =>
        name is { Length: > 0 and <= 50 }
        && name[0] is >= 'a' and <= 'z'
        && name.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
}

/// <summary>Names the tenant or user of a signal, for code that runs without a request (background work).</summary>
public sealed record SignalTarget
{
    private SignalTarget(SignalScope scope, Guid id) => (Scope, Id) = (scope, id);

    internal SignalScope Scope { get; }
    internal Guid Id { get; }

    public static SignalTarget Tenant(Guid tenantId) => new(SignalScope.Tenant, tenantId);
    public static SignalTarget User(Guid userId) => new(SignalScope.User, userId);
}
```

`src/PS.AppPlatform/Signals/ISignalPublisher.cs` (new):

```csharp
namespace PS.AppPlatform.Signals;

/// <summary>
/// Tells waiting front-ends that a topic changed. Call it after the database commit. A signal carries
/// no data: the client reads the change through the normal, authorized endpoint. Neither method throws;
/// a failure is logged, and clients then see the change at their next slow refresh. When signals are off
/// (signals:enabled) they do nothing.
/// </summary>
public interface ISignalPublisher
{
    /// <summary>Raises the topic for the current request's tenant or user.</summary>
    Task RaiseAsync(SignalTopic topic, CancellationToken ct = default);

    /// <summary>Raises the topic for a named tenant or user.</summary>
    Task RaiseAsync(SignalTopic topic, SignalTarget target, CancellationToken ct = default);
}
```

`src/PS.AppPlatform/Signals/SignalKey.cs` (new):

```csharp
using PS.AppPlatform.Tenancy;

namespace PS.AppPlatform.Signals;

/// <summary>One scoped topic: the unit that has a version. Maps to the partition and row key of the table.</summary>
public readonly record struct SignalKey(string Partition, string Topic)
{
    /// <summary>
    /// The key of a topic, or null when the scope needs a tenant or user that is not there. Callers must
    /// treat null as "nobody", never as "everybody".
    /// </summary>
    internal static SignalKey? Resolve(SignalTopic topic, TenancyMode mode, Guid? tenantId, Guid? userId) =>
        topic.Scope switch
        {
            SignalScope.App => new SignalKey("app", topic.Name),
            SignalScope.Tenant when mode == TenancyMode.None => new SignalKey("app", topic.Name),
            SignalScope.Tenant when tenantId is Guid t => new SignalKey($"tenant-{t:N}", topic.Name),
            SignalScope.User when mode != TenancyMode.None && userId is Guid u => new SignalKey($"user-{u:N}", topic.Name),
            _ => null
        };
}
```

`src/PS.AppPlatform/Signals/SignalOptions.cs` (new):

```csharp
namespace PS.AppPlatform.Signals;

/// <summary>The "signals" configuration section. Off unless the app turns it on, and then storage is required.</summary>
public sealed class SignalOptions
{
    public const string SectionName = "signals";

    /// <summary>Whether this app uses signals. When false, the other settings are ignored.</summary>
    public bool Enabled { get; set; }

    /// <summary>For example https://myappstorage.table.core.windows.net. Read with the app's identity.</summary>
    public string? TableServiceUri { get; set; }

    /// <summary>Local development only: "UseDevelopmentStorage=true" for Azurite.</summary>
    public string? ConnectionString { get; set; }

    public string TableName { get; set; } = "signals";

    /// <summary>How often an instance with a waiting client looks for signals from other instances.</summary>
    public int PollIntervalMs { get; set; } = 250;

    /// <summary>How long one request waits before it answers "nothing changed".</summary>
    public int WaitSeconds { get; set; } = 30;

    internal static IEnumerable<string> Validate(SignalOptions o, bool isDevelopment)
    {
        if (!o.Enabled)
            yield break;
        if (string.IsNullOrEmpty(o.TableServiceUri) && string.IsNullOrEmpty(o.ConnectionString))
            yield return "signals:enabled is true, so signals:tableServiceUri is required (in development: signals:connectionString).";
        if (!string.IsNullOrEmpty(o.TableServiceUri)
            && !(Uri.TryCreate(o.TableServiceUri, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps))
            yield return "tableServiceUri must be an absolute https URL.";
        if (!string.IsNullOrEmpty(o.ConnectionString) && !isDevelopment)
            yield return "connectionString is for local development only; use tableServiceUri with the app's identity.";
        if (!string.IsNullOrEmpty(o.ConnectionString) && !string.IsNullOrEmpty(o.TableServiceUri))
            yield return "set tableServiceUri or connectionString, not both.";
        if (string.IsNullOrWhiteSpace(o.TableName))
            yield return "tableName is required.";
        if (o.PollIntervalMs is < 50 or > 10_000)
            yield return "pollIntervalMs must be between 50 and 10000.";
        if (o.WaitSeconds is < 1 or > 60)
            yield return "waitSeconds must be between 1 and 60.";
    }
}
```

### 3. The transport

`src/PS.AppPlatform/Signals/ISignalTransport.cs` (new):

```csharp
namespace PS.AppPlatform.Signals;

/// <summary>
/// Where versions are kept, so that every instance of the app sees them. A singleton: implementations
/// must not use services that belong to one request.
/// </summary>
public interface ISignalTransport
{
    /// <summary>Stores the topic's new version first, then marks that something changed.</summary>
    Task PublishAsync(SignalKey key, string version, CancellationToken ct);

    /// <summary>A value that differs after every <see cref="PublishAsync"/>; null when nothing was ever published.</summary>
    Task<string?> ReadChangeMarkerAsync(CancellationToken ct);

    /// <summary>The current versions. A topic that was never raised has <see cref="SignalHub.NeverRaised"/>.</summary>
    Task<IReadOnlyDictionary<SignalKey, string>> ReadVersionsAsync(IReadOnlyCollection<SignalKey> keys, CancellationToken ct);
}
```

`src/PS.AppPlatform/Signals/TableSignalTransport.cs` (new):

```csharp
using Azure;
using Azure.Core;
using Azure.Data.Tables;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Hosting;

namespace PS.AppPlatform.Signals;

/// <summary>
/// Versions in one Azure Storage table: a row per scoped topic, plus one app-wide row that changes with
/// every signal. Reading that one row tells an instance whether it has to look at any topic.
/// </summary>
internal sealed class TableSignalTransport : ISignalTransport
{
    private const string VersionColumn = "Version";
    private static readonly SignalKey ChangeMarker = new("marker", "changed");
    private static readonly string[] Columns = [VersionColumn];

    private readonly TableClient _table;

    public TableSignalTransport(IOptions<SignalOptions> options, IServiceProvider services)
    {
        var o = options.Value;
        var clientOptions = new TableClientOptions();
        // Four reads a second: one telemetry item or log line per read would cost more than the reads.
        clientOptions.Diagnostics.IsDistributedTracingEnabled = false;
        clientOptions.Diagnostics.IsLoggingEnabled = false;
        clientOptions.Retry.Mode = RetryMode.Fixed;
        clientOptions.Retry.MaxRetries = 1;
        clientOptions.Retry.Delay = TimeSpan.FromMilliseconds(100);
        clientOptions.Retry.NetworkTimeout = TimeSpan.FromSeconds(5);

        // The identity provider is resolved only here: local development uses the connection string
        // and needs no Azure sign-in.
        var service = !string.IsNullOrEmpty(o.TableServiceUri)
            ? new TableServiceClient(
                new Uri(o.TableServiceUri),
                ((IAzureIdentityProvider)services.GetService(typeof(IAzureIdentityProvider))!).Credential,
                clientOptions)
            : new TableServiceClient(o.ConnectionString, clientOptions);
        _table = service.GetTableClient(o.TableName);
    }

    public async Task PublishAsync(SignalKey key, string version, CancellationToken ct)
    {
        // This order matters. A reader that sees the marker change must find the new topic version.
        await WriteAsync(key, version, ct);
        await WriteAsync(ChangeMarker, version, ct);
    }

    public Task<string?> ReadChangeMarkerAsync(CancellationToken ct) => ReadAsync(ChangeMarker, ct);

    public async Task<IReadOnlyDictionary<SignalKey, string>> ReadVersionsAsync(
        IReadOnlyCollection<SignalKey> keys, CancellationToken ct)
    {
        var rows = await Task.WhenAll(keys.Distinct().Select(async key => (key, version: await ReadAsync(key, ct))));
        return rows.ToDictionary(r => r.key, r => r.version ?? SignalHub.NeverRaised);
    }

    private async Task<string?> ReadAsync(SignalKey key, CancellationToken ct)
    {
        try
        {
            var row = await _table.GetEntityIfExistsAsync<TableEntity>(key.Partition, key.Topic, Columns, ct);
            return row.HasValue ? row.Value!.GetString(VersionColumn) : null;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null; // the table does not exist until the first signal
        }
    }

    private async Task WriteAsync(SignalKey key, string version, CancellationToken ct)
    {
        var row = new TableEntity(key.Partition, key.Topic) { [VersionColumn] = version };
        try
        {
            await _table.UpsertEntityAsync(row, TableUpdateMode.Replace, ct);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            await _table.CreateIfNotExistsAsync(ct);
            await _table.UpsertEntityAsync(row, TableUpdateMode.Replace, ct);
        }
    }
}
```

### 4. Hub and publisher

`src/PS.AppPlatform/Signals/SignalHub.cs` (new):

```csharp
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PS.AppPlatform.Signals;

/// <summary>The store of the signals cannot be reached, so a wait would miss changes.</summary>
public sealed class SignalsUnavailableException(Exception inner)
    : Exception("The signal store cannot be reached.", inner);

/// <summary>
/// Singleton that holds the waiting clients of this instance. While at least one client waits, one loop
/// polls the transport for all of them; it stops with the last one, so an unused app does nothing.
/// </summary>
public sealed class SignalHub(ISignalTransport transport, IOptions<SignalOptions> options, ILogger<SignalHub> logger)
{
    /// <summary>The version of a topic that was never raised.</summary>
    public const string NeverRaised = "0";

    private static readonly IReadOnlyDictionary<SignalKey, string> Nothing = new Dictionary<SignalKey, string>();

    private readonly Lock _lock = new();
    private readonly HashSet<Waiter> _waiters = [];
    private bool _polling;

    internal bool IsPolling { get { lock (_lock) return _polling; } }
    internal int WaiterCount { get { lock (_lock) return _waiters.Count; } }

    /// <summary>
    /// Waits until one of the topics has another version than the client last saw. Returns the changed
    /// topics with their versions, or an empty result after <paramref name="timeout"/>.
    /// </summary>
    /// <exception cref="SignalsUnavailableException">The transport failed, now or during the wait.</exception>
    public async Task<IReadOnlyDictionary<SignalKey, string>> WaitAsync(
        IReadOnlyDictionary<SignalKey, string> known, TimeSpan timeout, CancellationToken ct)
    {
        var waiter = new Waiter(known);

        // Register first, compare second: a signal raised in between is then seen by one of the two.
        Add(waiter);
        try
        {
            try
            {
                waiter.Offer(await transport.ReadVersionsAsync(known.Keys.ToList(), ct));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "Could not read signal versions");
                throw new SignalsUnavailableException(ex);
            }

            return await waiter.Changed.WaitAsync(timeout, ct);
        }
        catch (TimeoutException)
        {
            return Nothing;
        }
        finally
        {
            Remove(waiter);
        }
    }

    /// <summary>Wakes the clients waiting on this instance at once, without the next poll.</summary>
    internal void NotifyLocal(SignalKey key, string version) =>
        Offer(new Dictionary<SignalKey, string> { [key] = version });

    private void Offer(IReadOnlyDictionary<SignalKey, string> versions)
    {
        foreach (var waiter in Snapshot())
        {
            waiter.Offer(versions);
        }
    }

    private Waiter[] Snapshot()
    {
        lock (_lock) return [.. _waiters];
    }

    private void Remove(Waiter waiter)
    {
        lock (_lock) _waiters.Remove(waiter);
    }

    private void Add(Waiter waiter)
    {
        lock (_lock)
        {
            _waiters.Add(waiter);
            if (_polling)
            {
                return;
            }
            _polling = true;
        }

        // The loop outlives the request that starts it. Suppressing the flow keeps that request's
        // context (Functions invocation, logging scope, tracing) out of the loop; a detached task that
        // carried it once stalled when the request ended.
        using (ExecutionContext.SuppressFlow())
        {
            _ = Task.Run(PollAsync);
        }
    }

    private async Task PollAsync()
    {
        var interval = TimeSpan.FromMilliseconds(options.Value.PollIntervalMs);
        string? lastMarker = null;
        var first = true;

        while (true)
        {
            lock (_lock)
            {
                if (_waiters.Count == 0)
                {
                    _polling = false;
                    return;
                }
            }

            try
            {
                var marker = await transport.ReadChangeMarkerAsync(CancellationToken.None);
                if (first || marker != lastMarker)
                {
                    // Taken after the marker was read. A client that registers later reads its own versions.
                    var keys = Snapshot().SelectMany(w => w.Keys).Distinct().ToList();
                    Offer(await transport.ReadVersionsAsync(keys, CancellationToken.None));
                    lastMarker = marker;
                    first = false;
                }
            }
            catch (Exception ex)
            {
                // Never let clients wait for signals that cannot arrive. They back off and ask again.
                logger.LogError(ex, "Could not poll for signals; ending the waits on this instance");
                foreach (var waiter in Snapshot())
                {
                    waiter.Fail(new SignalsUnavailableException(ex));
                }
            }

            await Task.Delay(interval);
        }
    }

    private sealed class Waiter(IReadOnlyDictionary<SignalKey, string> known)
    {
        private readonly TaskCompletionSource<IReadOnlyDictionary<SignalKey, string>> _changed =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IReadOnlyDictionary<SignalKey, string>> Changed => _changed.Task;
        public IEnumerable<SignalKey> Keys => known.Keys;

        public void Fail(Exception error) => _changed.TrySetException(error);

        public void Offer(IReadOnlyDictionary<SignalKey, string> versions)
        {
            var changed = versions
                .Where(v => known.TryGetValue(v.Key, out var seen) && seen != v.Value)
                .ToDictionary(v => v.Key, v => v.Value);
            if (changed.Count > 0)
            {
                _changed.TrySetResult(changed);
            }
        }
    }
}
```

`src/PS.AppPlatform/Signals/SignalPublisher.cs` (new):

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Tenancy;

namespace PS.AppPlatform.Signals;

/// <summary>
/// Scoped, because the tenant and user of the request are. The transport and the hub are resolved only
/// when signals are on, so an app without signals never opens a table.
/// </summary>
internal sealed class SignalPublisher(
    IServiceProvider services,
    IOptions<SignalOptions> options,
    ILogger<SignalPublisher> logger) : ISignalPublisher
{
    // The caller waits for the write, so a slow storage account may not hold it up for long.
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(2);

    private readonly TenancyMode _mode = services.GetService(typeof(TenancyMode)) as TenancyMode? ?? TenancyMode.None;

    public Task RaiseAsync(SignalTopic topic, CancellationToken ct = default)
    {
        var context = services.GetService<ITenantContext>();
        return RaiseAsync(topic, SignalKey.Resolve(topic, _mode, context?.TenantId, context?.UserId), ct);
    }

    public Task RaiseAsync(SignalTopic topic, SignalTarget target, CancellationToken ct = default) =>
        RaiseAsync(
            topic,
            target.Scope == topic.Scope ? SignalKey.Resolve(topic, _mode, target.Id, target.Id) : null,
            ct);

    private async Task RaiseAsync(SignalTopic topic, SignalKey? key, CancellationToken ct)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        if (key is not SignalKey k)
        {
            logger.LogWarning(
                "Signal {Topic} not raised: its scope is {Scope}, and no matching tenant or user is known here",
                topic.Name, topic.Scope);
            return;
        }

        var version = Guid.NewGuid().ToString("N");
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(WriteTimeout);
            await services.GetRequiredService<ISignalTransport>().PublishAsync(k, version, limit.Token);

            // After the write: a client woken here asks again at once, and must then find this version.
            // Not after a failed write: signals reach every instance or none.
            services.GetRequiredService<SignalHub>().NotifyLocal(k, version);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Signal {Topic} could not be raised", topic.Name);
        }
    }
}
```

### 5. Topic registration and start-up checks

`src/PS.AppPlatform/Signals/SignalTopicRegistry.cs` (new). It holds the topics that clients may wait for (P03
uses it) and the check that runs when the host starts:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Tenancy;

namespace PS.AppPlatform.Signals;

/// <summary>The topics clients may wait for. Anything else is refused.</summary>
public sealed class SignalTopicRegistry
{
    private readonly Dictionary<string, SignalTopic> _topics = new(StringComparer.Ordinal);

    public SignalTopicRegistry(IEnumerable<SignalTopic> topics, TenancyMode mode)
    {
        foreach (var topic in topics)
        {
            if (topic.Scope == SignalScope.User && mode == TenancyMode.None)
            {
                throw new InvalidOperationException(
                    $"Signal topic '{topic.Name}' is per user, which needs TenancyMode.Single or Multi.");
            }
            if (!_topics.TryAdd(topic.Name, topic))
            {
                throw new InvalidOperationException($"Signal topic '{topic.Name}' is registered twice.");
            }
        }
    }

    public SignalTopic? Find(string name) => _topics.GetValueOrDefault(name);
}

public static class SignalServiceCollectionExtensions
{
    /// <summary>Lets clients wait for the topic. Call it in your ServiceBuilder's BuildServices.</summary>
    public static IServiceCollection AddSignalTopic(this IServiceCollection services, SignalTopic topic) =>
        services.AddSingleton(topic);
}

/// <summary>
/// Fails host start, not the first request, when the registered topics are wrong. Command runs such as
/// --migrate start no host, so this does not run there.
/// </summary>
internal sealed class SignalTopicCheck(
    IServiceProvider services, IEnumerable<SignalTopic> topics, IOptions<SignalOptions> options) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled && topics.Any())
        {
            throw new InvalidOperationException(
                $"The app registers signal topics ({string.Join(", ", topics.Select(t => $"'{t.Name}'"))}), but signals " +
                "are off. Set signals:enabled to true and give signals:tableServiceUri; see docs/signals.md.");
        }
        services.GetRequiredService<SignalTopicRegistry>();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
```

`src/PS.AppPlatform/Signals/SignalsServiceBuilder.cs` (new). `AddPlatform` finds it by reflection, as it
does `StaticContentServiceBuilder`; no app needs a change.

```csharp
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PS.AppPlatform.Hosting;

namespace PS.AppPlatform.Signals;

public sealed class SignalsServiceBuilder : ServiceBuilder
{
    public override void BuildServices(IServiceCollection services, IConfiguration configuration)
    {
        // Validated when the host starts: signals that are on without storage stop it.
        services.AddValidatedOptions<SignalOptions>(configuration, SignalOptions.SectionName, SignalOptions.Validate);
        // Both are created on first use, which happens only when signals are on.
        services.AddSingleton<ISignalTransport, TableSignalTransport>();
        services.AddSingleton<SignalHub>();
        services.AddScoped<ISignalPublisher, SignalPublisher>();
        services.AddSingleton<SignalTopicRegistry>();
        services.AddHostedService<SignalTopicCheck>();
    }
}
```

### 6. Tests

`tests/PS.AppPlatform.Tests/AzuriteFactAttribute.cs` (new):

```csharp
using System.Net.Sockets;
using Xunit;

namespace PS.AppPlatform.Tests;

/// <summary>
/// A test that needs Azurite's table service on 127.0.0.1:10002. Skipped when it does not run locally;
/// never skipped in CI, so a missing Azurite fails the build instead of hiding the test.
/// </summary>
public sealed class AzuriteFactAttribute : FactAttribute
{
    private static readonly bool Available = Probe();

    public AzuriteFactAttribute()
    {
        if (!Available && Environment.GetEnvironmentVariable("CI") is null or "")
        {
            Skip = "Azurite is not running: azurite-table --location <folder> --skipApiVersionCheck";
        }
    }

    private static bool Probe()
    {
        try
        {
            using var client = new TcpClient();
            return client.ConnectAsync("127.0.0.1", 10002).Wait(TimeSpan.FromSeconds(1));
        }
        catch (AggregateException)
        {
            return false;
        }
    }
}
```

`tests/PS.AppPlatform.Tests/MemorySignalTransport.cs` (new). A test double only: the platform itself has no
transport without a table.

```csharp
using System.Collections.Concurrent;
using PS.AppPlatform.Signals;

namespace PS.AppPlatform.Tests;

/// <summary>Stands in for the storage table, so that most signal tests need no Azurite. Can be made to fail.</summary>
internal sealed class MemorySignalTransport : ISignalTransport
{
    private readonly ConcurrentDictionary<SignalKey, string> _versions = new();
    private volatile string? _marker;

    public volatile bool Down;

    public Task PublishAsync(SignalKey key, string version, CancellationToken ct)
    {
        FailWhenDown();
        _versions[key] = version;
        _marker = version;
        return Task.CompletedTask;
    }

    public Task<string?> ReadChangeMarkerAsync(CancellationToken ct)
    {
        FailWhenDown();
        return Task.FromResult(_marker);
    }

    public Task<IReadOnlyDictionary<SignalKey, string>> ReadVersionsAsync(
        IReadOnlyCollection<SignalKey> keys, CancellationToken ct)
    {
        FailWhenDown();
        return Task.FromResult<IReadOnlyDictionary<SignalKey, string>>(
            keys.Distinct().ToDictionary(k => k, k => _versions.GetValueOrDefault(k, SignalHub.NeverRaised)));
    }

    private void FailWhenDown()
    {
        if (Down) throw new IOException("down");
    }
}
```

`tests/PS.AppPlatform.Tests/SignalTests.cs` (new):

```csharp
using System.Diagnostics;
using Azure.Data.Tables;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using PS.AppPlatform.Data;
using PS.AppPlatform.Hosting;
using PS.AppPlatform.Signals;
using PS.AppPlatform.Tenancy;
using Xunit;

namespace PS.AppPlatform.Tests;

public class SignalTests
{
    private static readonly SignalTopic Notes = new("notes", SignalScope.Tenant);
    private static readonly SignalTopic Mine = new("mine", SignalScope.User);
    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid TenantB = Guid.NewGuid();
    private static readonly Guid UserA = Guid.NewGuid();
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(10);

    /// <summary>One app instance: its own container, as two servers of one app have.</summary>
    private static ServiceProvider Host(string? table = null, ISignalTransport? transport = null, ILoggerProvider? logs = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["DEV_ENVIRONMENT"] = "development",
            ["signals:enabled"] = "true",
            ["signals:connectionString"] = "UseDevelopmentStorage=true",
            ["signals:tableName"] = table ?? "unused"
        };

        var services = new ServiceCollection();
        services.AddLogging(b => { if (logs != null) b.AddProvider(logs); });
        services.AddSingleton(typeof(TenancyMode), TenancyMode.Multi);
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        new SignalsServiceBuilder().BuildServices(services, new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        if (table is null)
        {
            services.AddSingleton(transport ?? new MemorySignalTransport());
        }
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static async Task Raise(ServiceProvider host, SignalTopic topic, Guid? tenantId = null, Guid? userId = null)
    {
        await using var scope = host.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
        if (userId is Guid u && tenantId is Guid ut) context.Set(u, ut, [], []);
        else if (tenantId is Guid t) context.SetSystem(t);
        await scope.ServiceProvider.GetRequiredService<ISignalPublisher>().RaiseAsync(topic);
    }

    private static SignalKey Key(SignalTopic topic, Guid? tenantId = null, Guid? userId = null) =>
        SignalKey.Resolve(topic, TenancyMode.Multi, tenantId, userId)!.Value;

    private static Task<IReadOnlyDictionary<SignalKey, string>> Wait(
        ServiceProvider host, SignalKey key, TimeSpan timeout, string known = SignalHub.NeverRaised, CancellationToken ct = default) =>
        host.GetRequiredService<SignalHub>().WaitAsync(new Dictionary<SignalKey, string> { [key] = known }, timeout, ct);

    private static async Task Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), "condition not met within 5 seconds");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Same_instance_wakes_a_waiting_client()
    {
        await using var host = Host();
        var wait = Wait(host, Key(Notes, TenantA), Long);

        await Raise(host, Notes, TenantA);

        var changed = await wait;
        Assert.NotEqual(SignalHub.NeverRaised, Assert.Single(changed).Value);
    }

    [Fact]
    public async Task Change_between_two_waits_is_not_missed()
    {
        await using var host = Host();
        await Raise(host, Notes, TenantA);

        Assert.Single(await Wait(host, Key(Notes, TenantA), Long));
    }

    [Fact]
    public async Task Known_version_waits_until_the_timeout()
    {
        await using var host = Host();
        await Raise(host, Notes, TenantA);
        var version = (await Wait(host, Key(Notes, TenantA), Long)).Values.Single();

        Assert.Empty(await Wait(host, Key(Notes, TenantA), Short, version));
    }

    [Fact]
    public async Task Other_tenant_is_not_woken()
    {
        await using var host = Host();
        var wait = Wait(host, Key(Notes, TenantB), Short);

        await Raise(host, Notes, TenantA);

        Assert.Empty(await wait);
    }

    [Fact]
    public async Task User_topic_wakes_only_that_user()
    {
        await using var host = Host();
        var mine = Wait(host, Key(Mine, TenantA, UserA), Long);
        var other = Wait(host, Key(Mine, TenantA, Guid.NewGuid()), Short);

        await Raise(host, Mine, TenantA, UserA);

        Assert.Single(await mine);
        Assert.Empty(await other);
    }

    [Fact]
    public async Task Target_names_the_tenant_without_a_request()
    {
        await using var host = Host();
        await using var scope = host.CreateAsyncScope();
        var wait = Wait(host, Key(Notes, TenantA), Long);

        await scope.ServiceProvider.GetRequiredService<ISignalPublisher>().RaiseAsync(Notes, SignalTarget.Tenant(TenantA));

        Assert.Single(await wait);
    }

    [Theory]
    [InlineData(SignalScope.Tenant)]
    [InlineData(SignalScope.User)]
    public void Missing_tenant_or_user_resolves_to_nobody(SignalScope scope) =>
        Assert.Null(SignalKey.Resolve(new SignalTopic("x", scope), TenancyMode.Multi, null, null));

    [Fact]
    public void Without_tenancy_a_tenant_topic_is_app_wide_and_a_user_topic_is_nobody()
    {
        Assert.Equal(new SignalKey("app", "notes"), SignalKey.Resolve(Notes, TenancyMode.None, null, null));
        Assert.Null(SignalKey.Resolve(Mine, TenancyMode.None, null, UserA));
    }

    [Fact]
    public async Task Raise_without_a_tenant_and_with_the_wrong_target_does_not_throw()
    {
        await using var host = Host();
        await Raise(host, Notes);
        await using var scope = host.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ISignalPublisher>().RaiseAsync(Notes, SignalTarget.User(UserA));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Notes")]
    [InlineData("a/b")]
    [InlineData("1a")]
    public void Invalid_topic_names_are_refused(string name) =>
        Assert.Throws<ArgumentException>(() => new SignalTopic(name, SignalScope.App));

    [Fact]
    public async Task Cancelled_wait_leaves_no_waiter()
    {
        await using var host = Host();
        using var cts = new CancellationTokenSource();
        var wait = Wait(host, Key(Notes, TenantA), Long, ct: cts.Token);

        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
        Assert.Equal(0, host.GetRequiredService<SignalHub>().WaiterCount);
    }

    [Fact]
    public async Task Unreachable_store_logs_an_error_without_failing_the_caller()
    {
        var logger = Substitute.For<ILogger>();
        var logs = Substitute.For<ILoggerProvider>();
        logs.CreateLogger(Arg.Any<string>()).Returns(logger);
        await using var host = Host(transport: new MemorySignalTransport { Down = true }, logs: logs);

        await Raise(host, Notes, TenantA);

        Assert.Single(logger.ReceivedCalls(), c => c.GetMethodInfo().Name == "Log" && c.GetArguments()[0] is LogLevel.Error);
    }

    [Fact]
    public async Task Unreachable_store_ends_a_wait_with_an_error()
    {
        var transport = new MemorySignalTransport { Down = true };
        await using var host = Host(transport: transport);
        await Assert.ThrowsAsync<SignalsUnavailableException>(() => Wait(host, Key(Notes, TenantA), Long));

        // Also when it goes down during the wait.
        transport.Down = false;
        var wait = Wait(host, Key(Notes, TenantA), Long);
        await Task.Delay(100);
        Assert.False(wait.IsCompleted);
        transport.Down = true;
        await Assert.ThrowsAsync<SignalsUnavailableException>(() => wait);

        // And it recovers.
        transport.Down = false;
        wait = Wait(host, Key(Notes, TenantA), Long);
        await Raise(host, Notes, TenantA);
        Assert.Single(await wait);
    }

    /// <summary>Starts a real host with these settings ("key=value") and topics.</summary>
    private static async Task<Exception?> StartHost(
        string[] settings, SignalTopic[] topics, TenancyMode mode = TenancyMode.Multi, Action<IServiceProvider>? whenStarted = null)
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateEmptyApplicationBuilder(null);
        builder.Configuration.AddInMemoryCollection(
            settings.Select(s => s.Split('=', 2)).ToDictionary(p => p[0], p => (string?)p[1]));
        builder.Services.AddSingleton(typeof(TenancyMode), mode);
        builder.Services.AddScoped<ITenantContext, TenantContext>();
        new SignalsServiceBuilder().BuildServices(builder.Services, builder.Configuration);
        foreach (var topic in topics) builder.Services.AddSignalTopic(topic);

        using var host = builder.Build();
        var error = await Record.ExceptionAsync(() => host.StartAsync());
        if (error is null)
        {
            whenStarted?.Invoke(host.Services);
            await host.StopAsync();
        }
        return error;
    }

    [Theory]
    [InlineData]
    [InlineData("signals:enabled=false", "signals:tableServiceUri=not a url")]
    public async Task Off_without_topics_starts_and_raising_opens_no_table(params string[] settings)
    {
        Task? raised = null;
        Assert.Null(await StartHost(settings, [], whenStarted: services =>
        {
            using var scope = services.CreateScope();
            raised = scope.ServiceProvider.GetRequiredService<ISignalPublisher>().RaiseAsync(Notes, SignalTarget.Tenant(TenantA));
            // The table client cannot be made without a storage setting, so creating it would have failed.
            Assert.ThrowsAny<Exception>(() => services.GetRequiredService<ISignalTransport>());
        }));
        Assert.True(raised!.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Off_with_a_topic_does_not_start_and_names_the_topic_and_the_setting()
    {
        var error = await StartHost([], [Notes]);
        Assert.Contains("'notes'", error!.Message);
        Assert.Contains("signals:enabled", error.Message);
    }

    [Theory]
    [InlineData("tableServiceUri")]
    [InlineData("tableServiceUri", "signals:tableServiceUri=")]
    [InlineData("tableServiceUri", "signals:tableServiceUri=http://x.table.core.windows.net")]
    [InlineData("tableServiceUri", "signals:tableServiceUri=x")]
    [InlineData("connectionString", "signals:connectionString=UseDevelopmentStorage=true")]
    [InlineData("pollIntervalMs", "signals:tableServiceUri=https://x.table.core.windows.net", "signals:pollIntervalMs=10")]
    [InlineData("waitSeconds", "signals:tableServiceUri=https://x.table.core.windows.net", "signals:waitSeconds=61")]
    public async Task On_with_missing_or_invalid_settings_does_not_start_and_names_the_setting(string named, params string[] settings)
    {
        var error = await StartHost(["signals:enabled=true", .. settings], []);
        Assert.Contains("signals", Assert.IsType<OptionsValidationException>(error).Message);
        Assert.Contains(named, error.Message);
    }

    [Fact]
    public async Task On_with_storage_and_a_topic_starts() =>
        Assert.Null(await StartHost(
            ["signals:enabled=true", "signals:connectionString=UseDevelopmentStorage=true", "DEV_ENVIRONMENT=development"], [Notes]));

    [Fact]
    public async Task Wrong_topic_registrations_do_not_start()
    {
        string[] on = ["signals:enabled=true", "signals:tableServiceUri=https://x.table.core.windows.net"];
        Assert.Contains("twice", (await StartHost(on, [Notes, new SignalTopic("notes", SignalScope.App)]))!.Message);
        Assert.Contains("per user", (await StartHost(on, [Mine], TenancyMode.None))!.Message);
    }

    private class CommandContext(DbContextOptions<CommandContext> options, PlatformAssemblies assemblies)
        : PlatformDbContext(options, assemblies);

    [Fact]
    public void Command_runs_such_as_migrate_have_no_signal_checks()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["signals:enabled"] = "true", // and no storage setting: the deploy workflow does not have it
            ["database:connectionString"] = "Server=x;Database=x"
        }).Build();

        var services = PlatformCommandLine.BuildCommandServices<CommandContext>(configuration);

        Assert.DoesNotContain(services, s =>
            s.ServiceType.Namespace == typeof(SignalOptions).Namespace || s.ImplementationType == typeof(SignalTopicCheck));
    }

    [AzuriteFact]
    public async Task Two_hosts_signal_each_other_through_the_table()
    {
        var table = "t" + Guid.NewGuid().ToString("N");
        await using var one = Host(table: table);
        await using var two = Host(table: table);
        try
        {
            // The first signal also creates the table.
            var wait = Wait(two, Key(Notes, TenantA), Long);
            await Until(() => two.GetRequiredService<SignalHub>().IsPolling);
            await Raise(one, Notes, TenantA);
            var version = Assert.Single(await wait).Value;

            wait = Wait(two, Key(Notes, TenantA), Long, version);
            await Task.Delay(500);
            Assert.False(wait.IsCompleted);
            var clock = Stopwatch.StartNew();
            await Raise(one, Notes, TenantA);
            Assert.NotEqual(version, Assert.Single(await wait).Value);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"took {clock.ElapsedMilliseconds} ms");

            // Another tenant's change moves the marker but wakes nobody here.
            wait = Wait(two, Key(Notes, TenantB), TimeSpan.FromSeconds(1));
            await Raise(one, Notes, TenantA);
            Assert.Empty(await wait);
        }
        finally
        {
            await new TableServiceClient("UseDevelopmentStorage=true").DeleteTableAsync(table);
        }
    }

    [AzuriteFact]
    public async Task Polling_stops_with_the_last_client()
    {
        await using var host = Host(table: "t" + Guid.NewGuid().ToString("N"));
        var hub = host.GetRequiredService<SignalHub>();
        Assert.False(hub.IsPolling);

        var first = Wait(host, Key(Notes, TenantA), Short);
        var second = Wait(host, Key(Notes, TenantB), Short);
        await Until(() => hub.IsPolling);
        await Task.WhenAll(first, second);

        await Until(() => !hub.IsPolling);
    }
}
```

### 7. CI

In `.github/workflows/ci.yaml`, job `build`, between the `dotnet build` and the `dotnet test` line:

```yaml
      # The signal tests need Azurite's table service; in CI they fail, not skip, without it.
      - name: Start Azurite
        run: |
          npm install -g azurite
          azurite-table --silent --skipApiVersionCheck --location "$RUNNER_TEMP/azurite" &
          for _ in $(seq 30); do nc -z 127.0.0.1 10002 && exit 0; sleep 1; done
          echo "Azurite did not start" >&2; exit 1
```

## Verify

Start Azurite and run the .NET block of the standard commands in the README.

**Expected:**
- build: 0 warnings, 0 errors;
- Management.Tests: 97 passed;
- PS.AppPlatform.Tests: 283 passed, **0 skipped** (32 new). A skipped test means that Azurite is not running;
- the CI run of the pull request succeeds.

## Done when

- [ ] `Two_hosts_signal_each_other_through_the_table` passes locally and in CI.
- [ ] `Polling_stops_with_the_last_client` passes.
- [ ] The five D8 rows in the table above each have their passing test.

## Commit

```
P02: signals between instances through a storage table; off by default, and no start with a half setup
```
