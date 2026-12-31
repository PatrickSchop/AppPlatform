# Client signals: tell a waiting front-end within a second that something changed

**Status:** complete on 2026-12-29, released as 0.4.0; repairs in 0.4.1. Steps: [client-signals-v1/README.md](client-signals-v1/README.md). Progress:
[client-signals-v1-progress.md](client-signals-v1-progress.md).

## Context

Front-ends learn about changes by polling. `TaskPoller` (`clients/app-client/src/task-poller.ts`) asks
for all tasks every second while one runs and every 30 seconds otherwise. Each poll queries SQL, and
anything other than tasks has no mechanism at all.

This plan adds a general signal: back-end code says "topic X changed", and a front-end waiting on X
knows within about a second, whichever server either of them is on. An unused app must still cost
nothing: no fixed-price resource, no loop that runs without a client, and nothing that keeps a
serverless database awake.

Two things in the current code get in the way:

- **Task reads also run tasks.** `GET /api/tasks` awaits `CheckAndStartTasksAsync`, which returns only
  when the claimed tasks have finished, and `TaskCheckGate` makes other reads on that instance wait
  too. A fast signal is useless if the read that follows it blocks.
- **The task timer is a safety net that does not work.** `ScheduledTaskCheck` should run every 5 minutes,
  but the operator's metrics (December 2026) show no function executions and no database CPU until
  someone uses the app. If it did work, it would open SQL every 5 minutes and a serverless database
  would never pause.

Not in scope: messages with content, guaranteed delivery, chat-like traffic, browser push
notifications, and a move away from the Windows Consumption (Y1) plan.

## Decisions

### D1. Servers signal each other through Azure Table Storage

**Problem.** Every instance with a waiting client must hear a signal, so the transport has to broadcast.
Queues do not: one consumer gets each message.

| Option | Fixed cost per month | Broadcast | Verdict |
|---|---|---|---|
| **Table Storage, polled every 250 ms while a client waits** | none; about €0.0003 per 10,000 reads | yes, all instances read the same rows | **chosen** |
| Azure SQL table, polled | none extra | yes | rejected: keeps a serverless database awake and uses up its free allowance |
| Storage queue, Service Bus Basic | none | no | rejected |
| Service Bus Standard (topics) | about €9 | yes, with a subscription per instance to create and clean up | rejected: fixed cost |
| Redis pub/sub | about €13 (Managed Redis B0) | yes | rejected: fixed cost. The older Azure Cache for Redis is retired in September 2028 |
| Event Grid | none at low volume | no: a webhook reaches one instance | rejected |
| Azure SignalR Service | Free tier: 20 connections, 20,000 messages a day. Standard: about €45 | yes, straight to browsers | not now; the upgrade path (D7) |

Prices: Azure retail price list, West Europe, December 2026.

**Decision.** Use the storage account each app already has. Its identity already has the table role, and
Azurite covers local development. One instance polling for 176 hours a month does about 2.5 million
reads, roughly €0.08. The interval is a setting, 250 ms by default. The transport sits behind an interface, so Redis or Service Bus can be added later
without touching app code.

### D2. A signal carries no data

It says only that a topic has a new version. The client then reads the data through the normal,
authorized endpoint. Several quick changes may arrive as one signal. This keeps tenant data out of the
channel and makes a missed signal harmless.

### D3. Clients wait with long polling, and only while someone is there

**Problem.** Azure Functions bills waiting time. One tab waiting 8 hours a day, 22 days a month, at
512 MB is about 317,000 GB-s. The free grant is 400,000 GB-s, shared by all apps in the subscription.
In the worst case, ten such tabs cost about $44 a month. Concurrent waits on one instance should share
memory and cost less; P01 measures that.

**Decision.** A request waits at most 30 seconds, then the client asks again. The client waits only while
the tab is visible and the user was active in the last 5 minutes, or while a task it is following runs.
When the user returns, it refreshes at once. Tabs of one browser do not share a wait in v1.

### D4. The server decides who may listen to what

Apps register their topics in code, each scoped to a user, a tenant or the whole app. The client sends
only the topic name; the server adds the tenant or user from the request context. An unknown topic is
refused. Waiting requires the same sign-in and role as other endpoints.

### D5. Reading tasks no longer runs them

The breaking change below is accepted by the operator.

The client starts work with the existing `POST /api/tasks/check`, without waiting for the answer, and
reads separately. The `GET` endpoints become pure reads. **This breaks older clients:** a front-end on
an old client package would never start its tasks, so package versions must move together.

### D6. The task timer is removed

Decided by the operator. Tasks run only while someone uses the app. A task left behind, because its
worker stopped or everyone closed the app, waits until a client next opens the app. The client therefore
calls `tasks/check` when it starts, when the user returns, after creating or resuming a task, and with
each slow refresh. That call also reclaims tasks whose worker stopped. An app that must run work
unattended needs its own trigger; the platform does not provide one.

### D7. Move to Azure SignalR Service when an app gets busy

Consider it when an app's waiting time costs more than the Standard tier, or when a second of delay is
too much. `SignalClient` hides long polling, so app code would not change. Not built now.

### D8. Signals are off unless an app turns them on, and never half on

Decided by the operator. An app that does not use signals gets no signal infrastructure, and an app that
starts using them later cannot do so with a broken setup unnoticed. There is no mode in which signals
silently reach clients on the same instance only.

The setting is `signals:enabled`, default `false`.

| Situation | Behaviour |
|---|---|
| Off, no topics registered by the app | Works as an app without signals. The platform's own `tasks` signals do nothing, no table is opened, and `TaskPoller` polls at its normal intervals |
| Off, but the app registers a topic | The host does not start; the error names the topic and the setting |
| On, but the storage setting is missing or invalid | The host does not start; the error names the setting |
| On, but the table cannot be reached at run time | Raising logs an error and does not fail the caller; waiting answers 503, so the client backs off and `TaskPoller` falls back to polling |
| Off, and a client calls the wait endpoint | 404 with error code `signals_disabled` |
| Off, and front-end code subscribes to a topic | `SignalClient` throws an error that names the setting |

These start-up checks apply to the running host, not to `--migrate`, which runs in the deploy workflow
without the app's settings. The server publishes the state as `signals.enabled` in `/configuration.json`;
a missing value means off, so the client never calls the endpoint of an app without signals.

`infra/app.bicep` gets a parameter `signalsEnabled`, default `false`. Only when it is `true` does it create
the table and set the storage setting. The two samples turn signals on, locally through Azurite. The
management app and the `tinyapp` template leave them off; the template therefore registers and raises no
topic, and its documentation says how to turn signals on.

### D9. The platform moves to .NET 10 first

Decided by the operator. .NET 9 reached end-of-life on 10 November 2026, and `az` refuses to create apps on it.
.NET 10 has long-term support until November 2028. The upgrade is step P01b, before any signal code. It covers
everything the platform builds: the libraries, samples, tests, the management app, and the `tinyapp` template, whose
framework is already .NET 10 but whose packages are not. Packages that follow the .NET version (Entity Framework
Core, ASP.NET Core authentication) move to their latest 10.0 patch; others move only when .NET 10 needs it.

It reaches production together with the signals, in P10: one deployment of the management app instead of two. Other
apps are not touched; the release notes say that 0.4.0 needs .NET 10.

### D10. The plan runs without manual intervention

On 2026-12-29 the operator asked for the whole plan to run autonomously. That approves in advance, exactly as the
steps describe them:

- pushing the branch to `main`, which deploys the management app to production;
- publishing version 0.4.0 of the NuGet and npm packages;
- creating the verification app `SignalsCheck` with its database on the shared SQL server, and deleting both.

No step may need a person. Checks that needed a signed-in browser use a token from the operator's Azure CLI sign-in
(tested: it returns one for the shared API) and headless Chrome with the published client package. No change is made
to an Entra app registration.

The approval does not cover anything else. Execution still stops and asks when an attempt limit is reached, when
the management app is unhealthy after its deployment and the rollback in P10 does not fix it, or when a step would
have to change or delete something the plan does not name. The apps `scratchapp-api` and `stockanalysis-api` are never
touched. Tokens and ids are never written to a file or a report.

## Design

### A1. Raising a signal

```csharp
public interface ISignalPublisher
{
    Task RaiseAsync(SignalTopic topic, CancellationToken ct = default);
}
```

The scope comes from the ambient tenant context; an overload names the tenant or user, for background
work. Call it after the database commit. A failure is logged and never fails the caller. Clients waiting
on the same instance are woken directly, but the table is always written too. When signals are off, see D8.

### A2. Storage layout

One table, `signals`: one row per scoped topic holding a random version, plus one app-wide "something
changed" row. Raising writes the topic row first, then the app-wide row. An instance reads only the
app-wide row on each tick, and the topic rows only when it changed. The cost of a tick therefore does
not depend on the number of clients or topics.

One shared loop per instance runs while at least one client waits, and stops with the last one. It must
not use services that belong to a single request: an earlier detached task stalled that way (see gate D
in the multi-tenancy progress file).

### A3. Waiting

`GET /api/signals/wait` takes topics with the last version the client saw. It returns the changed
topics and versions, or 204 after 30 seconds. It compares versions before waiting, so a change between
two polls is never missed. It does not touch SQL. In tenancy modes the membership check still runs,
through its 5-minute cache.

Expected delay, excluding network and cold start: almost none on the same instance, up to about 300 ms
across instances (about 150 ms on average). A cold start affects only the first request.

### A4. Front-end

`SignalClient` in `app-client` holds one wait for all subscribed topics, applies D3, and backs off on
errors. Angular and React get thin wrappers. `TaskPoller` uses it when available and keeps a slow
refresh every 5 minutes as a safety net; with signals off (D8) it polls as it does today.

### A5. Tasks

Task creation, status changes and progress raise the `tasks` topic, progress at most once a second per
task. `TaskPoller` makes the `tasks/check` calls listed in D6.

## Steps

| Step | Outcome | Approval |
|---|---|---|
| P01 | A throwaway deployed app shows how waiting requests behave on Y1: billing with 1, 10 and 50 waits, scale-out, and whether a closed tab ends its wait. Results recorded; D3 confirmed or adjusted | given; done |
| P01b | Everything builds, tests and runs on .NET 10 with matching packages; no end-of-life package is left | no |
| P02 | Signal contracts, topic registration, the `signals:enabled` setting with its start-up checks (D8), and the table transport; tests prove delivery between two hosts on Azurite and each start-up failure | no |
| P03 | `GET /api/signals/wait` with topic scoping, and the state in `/configuration.json`; tests prove a user cannot listen to another tenant or user | no |
| P04 | Bicep creates the table only with `signalsEnabled`; the samples turn signals on; the template and the management app leave them off | no |
| P05 | Task reads no longer run tasks; task changes raise signals; current clients call `tasks/check` at the moments listed in D6 | no |
| P06 | The timer function, its package, its `checkSchedule` setting and every mention of it as a safety net are gone from platform, bicep, samples, template and docs | no |
| P07 | `SignalClient` in `app-client`, with the visibility, activity and back-off rules tested | no |
| P08 | `TaskPoller` uses signals; Angular and React wrappers | no |
| P09 | Sample page showing a live change, documentation (use, cost, when to move to SignalR), security review | no |
| P10 | Packages released, and a deployed app passes the checks below, all without a person | given in advance (D10) |

Steps run strictly in order. If P01 shows that waits are too expensive or do not end when a tab closes,
stop and revisit D3 before P02.

## Verification

On a deployed app:

- With two instances running, a change made through one reaches a client waiting on the other within one
  second in at least 95 of 100 tries.
- A running task shows progress while it runs, not only when it finishes.
- With all tabs closed, function executions drop to zero, and a serverless database pauses after its
  idle period.
- A task left unfinished when everyone closed the app runs when someone next opens it.
- A tab left open but unused stops waiting after 5 minutes and refreshes when the user returns.
- A user cannot receive signals from another tenant.
- The management app, with signals off, has no signals table, its task list still updates by polling, and
  its front-end never calls the wait endpoint.
