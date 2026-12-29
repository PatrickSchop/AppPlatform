# Step P06: remove the task timer

**Depends on:** P05.
**Container plan:** D6.
**Start patch:** `runs/P06/start.patch`, the tested code of this step. Apply it, then complete and test it; do not type the
code below again. It covers packages, project files and the function. Not in it: `infra/app.bicep`, the two README files,
the documentation (tasks 2 and 3) and `templates/test-template.sh` (task 4).
**Planner:** not needed.
**Approval needed:** no. A deployed app keeps its old `backgroundTasks__checkSchedule` setting until its next
bicep deployment. Nothing reads it any more.

## Goal

`ScheduledTaskCheck`, its package, its setting and every text that calls it a safety net are gone. Tasks run
only while someone uses the app. An app that must run work unattended adds its own trigger.

## Risks

None.

## Files

| File | Change |
|---|---|
| `src/PS.AppPlatform.Functions/endpoints/TaskSchedulerFunctions.cs` | delete |
| `Directory.Packages.props`, `templates/content/tinyapp/Directory.Packages.props` | remove the line with `Microsoft.Azure.Functions.Worker.Extensions.Timer` |
| `src/PS.AppPlatform.Functions/PS.AppPlatform.Functions.csproj`, `apps/Management/Management.csproj`, `samples/SampleApp/SampleApp.csproj`, `samples/MultiTenantSample/MultiTenantSample.csproj`, `templates/content/tinyapp/TinyApp.csproj` | remove that line |
| `infra/app.bicep` | remove the setting; change one comment |
| `src/PS.AppPlatform.Functions/README.md` | remove the `ScheduledTaskCheck` line |
| `src/PS.AppPlatform/README.md` | in the `backgroundTasks` line, remove `checkSchedule, ` |
| `samples/SampleApp/docs/background-tasks.md` | replace the timer bullet and the last line |
| `docs/creating-an-app.md` | one sentence |
| `templates/test-template.sh` | one check |

## Tasks

### 1. Code, packages and settings

Make the changes in the table. In `infra/app.bicep`, remove this object from `appSettings`:

```bicep
        {
          name: 'backgroundTasks__checkSchedule'
          value: '0 */5 * * * *'
        }
```

and replace the comment above `queueDataRole` by:

```bicep
// Roles: Queue/Table Data Contributor on the storage account. Identity-based
// AzureWebJobsStorage is not blob-only: the Functions host also needs queue and table
// access for its internal bookkeeping, even for apps that don't use queue/table bindings
// themselves. Signals (signalsEnabled) use the table role too. See Microsoft's
// identity-based connections docs for AzureWebJobsStorage.
```

Keep these texts, which are about timers an app adds itself: `FunctionAuthorizationMiddleware.cs`,
`TenantScope.cs`, `docs/multi-tenancy.md`.

### 2. `samples/SampleApp/docs/background-tasks.md`

Replace the bullet **A timer is the safety net** by:

```markdown
- **Nothing runs while nobody uses the app.** A task that is left behind, because its worker stopped or
  everyone closed the app, runs when a client next opens it. That check also takes over tasks whose lease
  expired. An app that must run work unattended needs its own trigger, for example a timer function that
  calls `ITaskExecutionManager.CheckAndStartTasksAsync()`. It then needs the package
  `Microsoft.Azure.Functions.Worker.Extensions.Timer`, and each run opens the database, so a serverless
  database may never pause.
```

Replace the paragraph that starts with "Nothing here keeps the app" by:

```markdown
Nothing here keeps the app "running" between invocations; tasks run only inside an HTTP call, so a
Consumption-plan app still scales to zero once nobody uses it.
```

Replace the last line, "The platform automatically handles cancellation via HTTP context abort tokens." (no longer
true since P05), by:

```markdown
A task keeps running when the client that started it leaves. If its worker stops, a later check calls the handler
again once the lease has expired, so a handler must be safe to run more than once.
```

### 3. `docs/creating-an-app.md`

Replace the item **Background tasks:** in "Step 3" by:

```markdown
- **Background tasks:** task lists are per tenant; the SPA reads them only once a tenant is selected.
  Tasks run only while someone uses the app; see
  [background-tasks.md](../samples/SampleApp/docs/background-tasks.md#how-a-task-actually-runs).
```

### 4. `templates/test-template.sh`

After the `GetSignals` line of P03: `lacks "$metadata" ScheduledTaskCheck`.

## Verify

```bash
git grep -n -i -E "checkSchedule|ScheduledTask|safety net" -- . ':!.plans' ':!templates/test-template.sh'   # prints nothing
git grep -l "Extensions.Timer" -- . ':!.plans'      # prints only samples/SampleApp/docs/background-tasks.md
az bicep build --file infra/app.bicep --stdout > /dev/null && echo ok      # prints ok
bash templates/test-template.sh | tail -1    # prints: All tenancy variants and the Angular front-end are as expected.
```

Then run the .NET block of the standard commands, and:

```bash
grep -c "ScheduledTaskCheck" apps/Management/bin/Release/net10.0/functions.metadata    # prints 0
```

**Expected:** build 0 warnings; tests 97 and 312 passed, 0 skipped.

## Done when

- [ ] All commands print what is stated.
- [ ] CI is green.

## Commit

```
P06: the task timer is gone; tasks run only while someone uses the app
```
