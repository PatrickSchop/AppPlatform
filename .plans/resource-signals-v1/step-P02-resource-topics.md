# Step P02: Resource topics and their resolver

**Depends on:** P01 (order only).
**Container plan:** D3, D4, A1.
**Delivers:** R2 (resource scope), R3 (the resolver's contract and registration; P03 calls it).
**Approval needed:** no.
**Planner:** not needed.
**Start patch:** none.

## Goal

A signal topic is shared by the whole app, a tenant or a user. A live game needs a topic for one game. After this step
an app can declare a topic with scope `Resource`, raise it for one resource id, and register the class that will decide
who may wait for it. A wrong setup does not start. No endpoint serves these topics yet: P03 does that.

## Context

**Terms.** A *signal* says that a *topic* changed; it carries no data. The *scope* of a topic decides who shares one
version of it. A `SignalKey` is the scoped topic: partition and row key in one Azure table. A *resource* is anything the
app has with a GUID, such as a game. The *resolver* is the app's class that says which resource a request may wait for.

**Why the key has no tenant.** Anonymous clients have no tenant. The id is therefore unique across tenants, and the
platform cannot check that a resource belongs to the caller's tenant: only the resolver can.

**Read** (only these):

| File and lines | What for | Tasks |
|---|---|---|
| `src/PS.AppPlatform/Signals/SignalTopic.cs` (all, 52) | scope, topic, target | 1 |
| `src/PS.AppPlatform/Signals/SignalKey.cs` (all, 21) | key per scope | 2 |
| `src/PS.AppPlatform/Signals/SignalPublisher.cs:20-46` | how a target becomes a key; the warning | 3 |
| `src/PS.AppPlatform/Signals/ISignalPublisher.cs` (all, 16) | summaries to extend | 3 |
| `src/PS.AppPlatform/Signals/SignalTopicRegistry.cs` (all, 59) | registration and start-up check | 4 |
| `tests/PS.AppPlatform.Tests/SignalTests.cs:16-76`, `:133-177`, `:200-211`, `:263-341`, `:361-392` | helpers `Host`, `Raise`, `Key`, `Wait`, `StartHost`, and examples | 5 |

**Use:**

- `IServiceProviderIsService` (`Microsoft.Extensions.DependencyInjection`): `IsService(Type)` tells whether a service is
  registered without creating it. The start-up check is a singleton and the resolver is scoped, so the check must not
  resolve it.
- `SignalHub.WaitAsync(IReadOnlyDictionary<SignalKey, string> known, TimeSpan timeout, CancellationToken ct)`
  (`SignalHub.cs:30`): used by the test helper `Wait`; it needs no change.

**Project rules that apply here:**

- Warnings are errors; nullable is on. Public types and members get a `<summary>` in plain English.
- Publishing never throws: a signal without a target logs a warning and raises nothing.
- Wrong setups stop the host in `SignalTopicCheck.StartAsync` with an `InvalidOperationException` that names the topic
  and says what to do. Command runs such as `--migrate` start no host and are not checked.
- Some files use CRLF: keep what a file has. New files use LF.

## Files

| File | Change |
|---|---|
| `src/PS.AppPlatform/Signals/SignalTopic.cs` | scope `Resource`, `AllowAnonymous`, `SignalTarget.Resource` |
| `src/PS.AppPlatform/Signals/SignalKey.cs` | key of a resource topic |
| `src/PS.AppPlatform/Signals/SignalPublisher.cs`, `ISignalPublisher.cs` | target with a resource; texts |
| `src/PS.AppPlatform/Signals/ISignalResourceResolver.cs` | new |
| `src/PS.AppPlatform/Signals/SignalTopicRegistry.cs` | `AddSignalResourceResolver<T>()`, start-up check |
| `tests/PS.AppPlatform.Tests/SignalTests.cs` | tests |

## Tasks

### 1. `SignalTopic.cs`

```csharp
public enum SignalScope { App, Tenant, User, /* new, last: */ Resource }

// on SignalTopic
public bool AllowAnonymous { get; init; }   // default false

// on SignalTarget
public static SignalTarget Resource(Guid resourceId);
```

- Summary of `Resource`: everyone whom the app's `ISignalResourceResolver` admits to one resource. The id is a GUID that is
  unique across tenants; the platform does not check the tenant.
- Summary of `AllowAnonymous`: people who are not signed in may wait too, when the resolver admits them.
- Setting `AllowAnonymous = true` on a topic with another scope throws `ArgumentException`; the message names the topic and
  says that only scope `Resource` allows it. The check belongs in the `init` accessor (the constructor has set `Scope` by
  then). `false` is always accepted.

### 2. `SignalKey.cs`

`Resolve` gets an optional last parameter: `Guid? resourceId = null`. A `Resource` topic gives
`new SignalKey($"res-{id:N}", topic.Name)` in every `TenancyMode`, also `None`. A missing id and `Guid.Empty` give null.
The other scopes do not change. Existing callers do not pass the parameter, so a resource topic resolves to nobody there.

### 3. `SignalPublisher.cs` and `ISignalPublisher.cs`

- `RaiseAsync(topic, target)` passes the target's id as resource id too. A target of another scope than the topic still
  raises nothing.
- `RaiseAsync(topic)` without a target stays as it is: for a resource topic it logs the warning and raises nothing.
- The warning text becomes `Signal {Topic} not raised: its scope is {Scope}, and no matching tenant, user or resource is known here`.
- The summaries of `ISignalPublisher` name the resource next to the tenant and user, and say that a resource topic always
  needs a target.

### 4. `ISignalResourceResolver.cs` (new) and `SignalTopicRegistry.cs`

```csharp
namespace PS.AppPlatform.Signals;

public interface ISignalResourceResolver
{
    /// <summary>The resource this request may wait for on this topic, or null to refuse.</summary>
    Task<Guid?> ResolveAsync(HttpRequest request, SignalTopic topic, CancellationToken ct);
}

// in SignalServiceCollectionExtensions
public static IServiceCollection AddSignalResourceResolver<TResolver>(this IServiceCollection services)
    where TResolver : class, ISignalResourceResolver;
```

The documentation comment of the interface tells the app developer:

- it is called on every wait, for every resource topic, so cache the answer, also a refusal;
- the platform does not check that the resource belongs to the caller's tenant: the resolver must;
- on the signed-in endpoint `ITenantContext` is filled; on the anonymous endpoint nobody is signed in and it is not;
- it reads what it needs, such as a token header, from the request, and must not log that value.

`AddSignalResourceResolver` registers the type as scoped `ISignalResourceResolver`, so that it can use a `DbContext`. An app
has one resolver: a second call throws `InvalidOperationException` at once, naming the type that is already registered.

`SignalTopicCheck.StartAsync`, after the existing check for signals that are off (that message stays first) and after the
registry was made: when a registered topic has scope `Resource` and no `ISignalResourceResolver` is registered, throw
`InvalidOperationException`:

`Signal topic 'game' is per resource, which needs a resolver. Register one with services.AddSignalResourceResolver<T>(); see docs/signals.md.`

With several such topics it names all of them. A resolver without a resource topic is allowed.

### 5. Tests in `SignalTests.cs`

Add a topic `Game = new("game", SignalScope.Resource)` and a private resolver class that returns null. `StartHost` gets an
optional parameter `Action<IServiceCollection>? configure = null`. `Key` gets an optional resource id. Existing tests stay.

1. `Resolve(Game, mode, null, null, id)` for `Multi`, `Single` and `None` → partition `res-<id as N>`, topic `game`.
2. `Resolve(Game, Multi, tenant, user)` without a resource id, and with `Guid.Empty` → null.
3. `new SignalTopic("x", scope) { AllowAnonymous = true }` for `App`, `Tenant`, `User` → `ArgumentException`; for
   `Resource` → `AllowAnonymous` is true; by default it is false.
4. Client one waits for game A (10 s), client two for game B (400 ms); raise `Game` for A with
   `SignalTarget.Resource` → one gets one change, two gets none.
5. Raise `Game` without a target (in a scope with a tenant and user), with `SignalTarget.Tenant(gameA)`, and with
   `SignalTarget.Resource(Guid.Empty)`, while a client waits 400 ms for game A → no exception; the client gets nothing;
   three warnings are logged (follow `Unreachable_store_logs_an_error_without_failing_the_caller`).
6. Signals on with storage, topic `Game`, no resolver → the host does not start; the message contains `'game'` and
   `AddSignalResourceResolver`.
7. The same with a resolver → the host starts, in `Multi` and in `None`.
8. Signals off, topic `Game`, no resolver → the message names `signals:enabled`, as for other topics.
9. `AddSignalResourceResolver` twice → `InvalidOperationException`.
10. `[AzuriteFact]`: two hosts on one table; host two waits for game A and, separately for 1 s, for game B; host one raises
    A → A's wait ends with a change within 10 s, B's wait ends empty. Delete the table at the end, as
    `Two_hosts_signal_each_other_through_the_table` does.

## Risks

- Lines can have moved since commit 22e5b6a. Find the named type; if its content differs from what this step describes, stop
  and report.

## Verify

```bash
dotnet build AppPlatform.slnx -c Release
dotnet test tests/PS.AppPlatform.Tests -c Release --no-build --filter "FullyQualifiedName~SignalTests|FullyQualifiedName~SignalEndpointTests"
dotnet test tests/PS.AppPlatform.Tests -c Release --no-build
dotnet test tests/Management.Tests -c Release --no-build
```

The last two may run at the same time. The signal tests need Azurite's table service (see the step README).

**Expected:**
- build with 0 warnings and 0 errors;
- all new cases pass, and 0 tests are skipped (a skipped test means that Azurite is not running);
- the number of Management tests does not change; no platform test disappears.

## Done when

- [ ] A resource topic can be declared, raised for one id, and heard only by those who wait for that id, also between two
      hosts on Azurite.
- [ ] `AllowAnonymous = true` is refused for every other scope.
- [ ] A resource topic without a resolver stops the host with a message that names the topic and the method to call.
- [ ] `git diff --stat` shows no change in `SignalHub.cs`, `TableSignalTransport.cs` or `SignalEndpoints.cs`.
- [ ] All tests pass.

## Commit

```
P02: a signal topic can belong to one resource, with a resolver that the app registers
```
