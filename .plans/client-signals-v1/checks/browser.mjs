// The checks of step P10 that need a page, in headless Chrome. No sign-in and no redirect URI: see cdp.mjs.
//   APP_TOKEN=<token> node browser.mjs progress <base url> <tenant id>     about 30 seconds
//   APP_TOKEN=<token> node browser.mjs idle <base url> <tenant id>         about 6 minutes; no task may run in that tenant
//   APP_TOKEN=<token> node browser.mjs left <base url> <tenant id>         about 3 minutes; no page may be open in that tenant
//   node browser.mjs management <base url>                                 about 100 seconds; needs no token
// Prints what it saw and then PASSED or FAILED. SPEED and PAGE_SPEED are for self-test.mjs only.
import { openPage, sleep, until } from './cdp.mjs';

const [check, address, tenant] = process.argv.slice(2);
const base = address?.replace(/\/$/, '');
const token = process.env.APP_TOKEN;
const speed = Number(process.env.SPEED ?? 1);
const pageSpeed = Number(process.env.PAGE_SPEED ?? speed);
const real = ms => ms / speed;
let page;

const report = (ok, text) => {
  console.log(`${ok ? 'ok  ' : 'BAD '} ${text}`);
  if (!ok) process.exitCode = 1;
};
const seconds = ms => `${(ms / 1000 * speed).toFixed(1)} s`;
const isWait = r => r.path === 'signals/wait';
const isRead = path => r => r.path === path && r.method === 'GET';

const api = async (path, init = {}) => {
  const res = await fetch(`${base}/api/${path}`, {
    ...init, headers: { Authorization: `Bearer ${token}`, 'X-Tenant-Id': tenant, 'Content-Type': 'application/json' },
  });
  if (!res.ok) throw new Error(`${path}: HTTP ${res.status}`);
  return res.json();
};
const openExample = async () => {
  page = await openPage({ base, path: '/example', token, tenant, speed: pageSpeed });
  await until('the page waits for signals', 120_000, () => page.requests.some(isWait));
};

const checks = {
  // The page shows how far a task is while it runs, not only when it has finished.
  async progress() {
    await openExample();
    const click = text => page.evaluate(`(() => { const b = [...document.querySelectorAll('button')]
      .find(b => b.textContent.includes(${JSON.stringify(text)})); b?.click(); return !!b; })()`);
    const before = new Set((await api('tasks')).map(t => t.id));
    await until('the start button', 30_000, () => click('Start background task'));
    await until('the task shows in the top bar', 30_000, () => page.evaluate(`(() => {
      const b = document.querySelector('.task-indicator.running'); b?.click(); return !!b; })()`));
    // Newest first, so the first percentage belongs to the task just started.
    const seen = new Map();
    const started = Date.now();
    await until('the task completes', 90_000, async () => {
      const shown = await page.evaluate(`(() => { const t = document.querySelector('.ps-task-item'); return t && {
        percent: parseInt(t.querySelector('.ps-task-percentage').textContent), status: t.querySelector('.ps-task-status').textContent.trim() }; })()`);
      if (shown && !seen.has(shown.percent)) seen.set(shown.percent, Date.now() - started);
      return shown?.status === 'Completed';
    });
    const between = [...seen].filter(([percent]) => percent > 0 && percent < 100);
    console.log(`     percentages shown: ${[...seen.keys()].join(', ')}`);
    report(between.length >= 5, `${between.length} different percentages between 0 and 100 (at least 5)`);
    const mine = (await api('tasks')).filter(t => !before.has(t.id));
    report(mine.length === 1 && mine[0].status === 'Completed', 'the server has one new task, and it is Completed');
  },

  // A visible tab that nobody uses stops waiting after 5 minutes, and reads everything when the user returns.
  async idle() {
    await openExample();
    const from = page.configuredAt();
    await sleep(Math.max(0, from + real(345_000) - Date.now()));
    const waits = page.requests.filter(isWait);
    const last = waits.at(-1);
    const stoppedAfter = last.endedAt ? (last.endedAt - from) * speed : Infinity;
    report(waits.length >= 5, `${waits.length} waiting requests in the first 5 minutes (at least 5)`);
    report(stoppedAfter >= 295_000 && stoppedAfter <= 330_000, `the last one ended ${(stoppedAfter / 1000).toFixed(1)} s after the client started (295 to 330)`);
    const quiet = page.requests.filter(r => r.startedAt > last.endedAt);
    report(quiet.length === 0, `${quiet.length} requests since then (0)`);

    const returnedAt = Date.now();
    await page.moveMouse(300, 300);
    await page.moveMouse(320, 310);
    const after = test => page.requests.find(r => r.startedAt >= returnedAt && test(r));
    for (const [name, test] of [['items', isRead('items')], ['tasks', isRead('tasks')], ['signals/wait', isWait]]) {
      const request = await until(name, 5_000, () => after(test)).catch(() => null);
      report(!!request && request.startedAt - returnedAt <= 2_000, `${name} requested ${request ? `${request.startedAt - returnedAt} ms` : 'never'} after the mouse moved (within 2000)`);
    }
  },

  // A task nobody asked for stays New while no page is open, and runs when someone opens the app.
  async left() {
    const { taskId } = await api('tasks', { method: 'POST', body: JSON.stringify({ taskType: 'wordcount', taskData: {} }) });
    await sleep(real(120_000));
    const waiting = await api(`tasks/${taskId}`);
    report(waiting.status === 'New', `after 2 minutes without a page the task is ${waiting.status} (New)`);
    const openedAt = Date.now();
    await openExample();
    const done = await until('the task completes', 90_000, async () => {
      const task = await api(`tasks/${taskId}`);
      return ['Completed', 'Failed'].includes(task.status) && task;
    });
    report(done.status === 'Completed', `${done.status} ${seconds(Date.now() - openedAt)} after opening the page (Completed)`);
  },

  // The deployed management front-end with signals off: the task list is read by polling, and nothing waits.
  // The az sign-in is no registered user there, so the API is answered here. No request reaches the server's API.
  async management() {
    const config = await (await fetch(`${base}/configuration.json`)).json();
    report(config.signals?.enabled === false, `configuration.json says signals.enabled = ${config.signals?.enabled} (false)`);
    const answers = {
      health: { status: 'ok', database: 'ok' },
      'me/tenants': { registered: true, displayName: 'Check', tenants: [{ tenantId: '11111111-1111-1111-1111-111111111111', name: 'Check', roles: ['admin'] }] },
    };
    page = await openPage({ base, speed, stub: path => answers[path] ?? [] });
    await until('the first read of the tasks', 60_000, () => page.requests.some(isRead('tasks')));
    const first = page.requests.find(isRead('tasks')).startedAt;
    await sleep(Math.max(0, first + real(95_000) - Date.now()));
    const reads = page.requests.filter(isRead('tasks')).map(r => (r.startedAt - first) * speed / 1000);
    report(reads.length >= 4 && reads.length <= 6, `tasks read at ${reads.map(s => s.toFixed(0)).join(', ')} s (every 30 seconds, 4 to 6 times)`);
    report(!page.requests.some(isWait), 'no request to signals/wait');
  },
};

if (!checks[check] || !base || (check !== 'management' && (!token || !tenant))) {
  console.log('Usage: see the top of this file.');
  process.exit(2);
}
try {
  await checks[check]();
} catch (error) {
  report(false, error.message);
  if (page) console.log(`     page: ${await page.evaluate('location.pathname + " " + document.body.innerText.slice(0, 300)').catch(() => '?')}`);
}
if (page) {
  for (const error of page.errors) report(false, `error in the page: ${error.split('\n')[0]}`);
  await page.close();
}
console.log(process.exitCode ? 'FAILED' : 'PASSED');
