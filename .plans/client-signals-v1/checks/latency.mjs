// Check 1 of step P10: a change made through one instance reaches a client that waits on another one.
//   APP_TOKEN=<token> node latency.mjs <base url> <tenant id> [waiting clients, default 10]
// Takes 2 to 4 minutes; stops after 8. Needs the verification app of P10: a topic 'items', and the response header
// X-Check-Instance, a random id that each instance makes up when it starts.
//
// Azure sends no ARRAffinity cookie on this plan (P01-results.md), so a request cannot be sent to a chosen instance.
// Instead every answer says which instance gave it. All clients wait; each try changes something once. A try counts
// only when the header proves that the waiting client was on another instance than the one that made the change. Which
// client counts is decided by instance and client number, never by its time.
const [base, tenant, count = '10'] = process.argv.slice(2);
const TRIES = Number(process.env.TRIES ?? 100);
const LIMIT_MS = 8 * 60_000;
const LATE_MS = 5_000;
const headers = { Authorization: `Bearer ${process.env.APP_TOKEN}`, 'X-Tenant-Id': tenant, 'Content-Type': 'application/json' };
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
const waitBase = process.env.WAIT_BASE ?? base; // the waiting clients may use another host than the changes
const call = async (path, init = {}, host = base) => {
  const res = await fetch(`${host}/api/${path}`, { ...init, headers });
  if (!res.ok) throw new Error(`${path.split('?')[0]}: HTTP ${res.status}`);
  const instance = res.headers.get('x-check-instance');
  if (!instance) throw new Error('no X-Check-Instance header: is this the verification app?');
  return { instance, body: res.status === 204 ? null : await res.json(), at: performance.now() };
};

const instances = new Set();
let running = true;
let errors = 0;
const clients = Array.from({ length: Number(count) }, (_, number) => ({ number, version: '', since: 0, answer: null }));
const follow = async client => {
  while (running) {
    try {
      client.since = performance.now();
      const answer = await call(`signals/wait?topic=items:${client.version}`, {}, waitBase);
      instances.add(answer.instance);
      if (answer.body) {
        client.version = answer.body.topics.items;
        client.answer = answer;
      }
    } catch (error) {
      if (running && ++errors <= 3) console.log(`a wait failed: ${error.message}`);
      await sleep(1_000);
    }
    client.since = 0;
  }
};
const loops = clients.map(follow);

const startedAt = performance.now();
const other = [];
const same = [];
let posts = 0;
let missed = 0;
while (other.length < TRIES && performance.now() - startedAt < LIMIT_MS) {
  // Everyone knows the current version and has been waiting for a moment, so that the request has arrived.
  await sleep(400 + Math.random() * 250);
  const ready = clients.filter(c => c.version && c.since && performance.now() - c.since > 300);
  if (ready.length < clients.length / 2) continue;
  ready.forEach(c => { c.answer = null; });
  let post;
  try {
    post = await call('items', { method: 'POST', body: JSON.stringify({ name: `try ${++posts}` }) });
  } catch (error) {
    // The first request may meet a paused database; later ones may not fail.
    if (other.length + same.length > 0) throw error;
    console.log(`not ready yet: ${error.message}`);
    await sleep(5_000);
    continue;
  }
  instances.add(post.instance);
  const end = performance.now() + LATE_MS;
  while (ready.some(c => !c.answer) && performance.now() < end) await sleep(20);
  // Measured from the answer to the change; a signal that overtakes that answer counts as 0.
  const heard = ready.filter(c => c.answer).map(c => ({ instance: c.answer.instance, ms: Math.max(0, c.answer.at - post.at) }));
  const silent = ready.length - heard.length;
  const remote = heard.find(h => h.instance !== post.instance);
  if (silent > 0) {
    // Its instance is unknown, so take the worst case: it was on another one.
    missed++;
    other.push(Infinity);
  } else if (remote) {
    other.push(remote.ms);
  } else {
    same.push(heard[0].ms);
  }
}
running = false;

const line = (name, times) => {
  const sorted = [...times].sort((a, b) => a - b);
  console.log(times.length === 0 ? `${name}: none` : `${name}: within 1 s ${sorted.filter(t => t <= 1000).length} of ${times.length}; `
    + `median ${Math.round(sorted[times.length >> 1])} ms; max ${Math.round(sorted.at(-1))} ms`);
};
console.log(`${instances.size} instances answered; ${posts} changes in ${Math.round((performance.now() - startedAt) / 1000)} s; ${errors} failed waits; ${missed} tries with a client that heard nothing`);
line('waiting on another instance than the change', other);
line('only on the same instance (not counted)', same);
const inTime = other.filter(t => t <= 1000).length;
const ok = other.length >= TRIES && inTime >= 0.95 * other.length;
if (other.length < TRIES) console.log(`Only ${other.length} of ${TRIES} tries crossed instances. Run it again with more clients.`);
console.log(ok ? 'PASSED' : 'FAILED');
process.exit(ok ? 0 : 1);
