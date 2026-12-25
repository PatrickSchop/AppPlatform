# Step M8: Deployed verification

**Depends on:** M7 (pushed, both workflows green).
**Container plan:** M8.
**Approval needed:** yes. Checks 4 to 7 need the operator to sign in with two accounts. This step changes
no code; a failed check becomes a fix step.

## Goal

The deployed app at `https://psmanagement-api.azurewebsites.net` passes the checklist.

## Part A: without signing in

An executor runs these commands (they only read):

```bash
URL=https://psmanagement-api.azurewebsites.net
gh run list --workflow management-deploy.yaml --limit 1                        # check 1: completed, success
gh run view "$(gh run list --workflow management-deploy.yaml --limit 1 --json databaseId --jq '.[0].databaseId')" --log \
  | grep -iE "up to date|already registered|Bootstrap admin complete|Database unavailable"
curl -s -w '\n%{http_code}\n' "$URL/api/health"                                  # check 2
curl -s -w '\n%{http_code}\n' "$URL/api/admin/applications"                       # check 3
curl -s "$URL/" | grep -o "<title>[^<]*"                                         # <title>Management
az webapp auth show --resource-group Management --name psmanagement-api --query "properties.platform.enabled || enabled" -o tsv   # check 8
```

| # | Check | Expected |
|---|---|---|
| 1 | Workflow | success; the migration is up to date; self-registration and bootstrap change nothing. Do not copy ids or names from the log into the report |
| 2 | `/api/health` without a token | 200, `database` is `ok` or `skipped` (`unavailable` only while it resumes; repeat after 20 seconds) |
| 3 | Admin API without a token | 401 `{"error":"unauthorized"}` |
| 8 | Easy Auth | not enabled (`false` or empty) |

## Part B: with the operator

The controller asks the operator to do these checks and to report the result of each:

| # | Do | Expected |
|---|---|---|
| 4 | Open the app after it was idle for more than an hour, and sign in as an administrator | The startup screen, then the applications list. The title is "Application Management" |
| 4b | Switch the operating system between light and dark and open each page | Both themes are right everywhere |
| 5 | Applications, Application management, Tenants, Default, Default: untick your own `admin` role while you are the only administrator. If there is a second one, open Settings instead, tick Disabled and save | A message: "This would leave no administrator", or "The management application cannot be disabled". Nothing changed |
| 6 | Sign in with an account that is not an administrator | The No access page shows an Object ID and a Tenant ID |
| 7 | Users, Create user (a test person), look at the link | It starts with `https://psmanagement-api.azurewebsites.net/invite/`. Disabling the test person afterwards is not possible in the UI; use a name that shows it is a test, such as `Test M8` |

## Done when

- [ ] All checks passed, and the results are in the progress file (no ids, names or email addresses).
- [ ] The progress file says the plan is complete.

## Commit

```
M8: management-update-v1 complete; deployed verification recorded
```
