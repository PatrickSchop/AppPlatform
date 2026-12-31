# Signals

A signal tells waiting front-ends that something changed, usually within a second, whichever instance of the
app they are connected to. It carries no data: the client then reads through the normal, authorized endpoint.

## Turn them on

Signals are off unless an app turns them on. There is no setup in between: an app that is half set up does not
start.

| Where | What |
|---|---|
| Azure | deploy `infra/app.bicep` with `signalsEnabled=true`, before the code. It creates the table and sets `signals__enabled` and `signals__tableServiceUri`. For an existing app, set these two settings by hand instead: deploying the bicep again replaces all app settings. |
| Local development | in `appsettings.development.json`: `"signals": { "enabled": true, "connectionString": "UseDevelopmentStorage=true" }`. Azurite must run: signals use its table service (port 10002), and the Functions host its blob and queue services (10000, 10001). |

| Situation | What happens |
|---|---|
| Off, no topics registered | an app without signals: `TaskPoller` polls, and the platform's own `tasks` signals do nothing |
| Off, but the app registers a topic | the host does not start; the error names the topic and `signals:enabled` |
| On, but the storage setting is missing or invalid | the host does not start; the error names the setting |
| On, but the table cannot be reached | raising logs an error and does not fail the caller; waiting answers 503, clients back off, and `TaskPoller` polls until it works again |
| On, and a resource topic has no resolver | the host does not start; the error names the topic and `AddSignalResourceResolver` |
| Off, and a client calls the wait endpoint | 404 `signals_disabled` |
| Off, and front-end code subscribes to a topic | `SignalClient` throws an error that names the setting |

`--migrate` does not check these settings, because the deploy workflow does not have them. The server tells the client
in `/configuration.json`: `"signals": { "enabled": true }`. For `ng serve`, copy that file from the running back-end
(see [creating-an-app.md](creating-an-app.md#front-end)); without it the client takes signals as off.

## Use

Back-end: define a topic, register it, and raise it after the database commit.

```csharp
public static readonly SignalTopic Notes = new("notes", SignalScope.Tenant);

services.AddSignalTopic(Topics.Notes);        // in your ServiceBuilder

await db.SaveChangesAsync(ct);
await signals.RaiseAsync(Topics.Notes, ct);   // ISignalPublisher
```

| Scope | Who hears it |
|---|---|
| `App` | everyone who uses the app |
| `Tenant` | members of the request's tenant; without tenancy, everyone |
| `User` | the request's user; needs `TenancyMode.Single` or `Multi` |
| `Resource` | everyone whom the app's resolver admits to one resource, also without sign-in when the topic allows it |

Code without a request names the target: `signals.RaiseAsync(topic, SignalTarget.Tenant(tenantId))`. A task
handler does not need that for a tenant topic, because it runs in the tenant of its task. It has no user: for a
user topic, name one with `SignalTarget.User(userId)`. A failure is logged, not thrown.

Front-end:

```typescript
onServerSignal('notes', () => void this.load());   // Angular, in a constructor
useSignal('notes', () => void refetch());          // React
signals.subscribe('notes', () => void load());     // without a framework
```

The platform raises `tasks` itself; `TaskPoller` follows it.

## One resource, also without sign-in

A resource topic belongs to one thing: a project, a game, a poll. The app decides who may wait for it, and
the client says who it is with a header of its own. People who are not signed in may wait for it too, when
the topic allows it.

The sample `MultiTenantSample` does this for a project. An editor makes a share link for one project; anyone
who holds the link sees its name and status, live, without signing in.

**The topic.** A resource topic, and `AllowAnonymous` so that the anonymous endpoint serves it:

```csharp
public static readonly SignalTopic ProjectStatus = new("project-status", SignalScope.Resource)
{
    AllowAnonymous = true
};
```

**The resolver.** It says which resource a request may wait for, or null to refuse. It is registered once
per app, and a resource topic without one stops the host:

```csharp
public sealed class ProjectWaitResolver(ITenantContext tenantContext, ProjectAccess access)
    : ISignalResourceResolver
{
    public async Task<Guid?> ResolveAsync(HttpRequest request, SignalTopic topic, CancellationToken ct)
    {
        if (topic.Name != Topics.ProjectStatus.Name)
        {
            return null;
        }

        // A share token opens one project, whoever holds it.
        if (request.Headers.TryGetValue("X-Share-Token", out var token))
        {
            var share = await access.FindShareAsync(token.ToString(), ct);
            return share?.ProjectId;
        }

        // A signed-in user may wait for a project of its own tenant.
        var tenantId = tenantContext.TenantId;
        if (tenantId is Guid id
            && request.Headers.TryGetValue("X-Project-Id", out var projectId)
            && Guid.TryParse(projectId.ToString(), out var wanted))
        {
            return await access.OwnsAsync(id, wanted, ct) ? wanted : null;
        }

        return null;
    }
}
```

**The registration**, in the service builder:

```csharp
services.AddSignalTopic(Topics.ProjectStatus);
services.AddSignalResourceResolver<ProjectWaitResolver>();
```

**Raising.** After the commit, with the id of the resource:

```csharp
await signals.RaiseAsync(Topics.ProjectStatus, SignalTarget.Resource(id), ct);
```

**The client.** The token goes in a header of its own, and the client waits on the anonymous endpoint:

```typescript
const api = new ApiClient({ baseUrl: config.api?.root ?? '' });
const signals = new SignalClient({ api, enabled: config.signals?.enabled === true, anonymous: true });
signals.subscribe('project-status', () => { signals.keepAlive(); void loadStatus(); },
  { headers: () => ({ 'X-Share-Token': token }) });
```

A page without a build step does the same by hand: it waits on
`GET /api/signals/anonymous/wait?topic=project-status:<version>` with the header, and reads the status after
every change. The sample page is `samples/MultiTenantSample/wwwroot/index.html`.

| Rule | What it means |
|---|---|
| The id is a GUID that is unique across tenants | the platform does not check that it belongs to the caller's tenant: **the resolver must** |
| The resolver runs on every wait, for every resource topic | cache its answer, also a refusal, with a limit on the number of entries; do not log the token |
| `GET /api/signals/wait` | needs sign-in; serves every topic of the app, at most 20 topics in one request |
| `GET /api/signals/anonymous/wait` | no sign-in; serves only resource topics with `AllowAnonymous`, at most 5 topics in one request |
| A refusal is a 403 | it names the refused topics and does not tell whether the resource exists |

More:

- **Send a header of your own, not `Authorization`.** A front-end on another origin must add that header to
  `httpAccessControl:allowHeaders`. That setting replaces the default `Content-Type, Authorization`, so repeat
  those two.
- **A page that people only look at** calls `keepAlive()` in the listener and gets a longer `idleAfterMs`, so
  that it goes on waiting. `hold()` keeps waiting while the tab is hidden, for a screen that must wait anyway;
  it costs the same running time as a visible tab.
- **After a refusal** the listener of that topic runs once and waiting for it stops, until a new `subscribe` or
  a `reset()`.
- **`keepAlive()` is a new member of `PlatformSignals`**, so a typed test fake needs it.
- **Access that is withdrawn** ends at the latest after the resolver's cache time plus `waitSeconds`: the
  client may hear one more change.

## What to expect

- Several quick changes may arrive as one signal. Always read the current state.
- Delivery is not guaranteed. The listener also runs once shortly after subscribing, also when waiting fails, and when the user returns to
  the tab. Do not use signals for messages that must arrive.

## Settings

Section `signals`. The samples have signals on, through Azurite. The management app and new apps from the template
have them off.

| Setting | Default | Meaning |
|---|---|---|
| `enabled` | `false` | whether the app uses signals; when false, the other settings are ignored |
| `tableServiceUri` | none | the table service of the app's storage account, read with the app's identity; not together with connectionString |
| `connectionString` | none | development only: `UseDevelopmentStorage=true` |
| `tableName` | `signals` | created when missing; 3 to 63 letters and digits, starting with a letter; not tables, which Azure reserves |
| `pollIntervalMs` | 250 | how often an instance with a waiting client looks for changes (50 to 10000) |
| `waitSeconds` | 30 | how long one request waits (1 to 60) |

## How it works

Every scoped topic has a random version in one storage table, and one extra row changes with every signal. The
client sends the versions it knows to `GET /api/signals/wait`, which answers when one differs, or with 204 after
`waitSeconds` (30 by default). While at least one client waits, an instance reads the extra row every
`pollIntervalMs` (four times a second by default). When nobody waits, nothing runs. The endpoint does not use the
app's database. With tenancy, the membership check runs as on every request, through its cache.

## Cost

An app with signals off has no table and no waiting requests. In an unused app, signals run nothing. While someone
uses it, a waiting request is billed as running time: in our measurement of December 2026, one waiting client used
about 900 GB-s an hour, so a tab that waits 176 hours a month (8 hours a day, 22 days) uses about 158,600 GB-s, and
clients that wait at the same time share memory and use less: about 650 GB-s each per hour with 10 clients, and 450
with 50.
The free grant of 400,000 GB-s a month is shared by all apps in the subscription. That is about 2.5 such tabs. The
table reads of one instance that polls 176 hours a month cost about €0.08. A tab stops waiting when it is hidden,
and 5 minutes after the last activity, unless a task runs.

Waiting requests also occupy an instance: by default it handles 100 requests at a time. Azure may add instances much
earlier: in our measurement, 10 waiting clients were spread over 5.

Anonymous clients cost the same as signed-in ones: they wait on the same endpoint, with the same table. The tick
reads one row per waited key after a change, and a row per resource and topic stays in the table (a few hundred
bytes).

## When to move to Azure SignalR Service

Consider it when waiting time costs more than its Standard tier (about €45 a month in December 2026), or when a
second of delay is too much. `SignalClient` hides the transport, so app code would not change. Another shared
store, for example Redis, implements `ISignalTransport`.
