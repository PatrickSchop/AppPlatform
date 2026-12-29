# PS.AppPlatform

Reusable engine for small Azure Functions apps. Handles hosting, data layer, background task execution, static SPA content, and authentication â€” leaving only the app-specific endpoints and data model for you to write.

## Quick start

```csharp
// Program.cs
var builder = PlatformHostBuilder.Create(args, typeof(Program).Assembly);
builder.Services
    .AddPlatformData<AppDbContext>(builder.Configuration)
    .AddBackgroundTasks(builder.Configuration)
    .AddStaticContent(StaticContentSource.LocalFiles)
    .AddPlatformAuth(builder.Configuration);

var host = builder.Build();
var app = host.CreateServiceScope().ServiceProvider.GetRequiredService<AppDbContext>();
await app.Database.InitializeAsync();
host.Run();
```

## Configuration

The platform reads these sections from `appsettings.json`:

- **`database`**: SQL connection string. Uses managed identity by default via `AzureSqlTokenInterceptor`.
- **`backgroundTasks`**: Task execution settings (checkSchedule, maxConcurrentTasks, leaseSeconds).
- **`staticContent`**: Source (LocalFiles, Azure) and root path.
- **`signals`** (optional, off by default): `enabled`, `tableServiceUri` (the app's storage account; `connectionString` in development), `tableName`, `pollIntervalMs` (250), `waitSeconds` (30). The host does not start when signals are on without storage, or when the app registers a topic while they are off.
- **`authentication`** (optional): `{ "enabled": bool, "azureEntraId": { "tenantId": "...", "clientId": "..." } }`.
- **`webApp`** (optional): Public config served at `/configuration.json` (no secrets).

## Modules

- **Hosting**: `ServiceBuilder`, `PlatformConfiguration`, `AzureIdentityProvider`.
- **Data**: Generic `PlatformDbContext`, per-app derived contexts, embedded migration scripts.
- **Tasks**: Singleton `BackgroundTaskService<TContext>`, concurrency cap, orphan lease recovery.
- **Static**: SPA fallback, ETag caching, full MIME types, content negotiation.
- **Auth**: Default-deny, Functions-native `[Authorize]` attributes, role enforcement, CORS-first.
- **LLM** (optional): Text parsing via Azure OpenAI with automatic retry.

## Command-line exit codes

| Code | Meaning | Retry? |
|---|---|---|
| 0 | success | |
| 1 | failed: migration error, convention violation, or a connection error that is not transient (login, firewall, wrong database) | no |
| 2 | no or unknown command | no |
| 3 | database temporarily unavailable before anything ran (for example a paused serverless database resuming) | yes |

## Health endpoint

The `/api/health` endpoint returns `{ "status": "ok", "database": "..." }`. The `database` field is `"skipped"` unless `health:checkDatabase=true` is set in configuration. The probe result is cached: 30 seconds when `"ok"`, 3 seconds when `"unavailable"`. At most one probe runs at a time per instance; concurrent requests wait for and reuse the same probe result. This design is necessary because the endpoint is anonymous — without caching and single-flight, anyone could keep a serverless database awake or burn its free allowance. See [security.md](../../docs/security.md) for details.

## Docs

See [the repository](https://github.com/PatrickSchop/AppPlatform) for detailed architecture and runbooks.

