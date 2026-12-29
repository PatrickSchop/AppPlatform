# P01 results: waiting requests on the Consumption plan

Measured on 2026-12-29, West Europe, Y1, Windows. The app was built for .NET 9 (`SignalSpike.csproj`) but created with runtime version 11, because Azure no longer creates apps on .NET 9 (end-of-life 2026-11-10).

| Clients | Minutes | Executions | GB-s | GB-s per client per hour | Instances | Ping median / max (ms) | Errors |
|---|---|---|---|---|---|---|---|
| 1 | 5.1 | 72 | 76.8 | 900.9 | 1 | 70 / 4139 | 0 |
| 10 | 5.1 | 162 | 547.9 | 650.0 | 5 | 79 / 574 | 0 |
| 50 | 5.0 | 562 | 1879.3 | 446.6 | 9 | 84 / 201 | 0 |
| 150 | 3.0 | 950 | 3377.1 | 446.4 | 6 | 69 / 345 | 0 |

- **Closed tab:** five lines, all `aborted after` 4914 to 4985 ms. The client leaves after about 5 seconds and the wait ends at that moment, well within the 7-second budget.
- **Shared loop:** ticks and longestGapMs per run and instance from the post-run `stats` polls. Values are cumulative since the instance started.
  - After w1: ecef70aa ticks=1268 longestGapMs=320.
  - After w10: e3d3855b ticks=0 longestGapMs=0 (idle), ebe93f15 ticks=1167 longestGapMs=392.
  - After w50: 0643b5b0 ticks=2117 longestGapMs=328.
  - After w150: 0643b5b0 ticks=2820 longestGapMs=328.
  - All gaps are well below 1000 ms; the loop keeps running next to the requests.
- **ARRAffinity cookie:** the app sent no cookie at all (`02-exec-a-a1.report.md` in `runs/P01` shows no `Set-Cookie: ARRAffinity=` line in the response); it is not the case that the load script failed to capture it. A cookie check after run e also found `properties.clientAffinityEnabled=false` and `clientAffinityProxyEnabled=false` on the site, both before and after `az functionapp update --set clientAffinityEnabled=true` plus a 30-second wait, and `curl /api/stats` still returned no `Set-Cookie` header. P10 needs another way to tell instances apart when no cookie is sent.
- **Scale-out:** one instance at 1 client, 5 at 10 clients. The first scale-out happens at 10 clients.
- **Monthly cost of one tab, 176 hours:** 158,556 GB-s; 2.5 such tabs fit in the free 400,000 GB-s grant.

**Decision:** D3 confirmed. Rule 1: every abort ended under 5,000 ms. Rule 2: one client costs 900.9 GB-s per hour, well below the 1,800 limit. Rule 3: per-client cost is lower at 10 clients (650.0) and at 50 clients (446.6) than at 1 client (900.9), so adding concurrent waits does not raise the per-client cost.
