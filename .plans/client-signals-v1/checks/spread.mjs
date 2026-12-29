// Check 1 of step P10, with load that makes Azure add instances.
//   APP_TOKEN=<token> node spread.mjs <base url> <tenant that changes> <quiet tenant> [holding clients, default 30]
// The holding clients wait the full 30 s on a topic that nobody raises. When at least 2 instances have answered in each
// of 4 probes in a row, latency.mjs runs unchanged beside them. Ends by itself within 9.5 minutes.
// Exit code: that of latency.mjs; 3 = Azure kept fewer than 2 instances; 4 = out of time.
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const [base, busy, quiet, count = '30'] = process.argv.slice(2);
const WARM_UP_MS = 5 * 60_000;
const TOTAL_MS = 9.5 * 60_000;
const headers = { Authorization: `Bearer ${process.env.APP_TOKEN}`, 'X-Tenant-Id': quiet };
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
const startedAt = Date.now();
const seconds = () => Math.round((Date.now() - startedAt) / 1000);
const stop = new AbortController();
let fullWaits = 0, earlyAnswers = 0, errors = 0;

const wait = async version => {
  const res = await fetch(`${base}/api/signals/wait?topic=items:${version}`, { headers, signal: stop.signal });
  const text = await res.text();
  if (!res.ok) throw new Error(`HTTP ${res.status}`);
  const instance = res.headers.get('x-check-instance');
  if (!instance) throw new Error('no X-Check-Instance header');
  return { instance, version: res.status === 204 ? null : JSON.parse(text).topics.items };
};

const hold = async () => {
  let version = '';
  while (!stop.signal.aborted) {
    try {
      const answer = await wait(version);
      if (answer.version === null) fullWaits++;
      else {
        if (version) earlyAnswers++;
        version = answer.version; // without this the next wait ends at once
      }
    } catch (error) {
      if (stop.signal.aborted) return;
      if (++errors <= 3) console.log(`a holding wait failed: ${error.message}`);
      await sleep(1_000);
    }
  }
};

// A wait without a version is answered at once, and says which instance answered.
const probe = async () => {
  const answers = await Promise.allSettled(Array.from({ length: 20 }, () => wait('')));
  return new Set(answers.filter(a => a.status === 'fulfilled').map(a => a.value.instance));
};

const finish = code => {
  console.log(`holding clients: ${fullWaits} full waits, ${earlyAnswers} early answers, ${errors} errors; ended after ${seconds()} s`);
  stop.abort();
  process.exit(code);
};

for (let i = 0; i < Number(count); i++) void hold();

const recent = [];
let together = [];
while (Date.now() - startedAt < WARM_UP_MS) {
  await sleep(10_000);
  recent.push(await probe());
  if (recent.length > 4) recent.shift();
  together = recent.length < 4 ? [] : [...recent[0]].filter(id => recent.every(seen => seen.has(id)));
  console.log(`${seconds()} s: ${recent.at(-1).size} instances in this probe, ${together.length} in the last 4 probes`);
  if (together.length >= 2) break;
}
if (together.length < 2) {
  console.log('NOT SPREAD');
  finish(3);
}

console.log(`SPREAD: ${together.length} instances; starting latency.mjs`);
const child = spawn(process.execPath, [fileURLToPath(new URL('latency.mjs', import.meta.url)), base, busy, '10'], { stdio: 'inherit' });
const timer = setTimeout(() => {
  child.kill();
  console.log('OUT OF TIME');
  finish(4);
}, TOTAL_MS - (Date.now() - startedAt));
child.on('exit', code => {
  clearTimeout(timer);
  finish(code ?? 4);
});
