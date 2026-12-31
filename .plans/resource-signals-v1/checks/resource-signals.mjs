// The checks of step P05 for resource signals: the real client, the public page and the refusals.
//   APP_TOKEN=<access token> node resource-signals.mjs <base url>
// The token stays in the environment of this process; nothing of it is printed.
// Prints one line per check: PASS or FAIL, the name of the check and the measured value.
// Then PASSED or FAILED, and the exit code is 0 or 1.
import { openPage, sleep, until } from '../../client-signals-v1/checks/cdp.mjs';

// The client library needs a window and a document; Node has neither.
globalThis.window = new EventTarget();
globalThis.document = Object.assign(new EventTarget(), { hidden: false });

const { SignalClient } = await import('../../../clients/app-client/dist/signal-client.js');
const { ApiClient } = await import('../../../clients/app-client/dist/api-client.js');

const base = (process.argv[2] ?? 'http://localhost:7071').replace(/\/$/, '');
const token = process.env.APP_TOKEN;

/** The two tenants of the sample: C has the editor, F the viewer. */
const TENANT_C = '11111111-1111-1111-1111-111111111111';
const TENANT_F = '22222222-2222-2222-2222-222222222222';
const TOPIC = 'project-status';

const results = [];
const assert = (ok, message) => { if (!ok) throw new Error(message); };

/** One check. The body returns the measured value, or throws with the reason. */
const check = async (name, run) => {
  try {
    const value = await run();
    results.push({ name, ok: true, value: value ?? '' });
  } catch (error) {
    results.push({ name, ok: false, value: error.message });
  }
};

/** One request to the app's own API. `raw` sends the body as it is, for a malformed one. */
const request = async (path, { method = 'GET', body, raw, auth = false, tenant, headers = {} } = {}) => {
  const all = { ...headers };
  let payload;
  if (raw !== undefined) {
    payload = raw;
    all['Content-Type'] = 'application/json';
  } else if (body !== undefined) {
    payload = JSON.stringify(body);
    all['Content-Type'] = 'application/json';
  }
  if (auth) {
    assert(token, 'there is no APP_TOKEN in the environment');
    all.Authorization = `Bearer ${token}`;
  }
  if (tenant) all['X-Tenant-Id'] = tenant;
  const response = await fetch(`${base}/api/${path}`, {
    method,
    headers: all,
    body: payload,
  });
  const text = await response.text();
  let parsed;
  try { parsed = text ? JSON.parse(text) : undefined; } catch { parsed = text; }
  return { status: response.status, text, body: parsed };
};

const setStatus = async (id, status) => {
  const answer = await request(`projects/${id}/status`, {
    method: 'PUT', body: { status }, auth: true, tenant: TENANT_C,
  });
  assert(answer.status === 200, `PUT the status of the project answered ${answer.status}`);
  return Date.now();
};

// The preparation: two projects in C, and a share link for each.
const projects = [];
for (const name of ['Check A', 'Check B']) {
  const answer = await request('projects', { method: 'POST', body: { name }, auth: true, tenant: TENANT_C });
  assert(answer.status === 200, `POST /api/projects answered ${answer.status}`);
  projects.push(answer.body);
}
const [projectA, projectB] = projects;
const shareOf = async id => {
  const answer = await request(`projects/${id}/share`, { method: 'POST', auth: true, tenant: TENANT_C });
  assert(answer.status === 200, `POST the share of the project answered ${answer.status}`);
  return answer.body.token;
};
const tokenA = await shareOf(projectA.id);
const tokenB = await shareOf(projectB.id);

/** A client of the library, as an app would build it. */
const clientOf = (shareToken, counting = null) => {
  const api = new ApiClient({
    baseUrl: `${base}/api`,
    fetch: counting
      ? (input, init) => { counting.push(String(input)); return fetch(input, init); }
      : undefined,
  });
  return new SignalClient({ api, enabled: true, anonymous: true });
};

// The checks that do not need a page. They do not touch each other.
await Promise.all([
  // 1. The real client: a change of A reaches A within a second, and B hears nothing.
  check('the real client follows the project of its share link', async () => {
    const timesA = [];
    const timesB = [];
    const clientA = clientOf(tokenA);
    const clientB = clientOf(tokenB);
    clientA.subscribe(TOPIC, () => timesA.push(Date.now()), { headers: () => ({ 'X-Share-Token': tokenA }) });
    clientB.subscribe(TOPIC, () => timesB.push(Date.now()), { headers: () => ({ 'X-Share-Token': tokenB }) });
    await until('the first call of the listener of A', 30_000, () => timesA.length > 0);
    await until('the first call of the listener of B', 30_000, () => timesB.length > 0);

    // One change that does not count: the first change after the start is slow.
    await setStatus(projectA.id, 'warm up');
    await until('the warm-up change reaches A', 30_000, () => timesA.length > 1);

    const latencies = [];
    for (let i = 0; i < 10; i++) {
      const before = timesA.length;
      const answeredAt = await setStatus(projectA.id, `change ${i}`);
      await until(`change ${i} reaches A`, 10_000, () => timesA.length > before);
      latencies.push(timesA[timesA.length - 1] - answeredAt);
    }
    const worst = Math.max(...latencies);
    assert(worst <= 1000, `the slowest change took ${worst} ms (at most 1000)`);
    assert(timesB.length === 1, `the listener of B was called ${timesB.length} times (1)`);
    return `the slowest change took ${worst} ms (at most 1000), B heard ${timesB.length - 1} changes`;
  }),

  // 2. A wrong token: the listener is called once, and the client stops waiting.
  check('a client with a wrong token is refused and stops waiting', async () => {
    const requests = [];
    const calls = [];
    const client = clientOf('this-token-is-wrong', requests);
    client.subscribe(TOPIC, () => calls.push(Date.now()), { headers: () => ({ 'X-Share-Token': 'this-token-is-wrong' }) });
    await until('the refusal reaches the listener', 30_000, () => calls.length > 0);
    await sleep(3000);
    assert(calls.length === 1, `the listener was called ${calls.length} times (1)`);
    assert(requests.length === 1, `the client sent ${requests.length} requests in 3 seconds (1)`);
    return `the listener was called ${calls.length} time, ${requests.length} request in 3 seconds`;
  }),

  // 4. The same refusal for everyone.
  check('every caller without access gets the same refusal', async () => {
    const cases = [
      ['anonymous with a wrong token', 'signals/anonymous/wait', { headers: { 'X-Share-Token': 'this-token-is-wrong' } }],
      ['anonymous without a token', 'signals/anonymous/wait', {}],
      ['anonymous with the project id of A', 'signals/anonymous/wait', { headers: { 'X-Project-Id': projectA.id } }],
      ['signed in to C with a random project id', 'signals/wait',
        { auth: true, tenant: TENANT_C, headers: { 'X-Project-Id': crypto.randomUUID() } }],
      ['signed in to F with the project id of A', 'signals/wait',
        { auth: true, tenant: TENANT_F, headers: { 'X-Project-Id': projectA.id } }],
    ];
    const bodies = [];
    for (const [name, path, options] of cases) {
      const answer = await request(`${path}?topic=${TOPIC}:`, options);
      assert(answer.status === 403, `${name} answered ${answer.status} (403)`);
      bodies.push(answer.text);
    }
    assert(new Set(bodies).size === 1, 'the bodies of the refusals are not the same');
    assert(bodies[0] === JSON.stringify({ error: 'forbidden', topics: [TOPIC] }),
      `the body of the refusal is ${bodies[0]}`);
    return `${cases.length} callers answered 403 with the same body`;
  }),

  // 5. Nothing else is anonymous.
  check('nothing else can be waited for anonymously', async () => {
    for (const topic of ['projects', 'tasks', 'nosuch']) {
      const answer = await request(`signals/anonymous/wait?topic=${topic}:`, {});
      assert(answer.status === 400, `the anonymous endpoint answered ${answer.status} for ${topic} (400)`);
      assert(answer.body?.error === 'unknown_topic', `the anonymous endpoint answered ${answer.text} for ${topic}`);
    }
    const signedIn = await request(`signals/wait?topic=${TOPIC}:`, {});
    assert(signedIn.status === 401, `the signed-in endpoint answered ${signedIn.status} without a token (401)`);
    return 'projects, tasks and nosuch answer 400 unknown_topic, the signed-in endpoint answers 401';
  }),

  // 7. A body that is not JSON is a bad request, not a server error.
  check('a malformed body answers 400', async () => {
    const answer = await request(`projects/${projectA.id}/status`, {
      method: 'PUT', raw: 'not json at all', auth: true, tenant: TENANT_C,
    });
    assert(answer.status === 400, `the status endpoint answered ${answer.status} (400)`);
    return 'a body that is not JSON answers 400';
  }),

  // 6. A signed-in user of C waits for its project and for the list of projects.
  check('a signed-in user of C waits for its project and for the projects', async () => {
    const answer = await request(`signals/wait?topic=${TOPIC}:&topic=projects:`, {
      auth: true, tenant: TENANT_C, headers: { 'X-Project-Id': projectA.id },
    });
    assert(answer.status === 200, `the signed-in endpoint answered ${answer.status} (200)`);
    const topics = Object.keys(answer.body?.topics ?? {});
    assert(topics.includes(TOPIC), `the answer holds no ${TOPIC} topic`);
    assert(topics.includes('projects'), 'the answer holds no projects topic');
    return `HTTP 200 with ${topics.join(' and ')}`;
  }),
]);

// 3. The page. It runs after the checks above: it changes the status of B, and their listener of B
// must hear nothing.
await check('the public page follows the project of its share link', async () => {
  const page = await openPage({ base, path: `/#token=${tokenB}` });
  try {
    await until('the page shows the name of B', 30_000,
      async () => (await page.evaluate('document.getElementById("name").textContent')) === projectB.name);
    const answeredAt = await setStatus(projectB.id, 'the page sees this');
    await until('the page shows the new status', 30_000,
      async () => (await page.evaluate('document.getElementById("status").textContent')) === 'the page sees this');
    const shown = Date.now() - answeredAt;
    assert(shown <= 1500, `the page needed ${shown} ms (at most 1500)`);
    assert(page.errors.length === 0, `the page had ${page.errors.length} errors`);

    const wrong = await openPage({ base, path: '/#token=this-token-is-wrong' });
    try {
      await until('the page says the link is not valid', 30_000,
        async () => (await wrong.evaluate('document.getElementById("message").textContent')) === 'This link is not valid.');
      const name = await wrong.evaluate('document.getElementById("name").textContent');
      const status = await wrong.evaluate('document.getElementById("status").textContent');
      assert(name === '', `the page shows the name ${name}`);
      assert(status === '', `the page shows the status ${status}`);
      assert(wrong.errors.length === 0, `the page had ${wrong.errors.length} errors`);
    } finally {
      await wrong.close();
    }
    return `the page showed the new status after ${shown} ms (at most 1500)`;
  } finally {
    await page.close();
  }
});

for (const { name, ok, value } of results) {
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${value ? ` (${value})` : ''}`);
}
const failed = results.filter(r => !r.ok).length;
console.log(failed === 0 ? 'PASSED' : `FAILED (${failed} of ${results.length} checks failed)`);
process.exit(failed === 0 ? 0 : 1);
