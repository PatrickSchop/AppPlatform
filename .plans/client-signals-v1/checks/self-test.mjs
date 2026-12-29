// Tests the check scripts of P10 on this machine, against a fake server that imitates several instances. Each check must
// pass on a good server and fail on one with the fault it looks for. Takes about a minute.
//   node self-test.mjs <built web app of the verification app> <built management web app>
// (the folders that hold index.html). Nothing here goes to Azure.
import { spawn } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { existsSync, readFileSync, statSync } from 'node:fs';
import { createServer } from 'node:http';
import { dirname, extname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const [appDist, managementDist] = process.argv.slice(2).map(p => resolve(p));
const TOKEN = 'fake-token';
const T1 = '11111111-1111-1111-1111-111111111111';
const T2 = '22222222-2222-2222-2222-222222222222';
const TYPES = { '.js': 'text/javascript', '.css': 'text/css', '.html': 'text/html', '.json': 'application/json' };
const sleep = ms => new Promise(done => setTimeout(done, ms));

/** faults: slow, single, leak, forged, jump, eager. */
async function fakeServer({ dist, speed = 1, instances = 4, signals = true, fault = '' }) {
  const ids = Array.from({ length: fault === 'single' ? 1 : instances }, () => randomUUID().slice(0, 8));
  const versions = {};
  const items = { [T1]: [], [T2]: [] };
  const tasks = { [T1]: [], [T2]: [] };
  const waiters = new Set();
  const key = (tenant, topic) => `${tenant}/${topic}`;
  const versionOf = k => (versions[k] ??= randomUUID());
  const raise = (tenant, topic, from) => {
    for (const t of fault === 'leak' ? [T1, T2] : [tenant]) {
      versions[key(t, topic)] = randomUUID();
      for (const w of [...waiters]) {
        if (w.tenant !== t || !w.topics.includes(topic)) continue;
        // Another instance sees it at its next look at the table.
        setTimeout(w.finish, w.instance === from ? 5 : fault === 'slow' ? 1500 : 60 + Math.random() * 240);
      }
    }
  };
  const run = async (tenant, task) => {
    task.status = 'Running';
    for (let i = 1; i <= 20; i++) {
      await sleep(1000 / speed);
      if (fault === 'jump') continue;
      task.completionPercentage = i * 5;
      raise(tenant, 'tasks');
    }
    Object.assign(task, { completionPercentage: 100, status: 'Completed' });
    raise(tenant, 'tasks');
  };
  const checkTasks = tenant => tasks[tenant].filter(t => t.status === 'New').map(t => run(tenant, t));

  const server = createServer(async (req, res) => {
    const url = new URL(req.url, 'http://x');
    const instance = ids[Math.floor(Math.random() * ids.length)];
    const send = (status, body) => {
      if (res.destroyed || res.writableEnded) return;
      res.writeHead(status, { 'Content-Type': 'application/json', 'X-Check-Instance': instance });
      res.end(body === undefined ? undefined : JSON.stringify(body));
    };
    if (url.pathname === '/configuration.json') {
      // With an auth section, as a deployed app has: the check must get past it.
      return send(200, { api: { root: '/api' }, title: 'Fake', auth: { clientId: T1, tenantId: 'common', scopes: ['api://x/y'] },
        tenancy: { mode: dist === managementDist ? 'Single' : 'Multi', header: 'X-Tenant-Id' }, signals: { enabled: signals } });
    }
    if (!url.pathname.startsWith('/api/')) {
      let file = join(dist, decodeURIComponent(url.pathname));
      if (!file.startsWith(dist) || !existsSync(file) || statSync(file).isDirectory()) file = join(dist, 'index.html');
      res.writeHead(200, { 'Content-Type': TYPES[extname(file)] ?? 'application/octet-stream' });
      return res.end(readFileSync(file));
    }

    const path = url.pathname.slice(5);
    if (path === 'health') return send(200, { status: 'ok', database: 'ok' });
    if (req.headers.authorization !== `Bearer ${TOKEN}`) return send(401, { error: 'unauthorized' });
    if (path === 'me/tenants') {
      return send(200, { registered: true, displayName: 'Fake', tenants: [T1, T2].map((tenantId, i) => ({ tenantId, name: `T${i + 1}`, roles: ['editor'] })) });
    }
    const tenant = req.headers['x-tenant-id'];
    if (!items[tenant] && fault !== 'forged') return send(403, { error: 'tenant_forbidden' });
    let text = '';
    for await (const chunk of req) text += chunk;
    const body = text ? JSON.parse(text) : {};

    if (path === 'signals/wait') {
      const asked = Object.fromEntries(url.searchParams.getAll('topic').map(t => t.split(':')));
      const topics = Object.keys(asked);
      const changed = () => Object.fromEntries(topics.filter(t => versionOf(key(tenant, t)) !== asked[t]).map(t => [t, versionOf(key(tenant, t))]));
      if (Object.keys(changed()).length > 0) return send(200, { topics: changed() });
      const waiter = { tenant, topics, instance };
      const timer = setTimeout(() => waiter.finish(), 30_000 / speed);
      waiter.finish = () => {
        clearTimeout(timer);
        waiters.delete(waiter);
        const now = changed();
        send(Object.keys(now).length > 0 ? 200 : 204, Object.keys(now).length > 0 ? { topics: now } : undefined);
      };
      waiters.add(waiter);
      return res.on('close', () => { clearTimeout(timer); waiters.delete(waiter); });
    }
    if (path === 'items' && req.method === 'POST') {
      const item = { id: randomUUID(), name: body.name, createdUtc: new Date().toISOString() };
      items[tenant].push(item);
      raise(tenant, 'items', instance);
      return send(200, item);
    }
    if (path === 'items') return send(200, items[tenant]);
    if (path === 'tasks/check') { await Promise.all(checkTasks(tenant)); return send(200, {}); }
    if (path === 'tasks' && req.method === 'POST') {
      const task = { id: randomUUID(), taskType: body.taskType, status: 'New', completionPercentage: 0, description: body.description ?? '', createdDate: new Date().toISOString() };
      tasks[tenant].push(task);
      raise(tenant, 'tasks', instance);
      if (fault === 'eager') checkTasks(tenant);
      return send(200, { taskId: task.id });
    }
    if (path === 'tasks') return send(200, tasks[tenant]);
    if (path.startsWith('tasks/')) return send(200, tasks[tenant].find(t => t.id === path.slice(6)));
    return send(404, { error: 'not_found' });
  });
  await new Promise(done => server.listen(0, '127.0.0.1', done));
  return { base: `http://127.0.0.1:${server.address().port}`, close: () => { server.closeAllConnections(); server.close(); } };
}

const cases = [
  // name, expected, script, server, arguments, environment
  ['latency: good', true, 'latency.mjs', {}, [T1, '10'], { TRIES: '30' }],
  ['latency: signals take 1.5 s', false, 'latency.mjs', { fault: 'slow' }, [T1, '10'], { TRIES: '10' }],
  ['tenants: good', true, 'tenants.mjs', { speed: 4 }, [T1, T2]],
  ['tenants: tenant 2 hears tenant 1', false, 'tenants.mjs', { speed: 4, fault: 'leak' }, [T1, T2]],
  ['tenants: made-up tenant accepted', false, 'tenants.mjs', { speed: 4, fault: 'forged' }, [T1, T2]],
  ['progress: good', true, 'browser.mjs', { speed: 2 }, ['progress', T1]],
  ['progress: only at the end', false, 'browser.mjs', { speed: 2, fault: 'jump' }, ['progress', T1]],
  ['idle: good', true, 'browser.mjs', { speed: 15 }, ['idle', T2], { SPEED: '15' }],
  // The server is as in the good case, but the page's clock runs too slowly: it is still waiting after "5 minutes".
  ['idle: does not stop in time', false, 'browser.mjs', { speed: 15 }, ['idle', T2], { SPEED: '15', PAGE_SPEED: '12' }],
  ['left task: good', true, 'browser.mjs', { speed: 15 }, ['left', T1], { SPEED: '15' }],
  ['left task: something ran it', false, 'browser.mjs', { speed: 15, fault: 'eager' }, ['left', T1], { SPEED: '15' }],
  ['management: good', true, 'browser.mjs', { dist: managementDist, signals: false, speed: 5 }, ['management'], { SPEED: '5' }],
  ['management: signals on', false, 'browser.mjs', { dist: managementDist, signals: true, speed: 5 }, ['management'], { SPEED: '5' }],
];

let bad = 0;
const only = process.env.ONLY;
const queue = cases.filter(([name]) => !only || name.includes(only));
await Promise.all([0, 1, 2, 3, 4, 5].map(async () => {
  while (queue.length > 0) {
    const [name, expected, script, options, args, env = {}] = queue.shift();
    const server = await fakeServer({ dist: appDist, ...options });
    const full = script === 'browser.mjs' ? [args[0], server.base, ...args.slice(1)] : [server.base, ...args];
    const { code, output } = await new Promise(done => {
      const child = spawn(process.execPath, [join(here, script), ...full], { env: { ...process.env, APP_TOKEN: TOKEN, ...env } });
      let output = '';
      child.stdout.on('data', d => { output += d; });
      child.stderr.on('data', d => { output += d; });
      child.on('close', code => done({ code, output }));
    });
    server.close();
    const verdict = output.trim().endsWith(expected ? 'PASSED' : 'FAILED') && (code === 0) === expected;
    if (!verdict) bad++;
    console.log(`${verdict ? 'as expected' : 'WRONG      '}  ${name}${verdict && !process.env.VERBOSE ? '' : `\n${output}`}`);
  }
}));
console.log(bad ? `${bad} of ${cases.length} cases WRONG` : `all ${only ? 'selected' : cases.length} cases as expected`);
process.exit(bad ? 1 : 0);
