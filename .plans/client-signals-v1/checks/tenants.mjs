// Checks 3 and 4 of step P10: nobody hears another tenant.
//   APP_TOKEN=<token> node tenants.mjs <base url> <tenant 1> <tenant 2>     about 35 seconds
// The token's user must be a member of both tenants, with the role editor.
import { randomUUID } from 'node:crypto';

const [base, one, two] = process.argv.slice(2);
const call = (path, tenant, init = {}) => fetch(`${base}/api/${path}`, {
  ...init, headers: { Authorization: `Bearer ${process.env.APP_TOKEN}`, 'X-Tenant-Id': tenant, 'Content-Type': 'application/json' },
});
const report = (ok, text) => {
  console.log(`${ok ? 'ok  ' : 'BAD '} ${text}`);
  if (!ok) process.exitCode = 1;
};
const versionOf = async tenant => {
  const res = await call('signals/wait?topic=items:', tenant);
  if (!res.ok) throw new Error(`first wait: HTTP ${res.status}`);
  return (await res.json()).topics.items;
};
const wait = async (tenant, version) => {
  const startedAt = performance.now();
  const res = await call(`signals/wait?topic=items:${version}`, tenant);
  await res.text();
  return { status: res.status, ms: Math.round(performance.now() - startedAt) };
};

const me = await (await call('me/tenants', one)).json();
report(me.registered && [one, two].every(id => me.tenants.some(t => t.tenantId === id)), 'the user is a member of both tenants');

const [v1, v2] = await Promise.all([versionOf(one), versionOf(two)]);
const waits = Promise.all([wait(one, v1), wait(two, v2)]);
await new Promise(resolve => setTimeout(resolve, 2_000));
const created = await call('items', one, { method: 'POST', body: JSON.stringify({ name: 'only for tenant 1' }) });
report(created.ok, `item added in tenant 1: HTTP ${created.status}`);
const [first, second] = await waits;
report(first.status === 200, `tenant 1 heard it: HTTP ${first.status} after ${first.ms} ms (200)`);
report(second.status === 204 && second.ms > first.ms + 1_000, `tenant 2 heard nothing: HTTP ${second.status} after ${second.ms} ms (204, at the end of the wait)`);

const forged = await call('signals/wait?topic=items:', randomUUID());
const code = (await forged.json().catch(() => ({}))).error;
report(forged.status === 403 && code === 'tenant_forbidden', `a made-up tenant: HTTP ${forged.status} ${code} (403 tenant_forbidden)`);
console.log(process.exitCode ? 'FAILED' : 'PASSED');
