# Step P04: a switch for signals in bicep; the samples turn them on

**Depends on:** P03.
**Container plan:** D1, D8, Steps (P04).
**Start patch:** `runs/P04/start.patch`, the tested code of this step. Apply it, then complete and test it; do not type the
code below again. It covers infra, samples, template and documentation.
**Planner:** not needed.
**Approval needed:** no. Nothing is deployed; the bicep is only compiled.

## Goal

`infra/app.bicep` creates the signals table and its settings only with `signalsEnabled=true`. The two samples turn
signals on, locally through Azurite, and show the pattern: register a topic, raise it after the commit. The
`tinyapp` template and the management app leave signals off. The template therefore registers and raises no topic,
because a registered topic would stop its host (D8); its README says how to turn signals on.

## Risks

None.

## Files

| File | Change |
|---|---|
| `infra/app.bicep` | parameter `signalsEnabled`; the table and two app settings depend on it |
| `appsettings.development.json` in `samples/SampleApp` and `samples/MultiTenantSample` | `signals` section |
| `samples/SampleApp/Topics.cs`, `samples/MultiTenantSample/Topics.cs` | new |
| `samples/SampleApp/SampleServiceBuilder.cs`, `samples/MultiTenantSample/MultiTenantServiceBuilder.cs` | register the topic |
| the three files in task 5 | raise it |
| `templates/content/tinyapp/README.md` | how to turn signals on |
| `templates/test-template.sh` | checks that a generated app has signals off |
| `src/PS.AppPlatform/README.md`, `docs/provisioning.md` | the setting and the parameter |

Do not change any other file under `templates/content/tinyapp`, or anything under `apps/Management`.

## Tasks

### 1. `infra/app.bicep`

After the line `param managementAudience string = ''`:

```bicep

@description('Set to true for an app that uses signals: creates their table and sets the signals__* settings. Leave false for an app that registers no signal topic.')
param signalsEnabled bool = false
```

Before the comment that starts with `// Only a serverless database pauses;`:

```bicep
// Signals between the instances of this app (PS.AppPlatform, "signals" settings): on with their
// table, or off without it. The table is read and written with the app's identity (tableDataRole).
var signalsSettings = !signalsEnabled ? [] : [
  {
    name: 'signals__enabled'
    value: 'true'
  }
  {
    name: 'signals__tableServiceUri'
    value: 'https://${storageAccount.name}.table.${environment().suffixes.storage}'
  }
]

```

After the `blobContainer` resource:

```bicep

resource signalsTable 'Microsoft.Storage/storageAccounts/tableServices/tables@2021-06-01' = if (signalsEnabled) {
  name: '${storageAccount.name}/default/signals'
}
```

At the end of `appSettings`, change `], tenancySettings)` to `], tenancySettings, signalsSettings)`.

### 2. Development settings of the samples

In both `appsettings.development.json` files, directly before the line `"azureIdentity": {},`:

```json
  "signals": {
    "enabled": true,
    "connectionString": "UseDevelopmentStorage=true"
  },
```

### 3. Topics

`samples/SampleApp/Topics.cs` (new):

```csharp
using PS.AppPlatform.Signals;

namespace SampleApp;

/// <summary>What clients can wait for. Raise a topic after the database commit.</summary>
public static class Topics
{
    public static readonly SignalTopic Notes = new("notes", SignalScope.Tenant);
}
```

`samples/MultiTenantSample/Topics.cs` (new) is the same, with namespace `MultiTenantSample` and the field
`public static readonly SignalTopic Projects = new("projects", SignalScope.Tenant);`.

### 4. Register them

- `samples/SampleApp/SampleServiceBuilder.cs`: add `using PS.AppPlatform.Signals;` and replace
  `BuildServices` by

  ```csharp
      public override void BuildServices(IServiceCollection services, IConfiguration configuration)
      {
          services.AddScoped<NotesEndpoints>();
          services.AddSignalTopic(Topics.Notes);
      }
  ```

- `samples/MultiTenantSample/MultiTenantServiceBuilder.cs`: add the same `using`, and after
  `services.AddScoped<ReportsEndpoints>();` the line `services.AddSignalTopic(Topics.Projects);`.

### 5. Raise them

In each file add `using PS.AppPlatform.Signals;`, add `ISignalPublisher signals` as the last parameter of the
class's primary constructor, and add the line directly after `await db.SaveChangesAsync(ct);`:

| File | Method | Line |
|---|---|---|
| `samples/SampleApp/Api/NotesEndpoints.cs` | `CreateAsync` | `await signals.RaiseAsync(Topics.Notes, ct);` |
| `samples/SampleApp/Tasks/WordCountTaskHandler.cs` | `HandleAsync` | `await signals.RaiseAsync(Topics.Notes, ct);` |
| `samples/MultiTenantSample/Api/ProjectsEndpoints.cs` | `CreateAsync` | `await signals.RaiseAsync(Topics.Projects, ct);` |

### 6. `templates/content/tinyapp/README.md`

Before the line `<!--#if (TenancyEnabled)-->` that stands directly above `## Tenancy`:

````markdown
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
   public static readonly SignalTopic Items = new("items", SignalScope.Tenant);
   ```

3. Register it in `AppServiceBuilder.cs` with `services.AddSignalTopic(Topics.Items);`.
4. After `SaveChangesAsync`, raise it: `await signals.RaiseAsync(Topics.Items, ct);`, with `ISignalPublisher signals`
   from the constructor.
5. In Azure, deploy `infra/app.bicep` with `signalsEnabled=true` before you deploy the code. It creates the table
   and sets the `signals__*` settings.

An app that registers a topic while signals are off, or turns them on without storage, does not start. The error
names the setting.

````

### 7. `templates/test-template.sh`

In the loop, before the line `csproj="$app/TT$tenancy.csproj"`:

```bash
  # Signals are off in a generated app: a registered topic would stop the host. The README says how to turn them on.
  lacks "$app/AppServiceBuilder.cs" AddSignalTopic
  lacks "$app/appsettings.json" '"signals"'
  lacks "$app/appsettings.development.json" '"signals"'
  has "$app/README.md" "signalsEnabled=true"

```

In the part `=== --frontend angular`, after the line `has "$app/WebApp/public/configuration.json" "TTangular"`:

```bash
if grep -rq onServerSignal "$app/WebApp/src"; then fail "the generated WebApp subscribes to a signal, but signals are off"; fi
```

### 8. Documentation

`src/PS.AppPlatform/README.md`, in the list under "Configuration", after `staticContent`:

```markdown
- **`signals`** (optional, off by default): `enabled`, `tableServiceUri` (the app's storage account; `connectionString` in development), `tableName`, `pollIntervalMs` (250), `waitSeconds` (30). The host does not start when signals are on without storage, or when the app registers a topic while they are off.
```

`docs/provisioning.md`, before the line "The deployment creates, all inside `<AppName>`:":

```markdown
An app that uses signals also passes `signalsEnabled=true`. Without it the app has no signals table, and an app that
registers a signal topic does not start.

```

and in the list below that line, replace the storage account item by:

```markdown
- Storage account (`<app>storage`) with a blob container (`web-<app>`) for SPA static
  content and this app's own `AzureWebJobsStorage`; with `signalsEnabled=true` also a table (`signals`)
```

## Verify

```bash
az bicep build --file infra/app.bicep --stdout 2>/dev/null > /tmp/app.json
node -e "
const t = JSON.parse(require('fs').readFileSync(process.argv[1], 'utf8')), list = Object.values(t.resources);
console.log(t.parameters.signalsEnabled.defaultValue, list.find(r => r.type.endsWith('/tables')).condition);
console.log(t.variables.signalsSettings.startsWith('[if(not(parameters(\'signalsEnabled\')), createArray(),'));
" /tmp/app.json     # prints: false [parameters('signalsEnabled')]   and then: true
for f in SampleApp MultiTenantSample; do node -e "console.log(JSON.parse(require('fs').readFileSync('samples/$f/appsettings.development.json','utf8').replace(/^\uFEFF/,'')).signals.enabled)"; done   # prints true twice
git status --short apps/Management     # prints nothing
bash templates/test-template.sh | tail -1    # prints: All tenancy variants and the Angular front-end are as expected.
```

Then run the .NET block of the standard commands.

**Expected:** build 0 warnings; tests 97 and 304 passed, 0 skipped.

## Done when

- [ ] The commands print what is stated.
- [ ] CI is green; it also lints the bicep.

## Commit

```
P04: signalsEnabled in bicep, off by default; the samples turn signals on and raise their topics
```
