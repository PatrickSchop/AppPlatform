// node load.mjs <base url> waits <clients> <minutes>   keeps that many waits open
// node load.mjs <base url> abort                       leaves a wait after 5 seconds, as a closed tab does
// The function key comes from the environment variable SPIKE_KEY.
import { randomUUID } from 'node:crypto';

const [base, mode, clients = '1', minutes = '10'] = process.argv.slice(2);
const headers = { 'x-functions-key': process.env.SPIKE_KEY ?? '' };
const get = (path, init = {}) =>
  fetch(`${base}/api/${path}`, { ...init, headers: { ...headers, ...init.headers } });
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));

if (mode === 'abort') {
  for (let round = 1; round <= 5; round++) {
    const id = randomUUID();
    const tab = new AbortController();
    const wait = get(`wait?id=${id}`, { signal: tab.signal }).catch(() => {});
    await sleep(5000);
    tab.abort();
    await wait;
    // Longer than the 30 s wait, so an abort that never arrives shows as "completed".
    let outcome = null;
    for (let i = 0; i < 40 && !outcome; i++) {
      await sleep(1000);
      outcome = (await get(`stats?id=${id}`).then(r => r.json()).catch(() => ({}))).outcome;
    }
    console.log(`round ${round}: ${outcome ?? 'no outcome on this instance'}`);
  }
} else {
  const until = Date.now() + Number(minutes) * 60_000;
  const instances = new Map(); // instance -> affinity cookies seen with it
  const pings = [];
  let done = 0, errors = 0;

  const client = async () => {
    while (Date.now() < until) {
      try {
        const res = await get(`wait?id=${randomUUID()}`);
        if (!res.ok) throw new Error(String(res.status));
        const { instance } = await res.json();
        const cookie = res.headers.getSetCookie().find(c => c.startsWith('ARRAffinity='))?.split(';')[0].slice(12, 24);
        instances.set(instance, (instances.get(instance) ?? new Set()).add(cookie));
        done++;
      } catch { errors++; await sleep(1000); }
    }
  };
  // How long an ordinary request takes while the waits are open.
  const ping = async () => {
    while (Date.now() < until) {
      const t = Date.now();
      try { await (await get('stats')).text(); pings.push(Date.now() - t); } catch { errors++; }
      await sleep(10_000);
    }
  };

  const startedAt = new Date().toISOString();
  await Promise.all([ping(), ...Array.from({ length: Number(clients) }, client)]);
  pings.sort((a, b) => a - b);
  console.log(JSON.stringify({
    startedAt, endedAt: new Date().toISOString(), clients: Number(clients), waits: done, errors,
    instances: Object.fromEntries([...instances].map(([k, v]) => [k, [...v]])),
    pingMedianMs: pings[Math.floor(pings.length / 2)], pingMaxMs: pings.at(-1),
    lastStats: await get('stats').then(r => r.json()).catch(() => null),
  }, null, 2));
}
