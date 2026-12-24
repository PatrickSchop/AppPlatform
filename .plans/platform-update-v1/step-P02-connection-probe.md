# Step P2: Connection probe, migrate exit codes and a cached health probe

**Depends on:** P1.
**Container plan:** A2, A3, S1.2, S5.
**Working directory:** `C:\Dev\AppPlatform`.

## Goal

Two fixes around "can we reach the database":

1. **`--migrate` exit code 3 means "retry".** Today it is returned for *any* connection failure,
   because `DatabaseMigrator.CanConnectAsync` swallows every exception. A wrong password or a firewall
   block is therefore retried 8 times by `.github/workflows/app-deploy.yaml`. After this step, exit
   code 3 is returned only for SQL errors that mean "temporarily unavailable". Everything else
   returns 1 at once, with the reason printed.
2. **`GET /api/health` with `health:checkDatabase=true` opens a SQL connection on every call.** It
   is anonymous, so anyone can keep a serverless database awake or burn its free allowance (container
   plan S1). After this step, one probe runs at a time per instance, and its result is cached: 30 s
   for `ok`, 3 s for `unavailable`.

## Files

| File | Change |
|---|---|
| `src/PS.AppPlatform/Data/ConnectionProbe.cs` | new |
| `src/PS.AppPlatform/Data/DatabaseMigrator.cs` | add `ProbeConnectionAsync` to the interface and the class |
| `src/PS.AppPlatform/Hosting/MigrateCommand.cs` | use the probe |
| `src/PS.AppPlatform/Endpoints/DatabaseHealthProbe.cs` | new |
| `src/PS.AppPlatform/Endpoints/HealthEndpoints.cs` | use the probe |
| `src/PS.AppPlatform/Endpoints/EndpointsServiceBuilder.cs` | register the probe |
| `tests/PS.AppPlatform.Tests/CommandLineTests.cs` | update + new tests |
| `tests/PS.AppPlatform.Tests/ConnectionProbeTests.cs` | new |
| `tests/PS.AppPlatform.Tests/DatabaseHealthProbeTests.cs` | new |
| `.github/workflows/app-deploy.yaml` | comments only |
| docs | exit codes, health contract |

## Tasks

### 1. `src/PS.AppPlatform/Data/ConnectionProbe.cs` (new)

```csharp
using Microsoft.Data.SqlClient;

namespace PS.AppPlatform.Data;

/// <summary>Result of one attempt to open a connection to the app's database.</summary>
/// <param name="Available">The connection opened.</param>
/// <param name="Transient">It did not open, for a reason that goes away by itself (a paused serverless
/// database resuming, a failover). Only then is a retry worthwhile.</param>
/// <param name="Reason">Why it did not open. For console output and logs only: it can contain server
/// names, so it must never be returned in an HTTP response.</param>
public sealed record ConnectionProbe(bool Available, bool Transient, string? Reason)
{
    public static ConnectionProbe Ok { get; } = new(true, false, null);
}

/// <summary>Decides whether a failed connection is worth retrying.</summary>
public static class ConnectionProbeClassifier
{
    /// <summary>
    /// SQL error numbers that mean "temporarily unavailable":
    /// 40613 database not currently available (a paused serverless database while it resumes),
    /// 40197 service error processing the request, 40501 service busy,
    /// 49918/49919/49920 not enough resources / too many operations,
    /// -2 client-side timeout.
    /// 4060 (cannot open database) is deliberately absent: a wrong database name produces it too.
    /// </summary>
    public static IReadOnlySet<int> TransientErrorNumbers { get; } =
        new HashSet<int> { 40613, 40197, 40501, 49918, 49919, 49920, -2 };

    public static ConnectionProbe Classify(Exception exception)
    {
        for (Exception? e = exception; e != null; e = e.InnerException)
        {
            if (e is SqlException sql)
            {
                var numbers = sql.Errors.Cast<SqlError>().Select(x => x.Number).ToList();
                return Classify(numbers, sql.Message);
            }

            if (e is TimeoutException or OperationCanceledException)
            {
                return new ConnectionProbe(false, true, e.Message);
            }
        }

        return new ConnectionProbe(false, false, exception.Message);
    }

    /// <summary>Separate from the exception overload so it can be tested without a SqlException.</summary>
    public static ConnectionProbe Classify(IReadOnlyCollection<int> errorNumbers, string message) =>
        new(false, errorNumbers.Any(TransientErrorNumbers.Contains), message);
}
```

`SqlException` has no public constructor. That is why the second `Classify` overload exists: tests
call it directly.

### 2. `DatabaseMigrator.cs`

In `IDatabaseMigrator`, add after `CanConnectAsync`:

```csharp
    /// <summary>Opens and closes one connection and says why it failed, if it did.</summary>
    Task<ConnectionProbe> ProbeConnectionAsync(CancellationToken ct = default);
```

In `DatabaseMigrator<TContext>`, add next to `CanConnectAsync`:

```csharp
    public async Task<ConnectionProbe> ProbeConnectionAsync(CancellationToken ct = default)
    {
        try
        {
            using var context = await _dbContextFactory.CreateDbContextAsync(ct);
            // OpenConnectionAsync, not Database.CanConnectAsync: the latter returns false for some
            // failures instead of throwing, and then there is no error number to classify.
            await context.Database.OpenConnectionAsync(ct);
            await context.Database.CloseConnectionAsync();
            return ConnectionProbe.Ok;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ConnectionProbeClassifier.Classify(ex);
        }
    }
```

Leave `CanConnectAsync` as it is. Other code uses it.

### 3. `MigrateCommand.cs`

Replace the block that starts with `// The attempt that wakes a paused database.` and ends with its
closing `}` with:

```csharp
        // The attempt that wakes a paused database. Kept apart from the migration so that only a
        // transient failure here gets the retryable exit code; anything else is a real error.
        var probe = await migrator.ProbeConnectionAsync(ct);
        if (!probe.Available)
        {
            Console.ForegroundColor = probe.Transient ? ConsoleColor.Yellow : ConsoleColor.Red;
            Console.WriteLine(probe.Transient
                ? $"Database unavailable (it may be resuming from a pause): {probe.Reason}"
                : $"Cannot connect to the database: {probe.Reason}");
            Console.ResetColor();
            return probe.Transient ? DatabaseUnavailableExitCode : MigrationFailedExitCode;
        }
```

Update the XML comment on `DatabaseUnavailableExitCode`:

```csharp
    /// <summary>
    /// Exit code: the first connection to the database failed for a transient reason (see
    /// <see cref="ConnectionProbeClassifier.TransientErrorNumbers"/>), before any migration ran. A
    /// serverless database that was paused answers this way while it resumes, so the caller may retry.
    /// Nothing was changed. A login failure, a firewall block or a wrong database name returns
    /// <see cref="MigrationFailedExitCode"/> instead, because retrying cannot fix those.
    /// </summary>
```

Add `using PS.AppPlatform.Data;` if it is not there yet.

### 4. `src/PS.AppPlatform/Endpoints/DatabaseHealthProbe.cs` (new)

```csharp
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

            // Every concurrent caller shares the probe that is already running.
            return _inFlight ??= RunAsync();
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
```

**About the caching.** A cancelled `CanConnectAsync` still started the connection attempt, and that
attempt is what makes a paused database resume. A 2 s timeout therefore still wakes the database.

### 5. `HealthEndpoints.cs`

- Replace the constructor parameter `IDatabaseMigrator? databaseMigrator = null` with
  `DatabaseHealthProbe? databaseHealthProbe = null`, and the field accordingly.
- Replace the whole `if (checkDatabase && _databaseMigrator != null) { ... }` block with:

```csharp
            if (checkDatabase && _databaseHealthProbe != null)
            {
                databaseStatus = await _databaseHealthProbe.GetStatusAsync();
            }
```

- Remove `using PS.AppPlatform.Data;` if it is no longer used.
- Do **not** change the 500 response in this step. P5 does that.

### 6. `EndpointsServiceBuilder.cs`

Add as the first line of `AddEndpointServices`:

```csharp
        services.AddSingleton<DatabaseHealthProbe>();
```

### 7. Tests

**a) Fix the existing migrate tests.** In `tests/PS.AppPlatform.Tests/CommandLineTests.cs`, every
substitute of `IDatabaseMigrator` that sets up `CanConnectAsync(...)` for a `MigrateCommand` run must
now set up `ProbeConnectionAsync(...)` instead. An NSubstitute mock returns `null` for an
unconfigured `Task<ConnectionProbe>`, so the command would throw. Search the file with
`grep -n "CanConnectAsync" tests/PS.AppPlatform.Tests/*.cs` and update each one used by
`MigrateCommand`:

```csharp
migrator.ProbeConnectionAsync(Arg.Any<CancellationToken>()).Returns(ConnectionProbe.Ok);
// or, for the unavailable case:
migrator.ProbeConnectionAsync(Arg.Any<CancellationToken>()).Returns(new ConnectionProbe(false, true, "40613"));
```

Rename `Migrate_ReturnsDatabaseUnavailableCode_WhenTheFirstConnectionFails` to
`Migrate_ReturnsDatabaseUnavailableCode_WhenTheFirstConnectionFailsTransiently`.

**b) New migrate test** in the same file:

```csharp
    [Fact]
    public async Task Migrate_ReturnsFailedCode_WhenTheConnectionFailsPermanently()
    {
        var migrator = Substitute.For<IDatabaseMigrator>();
        migrator.ProbeConnectionAsync(Arg.Any<CancellationToken>())
            .Returns(new ConnectionProbe(false, false, "Login failed for user"));
        using var provider = new ServiceCollection().AddSingleton(migrator).BuildServiceProvider();

        var exitCode = await new MigrateCommand().RunAsync(new PlatformCommandArgs(new[] { "--migrate" }), provider, CancellationToken.None);

        Assert.Equal(MigrateCommand.MigrationFailedExitCode, exitCode);
        await migrator.DidNotReceive().InitializeDatabaseAsync(Arg.Any<CancellationToken>());
    }
```

**c) `tests/PS.AppPlatform.Tests/ConnectionProbeTests.cs` (new).** Use `[Theory]` and `[InlineData]`:

- `Classify(new[] { n }, "m").Transient` is true for 40613, 40197, 40501, 49918, 49919, 49920, -2;
- false for 18456 (login failed), 40615 (firewall), 4060 (cannot open database), 0;
- `Classify(new[] { 18456, 40613 }, "m")` is transient (any transient number counts);
- `Classify(new TimeoutException("t"))` is transient;
- `Classify(new InvalidOperationException("x"))` is not transient and its `Reason` is `"x"`;
- `Classify(new InvalidOperationException("outer", new TimeoutException("inner")))` is transient (it
  walks inner exceptions).

**d) `tests/PS.AppPlatform.Tests/DatabaseHealthProbeTests.cs` (new).** Add a manual clock inside the
test file:

```csharp
private sealed class ManualTime : TimeProvider
{
    public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
    public override DateTimeOffset GetUtcNow() => Now;
}
```

Build the probe over a `ServiceCollection` that registers a substitute `IDatabaseMigrator` (scoped
or singleton, both work) and use `NullLogger<DatabaseHealthProbe>.Instance`. Cases:

1. `CanConnectAsync` returns true → `"ok"`. Call again at once → `"ok"` and `CanConnectAsync` was
   received **once**.
2. Advance `Now` by 31 s → a second call reaches the migrator again (received twice).
3. Returns false → `"unavailable"`. Again after 1 s → cached (once). After 4 s → probed again.
4. Single flight: make `CanConnectAsync` return a `TaskCompletionSource<bool>.Task`. Start 10
   `GetStatusAsync()` calls, complete the source with `true`, `await Task.WhenAll(...)`: all are
   `"ok"`, and it was received **once**.
5. `CanConnectAsync` throws → `"unavailable"`, no exception escapes.
6. No `IDatabaseMigrator` registered → `"skipped"`.

**e) HealthEndpoints.** In `tests/PS.AppPlatform.Tests/EndpointTests.cs`, `HealthEndpoints_can_be_instantiated`
uses the 3-argument constructor and still compiles. Add a test: with configuration
`health:checkDatabase=true` (use `new ConfigurationBuilder().AddInMemoryCollection(...)`) and a probe
whose migrator returns true, `GetHealthAsync` returns an `OkObjectResult` whose value has
`database == "ok"`. Read it with
`result.Value!.GetType().GetProperty("database")!.GetValue(result.Value)`. Add a second test with
`checkDatabase` off: `"skipped"`, and the migrator never called.

### 8. Workflow comment

In `.github/workflows/app-deploy.yaml`, edit only the comment above `- name: Run migrations (waits for
a paused database to resume)`. Change the sentence about exit code 3 to:

```yaml
      # A serverless database (the free offer) is paused when idle and needs up to a minute to
      # resume; the first connection attempt starts the resume and fails. --migrate tries that
      # connection first and exits with 3 only for a transient failure (database resuming, service
      # busy), before touching anything. A login failure, firewall block or wrong database name exits
      # with 1 and fails the deploy at once. Only exit code 3 is retried.
      # The post-migration and --register steps below run after a successful migrate, when the
      # database is awake, so they need no retry of their own.
      # (sqlcmd is not on ubuntu-latest, so the app's own command does the connecting.)
```

Do not change the shell loop.

### 9. Docs

- `src/PS.AppPlatform/README.md`: add a section "Command-line exit codes" with a table:

  | Code | Meaning | Retry? |
  |---|---|---|
  | 0 | success | |
  | 1 | failed: migration error, convention violation, or a connection error that is not transient (login, firewall, wrong database) | no |
  | 2 | no or unknown command | no |
  | 3 | database temporarily unavailable before anything ran (for example a paused serverless database resuming) | yes |

- `docs/provisioning.md`: add the same table under a heading "Migrations during deployment", with
  one sentence on the workflow's 8 × 20 s retry of code 3.
- `templates/content/tinyapp/docs/deployment.md`: one paragraph with the same facts and a link to
  the platform README.
- `src/PS.AppPlatform/README.md`: add a section "Health endpoint" with the JSON shape from P1 and
  these facts:
  - `database` is `"skipped"` unless `health:checkDatabase` is `true`;
  - the probe is cached (30 s / 3 s) and runs at most once at a time per instance;
  - why: the endpoint is anonymous; link to `docs/security.md`.

## Verify

```bash
cd /c/Dev/AppPlatform
dotnet build AppPlatform.slnx -c Release
dotnet test AppPlatform.slnx -c Release --no-build
grep -n "CanConnectAsync" src/PS.AppPlatform/Hosting/MigrateCommand.cs   # prints nothing
grep -n "DatabaseHealthProbe" src/PS.AppPlatform/Endpoints/EndpointsServiceBuilder.cs   # prints the registration
```

**Expected:**
- build: 0 warnings and 0 errors (warnings are errors in this repo);
- `dotnet test`: all pass, including the new `ConnectionProbeTests`, `DatabaseHealthProbeTests` and
  migrate tests (`Management.Tests` included);
- the two greps print as noted.

## Done when

- [ ] `--migrate` returns 3 only for transient connection failures, and 1 for permanent ones (tested).
- [ ] `/api/health` reuses one cached probe; the single flight is tested.
- [ ] The workflow comment and three docs describe the exit codes and the health contract.

## Commit

```
P2: transient-only migrate retry code; cached single-flight database health probe
```
