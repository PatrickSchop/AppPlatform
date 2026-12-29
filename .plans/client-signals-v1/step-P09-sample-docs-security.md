# Step P09: live sample page, documentation and security review

**Depends on:** P08.
**Container plan:** D7, D8, Steps (P09).
**Approval needed:** no.

## Goal

The page of SampleApp updates by itself when someone else adds a note. `docs/signals.md` explains how to turn
signals on, use, cost and when to move to Azure SignalR Service. A security review
of the whole branch is recorded, and its confirmed findings are fixed.

## Files

| File | Change |
|---|---|
| `samples/SampleApp/wwwroot/index.html` | live list |
| `templates/content/tinyapp/README.md` | the front-end line and a link |
| `docs/signals.md` | new |
| `README.md`, `docs/creating-an-app.md`, `docs/security.md` | links and rules |
| `.plans/client-signals-v1/P09-review.md` | new: the review record |

## Tasks

### 1. The live page: `samples/SampleApp/wwwroot/index.html`

The live page is SampleApp's own, not the example page of `starters/angular`: the `tinyapp` template is a copy of
that starter and has signals off (D8), so a subscription there would throw in every new app. Do not change
`starters/**` in this step.

The form on this page has never worked: `<h1>` and the title field share the id `title`, and the API reads `Title` and
`Body`, not `title` and `body`. Repair that too, or nobody can add a note:

| Replace | By |
|---|---|
| `<h1 id="title">Sample App</h1>` | `<h1 id="appTitle">Sample App</h1>` |
| `body: JSON.stringify({ title, body, wordCount: null, createdUtc: new Date().toISOString() })` | `body: JSON.stringify({ Title: title, Body: body })` |

In `loadConfig`, replace the line that starts with `document.getElementById('title').innerText` by:

```js
                document.getElementById('appTitle').textContent = config.title || 'Sample App';
                if (config.signals?.enabled) followNotes();
```

Before `async function startWordCount() {`:

```js
        // The live part: reloads the notes when anyone adds one. Apps with a build step use SignalClient of
        // @patrickschop/app-client instead; this shows what it does. It asks only while someone is here.
        let lastActivity = Date.now();
        for (const name of ['pointermove', 'keydown', 'visibilitychange']) {
            document.addEventListener(name, () => { lastActivity = Date.now(); });
        }
        const isAway = () => document.hidden || Date.now() - lastActivity > 5 * 60_000;
        const pause = ms => new Promise(resolve => setTimeout(resolve, ms));

        async function followNotes() {
            let version = '';
            while (true) {
                if (isAway()) { await pause(1000); continue; }
                try {
                    const resp = await fetch(`${apiRoot}/signals/wait?topic=notes:${version}`);
                    if (resp.status === 204) continue; // nothing changed in 30 seconds
                    if (!resp.ok) throw new Error(`HTTP ${resp.status}`);
                    version = (await resp.json()).topics.notes;
                    await loadNotes();
                } catch (e) {
                    console.warn('Waiting for signals failed; trying again', e);
                    await pause(10_000);
                }
            }
        }
```

### 2. `docs/signals.md` (new)

````markdown
# Signals

A signal tells waiting front-ends that something changed, usually within a second, whichever instance of the
app they are connected to. It carries no data: the client then reads through the normal, authorized endpoint.

## Turn them on

Signals are off unless an app turns them on. There is no setup in between: an app that is half set up does not
start.

| Where | What |
|---|---|
| Azure | deploy `infra/app.bicep` with `signalsEnabled=true`, before the code. It creates the table and sets `signals__enabled` and `signals__tableServiceUri` |
| Local development | in `appsettings.development.json`: `"signals": { "enabled": true, "connectionString": "UseDevelopmentStorage=true" }`. Azurite's table service must run |

| Situation | What happens |
|---|---|
| Off, no topics registered | an app without signals: `TaskPoller` polls, and the platform's own `tasks` signals do nothing |
| Off, but the app registers a topic | the host does not start; the error names the topic and `signals:enabled` |
| On, but the storage setting is missing or invalid | the host does not start; the error names the setting |
| On, but the table cannot be reached | raising logs an error and does not fail the caller; waiting answers 503, clients back off, and `TaskPoller` polls until it works again |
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

Code without a request names the target: `signals.RaiseAsync(topic, SignalTarget.Tenant(tenantId))`. A task
handler does not need that, because it runs in the tenant of its task. A failure is logged, not thrown.

Front-end:

```typescript
onServerSignal('notes', () => void this.load());   // Angular, in a constructor
useSignal('notes', () => void refetch());          // React
signals.subscribe('notes', () => void load());     // without a framework
```

The platform raises `tasks` itself; `TaskPoller` follows it.

## What to expect

- Several quick changes may arrive as one signal. Always read the current state.
- Delivery is not guaranteed. The listener also runs when the user returns to the tab. Do not use signals for
  messages that must arrive.

## Settings

Section `signals`. The samples have signals on, through Azurite. The management app and new apps from the template
have them off.

| Setting | Default | Meaning |
|---|---|---|
| `enabled` | `false` | whether the app uses signals; when false, the other settings are ignored |
| `tableServiceUri` | none | the table service of the app's storage account, read with the app's identity |
| `connectionString` | none | development only: `UseDevelopmentStorage=true` |
| `tableName` | `signals` | created when missing |
| `pollIntervalMs` | 250 | how often an instance with a waiting client looks for changes |
| `waitSeconds` | 30 | how long one request waits |

## How it works

Every scoped topic has a random version in one storage table, and one extra row changes with every signal. The
client sends the versions it knows to `GET /api/signals/wait`, which answers when one differs, or with 204 after
30 seconds. While at least one client waits, an instance reads the extra row four times a second. When nobody
waits, nothing runs. The endpoint does not use the database.

## Cost

An app with signals off has no table and no waiting requests. An unused app costs nothing. While someone uses it, a waiting request is billed as running time:
P01-NUMBERS.
The free grant of 400,000 GB-s a month is shared by all apps in the subscription. The table reads of one
instance that polls 176 hours a month cost about €0.08. A tab stops waiting when it is hidden, and 5 minutes
after the last activity, unless a task runs.

Waiting requests also occupy an instance: by default it handles 100 requests at a time.

## When to move to Azure SignalR Service

Consider it when waiting time costs more than its Standard tier (about €45 a month in December 2026), or when a
second of delay is too much. `SignalClient` hides the transport, so app code would not change. Another shared
store, for example Redis, implements `ISignalTransport`.
````

Replace `P01-NUMBERS` by one sentence with the measured GB-s per client per hour and the monthly figure for one
tab, from `P01-results.md`.

### 3. Links and rules

- `README.md`: add `[signals](docs/signals.md),` to "Related docs", after the multi-tenancy link.
- `docs/creating-an-app.md`, table under "### Front-end", after the background task row:

```markdown
| Refresh a list when someone else changes it | Turn signals on and register a topic first, see [signals.md](signals.md); then `onServerSignal('items', () => void this.load())` in the constructor |
```

- `templates/content/tinyapp/README.md`, section "## Signals (off by default)", after item 5:

```markdown
6. In the front-end, reload on a signal: `onServerSignal('items', () => void this.load())` in the constructor of an
   Angular component. While signals are off, this call throws.

See [signals.md](https://github.com/PatrickSchop/AppPlatform/blob/main/docs/signals.md) in the platform repository.
```

- `docs/security.md`, before "## Code Review Checklist for Security":

```markdown
## Signals

`GET /api/signals/wait` tells a client that a topic changed, never what changed. The client sends topic names;
the server adds the tenant and user from the request context, so a client cannot ask for those of someone else.
Unknown topics are refused. The answer repeats the refused names, which is safe because names are limited to
`a-z`, `0-9` and `-`. With signals off the endpoint answers 404. `/configuration.json` is public and says whether
signals are on, but never where their table is.

**Residual risk:** a signed-in user can open many waiting requests. That costs running time and occupies
instances, as calling any other endpoint often does. A removed member can go on hearing that something changed
for as long as the membership cache lasts (5 minutes) plus one wait.

---
```

  and to the checklist:

```markdown
- [ ] A signal topic about tenant or user data has scope `Tenant` or `User`, not `App`
```

### 4. Security review

Review `git diff main...HEAD -- src clients infra samples templates` without editing. Write `P09-review.md` with
one row per question: question, verdict, evidence as `file:line`.

1. Can a request influence the tenant or user part of a `SignalKey`? Follow every value from the query.
2. Is a missing tenant or user always "nobody", never "everybody", in `SignalKey.Resolve` and its callers?
3. Does `WaitForSignals` pass the same middleware as other endpoints, without `[AllowAnonymous]`,
   `[TenantOptional]` or a policy? Is it absent from every `anonymousFunctions` list?
4. After a tenant switch, can an answer for the old tenant reach a listener (`SignalClient.reset`)?
5. `POST /api/tasks/check` runs tasks of all tenants. Does its answer expose any of them? It is anonymous in
   `MultiTenantSample` only: is that still acceptable?
6. Can a caller make the hub grow without limit: waiters after a disconnect, topics, table rows?
7. Do logs contain versions, tenant ids, tokens or connection strings?
8. Is `signals:connectionString` refused outside development? Is there a secret in bicep or settings?
9. Is any `App` topic, or any raise with a named target, wrong for the data behind it?
10. Is there any path on which signals are half on (D8)? Check each row of the table in `docs/signals.md` against the
    code and its test, and that no `ISignalTransport` other than `TableSignalTransport` is registered in `src/`.
11. Does `/configuration.json`, or a 404 or 503 of the wait endpoint, reveal a storage address or exception text?

Fix every confirmed finding in this step, each with a test that fails without the fix. Record accepted risks in
`P09-review.md`. If a fix would change a decision of the container plan, stop and report `NEEDS_USER`.

### 5. See it work

Start SampleApp as the README describes. Wait in the background, then add a note:

```bash
B=http://localhost:7071/api
V=$(curl -s "$B/signals/wait?topic=notes:" | grep -oE '"notes":"[^"]+"' | cut -d'"' -f4)
(time curl -s "$B/signals/wait?topic=notes:$V") > /tmp/wait.log 2>&1 &
sleep 3; curl -s -o /dev/null -X POST -H 'Content-Type: application/json' -d '{"Title":"t","Body":"live"}' $B/notes
wait %1 2>/dev/null; sleep 1; grep -E "topics|real" /tmp/wait.log
```

It prints `{"topics":{"notes":"<new version>"}}` and a real time between 3 and 4 seconds.

Then check that a wrong setup stops the host. Stop the host and start it twice more with one extra variable,
as in the README but without `&`:

| Extra variable | The host |
|---|---|
| `signals__enabled=false` | does not start; the log names `'notes'` and `signals:enabled` |
| `signals__tableServiceUri=x` | does not start; the log says `signals: tableServiceUri must be an absolute https URL.` |

Both start again without the variable. Record the two log lines in the progress file.

## Verify

Run the .NET block, the client block, and:

```bash
git status --short starters templates/content/tinyapp/WebApp    # prints nothing
bash templates/test-template.sh | tail -1    # prints: All tenancy variants and the Angular front-end are as expected.
grep -c "P01-NUMBERS" docs/signals.md        # prints 0
```

**Expected:** 97 and 310 (.NET, 0 skipped); 115, 57 and 25 (clients). Tests for review findings come on top.

## Done when

- [ ] All eleven review questions have a verdict with evidence.
- [ ] The local check prints the new version within a second after the note, and both wrong setups refuse to start.
- [ ] CI is green.

## Commit

```
P09: live sample page, signals documentation and security review
```
