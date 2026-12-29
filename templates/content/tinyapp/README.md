# Tiny App

A minimal serverless application on PS.AppPlatform: database migrations, background tasks, and Entra authentication.

## Getting started

### Prerequisites

- .NET 10.0 SDK
- Azure Functions Core Tools (`func`)
- SQL Server (Azure SQL or localdb)
- Azure subscription (for deployment)
- GitHub personal access token (PAT) configured for PS.AppPlatform NuGet feed

**NuGet authentication:** PS.AppPlatform packages are published to GitHub Packages. Before building, configure a PAT in your NuGet credentials:

```powershell
# On Windows, nuget.config points to GitHub Packages
# You'll need to set credentials in your system's credential manager or via command line:
dotnet nuget add source https://nuget.pkg.github.com/PatrickSchop/index.json -n github -u <username> -p <token> --store-password-in-clear-text
```

See [docs/consuming-packages.md](https://github.com/PatrickSchop/AppPlatform/blob/main/docs/consuming-packages.md) for complete authentication instructions.

### 1. Create the database

Connect to your SQL Server and create an empty database named `TinyApp`.

```sql
CREATE DATABASE [TinyApp];
```

### 2. Run migrations

```powershell
dotnet build
dotnet exec bin/Debug/net10.0/TinyApp.dll --migrate
```

This creates the schema versioning tables and any custom migration scripts in `Database/Scripts/`.

### 3. Start the Functions runtime

```powershell
func start
```

The app runs on `http://localhost:7071`.

- **`/api/configuration`** â€” public endpoint returning app config
- **`/health`** â€” liveness probe
- **`/static/**`** â€” SPA hosting (files from `wwwroot/`)
- All other `/api/**` routes â€” require Entra authentication

### 4. Add your first entity

Create a new file in the `Data/` folder:

```csharp
namespace TinyApp.Data;

public class YourEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
```

Add it to `AppDbContext`:

```csharp
public DbSet<YourEntity> YourEntities { get; set; } = null!;
```

Create a migration script in `Database/Scripts/101_CreateYourEntity.sql`:

```sql
IF NOT EXISTS (SELECT * FROM sys.objects
               WHERE object_id = OBJECT_ID(N'[dbo].[YourEntities]') AND type = N'U')
BEGIN
    CREATE TABLE [dbo].[YourEntities] (
        [Id]         UNIQUEIDENTIFIER NOT NULL PRIMARY KEY DEFAULT NEWID(),
        [Name]       NVARCHAR(200)    NOT NULL,
        [CreatedUtc] DATETIME2        NOT NULL DEFAULT GETUTCDATE()
    );
END
```

Run migrations again:

```powershell
dotnet build
dotnet exec bin/Debug/net10.0/TinyApp.dll --migrate
```

### 5. Add an endpoint

Create `Api/YourEndpoints.cs`:

```csharp
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using TinyApp.Data;
using PS.AppPlatform.Endpoints;

namespace TinyApp.Api;

public class YourEndpoints(AppDbContext db) : PlatformEndpoints
{
    [HttpGet]
    [Authorize]
    public async Task<IActionResult> List()
    {
        var items = await db.YourEntities.ToListAsync();
        return Ok(items);
    }
}
```

Register it in `AppServiceBuilder.cs`:

```csharp
public override void BuildServices(IServiceCollection services, IConfiguration configuration)
    => services.AddScoped<YourEndpoints>();
```

Restart `func start` and test:

```bash
curl http://localhost:7071/api/your
```

### 6. Add a background task handler

Create `Tasks/YourTaskHandler.cs`:

```csharp
using TinyApp.Data;
using PS.AppPlatform.Tasks;

namespace TinyApp.Tasks;

public class YourTaskHandler : ITaskHandler<YourEntity>
{
    public async Task HandleAsync(YourEntity entity, TaskHandlerContext context, CancellationToken ct)
    {
        // Do work, report progress
        await context.UpdateProgressAsync(50);
        
        // More work...
        await context.UpdateProgressAsync(100);
    }
}
```

Register it in `AppServiceBuilder.cs`:

```csharp
public override void RegisterBackgroundTasks(IBackgroundTaskCollection tasks)
    => tasks.AddBackgroundTask<YourTaskHandler>("your-task");
```

### 7. Set up authentication

**Tenant and client IDs must be configured before deployment.**

See `docs/auth-setup.md` (in your PS.AppPlatform repository) for the Entra app registration and role setup runbook.

In `appsettings.json`, set:

```json
"authentication": {
  "azureEntraId": {
    "tenantId": "your-tenant-id",
    "clientId": "your-app-id",
    "additionalAudiences": [ "api://your-app-id" ]
  },
  "requiredRole": "your-app.user"
}
```

Leave `requiredRole` empty (`""`) to require authentication only, with no App Role check — for
example when any signed-in Microsoft account (work, school or personal) should be able to use
the app. Set `tenantId` to `common` in that case, since a specific tenant GUID would reject
personal Microsoft accounts and accounts from other organizations.

### 8. Deploy to Azure

Provisioning and code deployment are separate steps:

1. **Provision Azure resources once**, from your `PS.AppPlatform` clone (not this repo) — see
   `docs/provisioning.md` there. This creates the app's own resource group, Function App,
   database, storage account and managed identity via `infra/app.bicep`.
2. **Deploy code** via `.github/workflows/deploy.yaml` in this repo, which builds, tests,
   publishes and deploys to the Function App provisioned in step 1:

```powershell
git push
```

The workflow does not run database migrations yet (see the `TODO (Step 21)` note in
`deploy.yaml`) — run `dotnet exec <TinyApp.dll> --migrate` against the deployed database manually after
each schema change until that lands.

The default database SKU is Basic (provisioned, always on). For a zero-idle-cost alternative,
deploy with `sqlFreeOffer=true` to use the Azure SQL free serverless offer (auto-pauses after
an hour, resumes in up to a minute). See
[provisioning](https://github.com/PatrickSchop/AppPlatform/blob/main/docs/provisioning.md)
in the platform repository.

## Signals (off by default)

With signals, a front-end hears within about a second that data changed. To turn them on:

1. In `appsettings.development.json`, add this section. It needs Azurite's table service on your machine.

   ```json
   "signals": {
     "enabled": true,
     "connectionString": "UseDevelopmentStorage=true"
   }
   ```

2. Define a topic, for example in `Api/Topics.cs`:

   ```csharp
   using PS.AppPlatform.Signals;

   namespace TinyApp.Api;

   public static class Topics
   {
       public static readonly SignalTopic Items = new("items", SignalScope.Tenant);
   }
   ```

3. Register it in `BuildServices` of `AppServiceBuilder.cs` with `services.AddSignalTopic(Topics.Items);`. The file
   needs `using PS.AppPlatform.Signals;` and `using TinyApp.Api;`.
4. In the class that saves the data, add `using PS.AppPlatform.Signals;` and the constructor parameter
   `ISignalPublisher signals`. After `SaveChangesAsync`, raise the signal:
   `await signals.RaiseAsync(Topics.Items, ct);`.
5. In Azure, deploy `infra/app.bicep` with `signalsEnabled=true` before you deploy the code. It creates the table
   and sets the `signals__*` settings.
   For an app that is already deployed, set `signals__enabled` = `true` and `signals__tableServiceUri` =
   `https://<app>storage.table.core.windows.net` by hand instead: deploying the bicep again replaces all app settings.
   If you do deploy it again, pass all the app's own parameters, always include `signalsEnabled=true`, and set again
   every setting that was added by hand.
6. In the front-end, reload on a signal. In an Angular component, for example the example page:

   ```typescript
   import { onServerSignal } from '@patrickschop/app-client-angular';

   constructor() {
     onServerSignal('items', () => void this.ngOnInit());
   }
   ```

   Call the method that loads your data. While signals are off, `onServerSignal` throws.

See [signals.md](https://github.com/PatrickSchop/AppPlatform/blob/main/docs/signals.md) in the platform repository.

An app that registers a topic while signals are off, or turns them on without storage, does not start. The error
names the setting.

<!--#if (TenancyEnabled)-->
## Tenancy

This app was generated with `--tenancy TENANCY-MODE-PLACEHOLDER`, so every request is checked against the
registry in the management app: who the user is, which tenant they work in and which roles they
hold there.

What the option added:

- `Manifest.cs`: the app's key, its tenancy mode and its roles (`editor`, `viewer`). It is sent to
  the management app on every deploy.
- `Data/Item.cs`, `Database/Scripts/110_CreateItems.sql` and `Api/Items*.cs`: a small example of
  tenant-owned data. `GET /api/items` is open to any registered user; `POST` needs `editor`. Delete
  them when you have your own entities.
- `PlatformTenancy` in the `.csproj` and `AddPlatformTenancy` in `Program.cs`.
- A `tenancy` section in `appsettings.json`, and in `appsettings.development.json` a local user
  directory so you can run without the management app.
- `register: true` in `.github/workflows/deploy.yaml`.

**Local development:** in `appsettings.development.json`, replace the zero `oid` and `tid` of the
example user with yours (sign in once and read them from the "No access" page, or from your token).

**Once per environment:** the management app must trust this app's deploy principal, and the SPA
registration needs this app's origin as a redirect URI. See [docs/deployment.md](docs/deployment.md)
and `docs/multi-tenancy.md` in the platform repository.

<!--#endif-->
## Project layout

```
TinyApp/
  Program.cs                    # Entry point, DI setup
  AppServiceBuilder.cs          # Custom service and task registration
  appsettings.json              # Configuration: auth, database, tasks
  host.json                     # Functions runtime settings
  local.settings.json           # Development secrets (git-ignored)
  
  Data/
    AppDbContext.cs             # EF Core context
    [YourEntity.cs]             # Your domain entities
  
  Api/
    [YourEndpoints.cs]          # HTTP endpoints (inherit PlatformEndpoints)
  
  Tasks/
    [YourTaskHandler.cs]        # Background task handlers
  
  Database/
    Scripts/
      100_InitialSchema.sql     # Your migrations (core: 000-099, app: 100+)
  
  .github/workflows/
    deploy.yaml                 # CI/CD pipeline (code only — infra is provisioned separately)
```

## See also

- [PS.AppPlatform source](https://github.com/PatrickSchop/AppPlatform)
- [Background task lease renewal](docs/lease-renewal.md) (in platform repo)
- [Authentication setup](docs/auth-setup.md) (in platform repo)

