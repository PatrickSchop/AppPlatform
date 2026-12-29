// Verification of client-signals-v1: a change made through one instance reaches a client that waits on
// another one. Needs an app generated from the tinyapp template (--tenancy multi), with signals turned on
// and the topic 'items' added (step P10, part C), and with clientAffinityEnabled on, because the ARRAffinity cookie pins a request to an instance.
//   node latency.mjs <base url> <tenant id> <clients that make the app scale out>
// The access token comes from the environment variable APP_TOKEN. Takes about 3 minutes.
const [base, tenant, load = '150'] = process.argv.slice(2);
const TRIES = 100;
const headers = {
  Authorization: `Bearer ${process.env.APP_TOKEN}`, 'X-Tenant-Id': tenant, 'Content-Type': 'application/json',
};
const call = (path, { cookie, ...init } = {}) =>
  fetch(`${base}/api/${path}`, { ...init, headers: { ...headers, ...(cookie ? { Cookie: cookie } : {}) } });
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
const affinity = res => res.headers.getSetCookie().find(c => c.startsWith('ARRAffinity='))?.split(';')[0];

const wait = async (version, cookie) => {
  const res = await call(`signals/wait?topic=items:${version}`, { cookie });
  if (res.status === 204) return { version, res };
  if (!res.ok) throw new Error(`wait: ${res.status} ${await res.text()}`);
  return { version: (await res.json()).topics.items, res };
};

// 1. Waits without a cookie spread over the instances; keep them open until there are two.
const cookies = new Set();
let loading = true;
const loaders = Array.from({ length: Number(load) }, async () => {
  let version = '';
  while (loading) {
    try {
      const answer = await wait(version);
      version = answer.version;
      const cookie = affinity(answer.res);
      if (cookie) cookies.add(cookie);
    } catch { await sleep(1000); }
  }
});
for (let i = 0; i < 90 && cookies.size < 2; i++) await sleep(1000);
loading = false;
if (cookies.size < 2) {
  console.log(`FAILED: ${cookies.size} instance(s) seen. Is clientAffinityEnabled on? Try more clients.`);
  process.exit(2);
}

// 2. Wait on one instance, change through the other.
const [waiter, writer] = cookies;
const times = [];
let { version } = await wait('', waiter);
for (let i = 0; i < TRIES; i++) {
  const waiting = wait(version, waiter).then(answer => ({ ...answer, at: performance.now() }));
  await sleep(200 + Math.random() * 300);
  const res = await call('items', { method: 'POST', cookie: writer, body: JSON.stringify({ name: `try ${i}` }) });
  if (!res.ok) throw new Error(`create: ${res.status}`);
  const committed = performance.now();
  const answer = await waiting;
  // Measured from the answer to the writer; a signal that overtakes that answer counts as 0.
  times.push(answer.version === version ? Infinity : Math.max(0, answer.at - committed));
  version = answer.version;
}
await Promise.allSettled(loaders);

times.sort((a, b) => a - b);
const inTime = times.filter(t => t <= 1000).length;
console.log(`within 1 s: ${inTime} of ${TRIES}; median ${Math.round(times[TRIES / 2])} ms; max ${Math.round(times.at(-1))} ms`);
console.log(inTime >= 95 ? 'PASSED' : 'FAILED');
process.exit(inTime >= 95 ? 0 : 1);
