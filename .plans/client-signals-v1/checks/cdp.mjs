// Opens a page of a deployed app in headless Chrome, without the sign-in page. Used by browser.mjs.
//
// The front-end is the one that is deployed; nothing in it is replaced. Two answers change on their way in:
//   - /configuration.json loses its `auth` section, so the client library starts no sign-in;
//   - every /api/ request of the app's own origin gets the access token as its Authorization header.
// The token stays in this process: the page never sees it, and it is not sent to any other origin.
import { spawn } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

export const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));

/** Polls until the function returns something truthy; throws after the time limit. */
export async function until(what, limitMs, check) {
  const end = Date.now() + limitMs;
  while (Date.now() < end) {
    const value = await check();
    if (value) return value;
    await sleep(100);
  }
  throw new Error(`timed out after ${Math.round(limitMs / 1000)} s: ${what}`);
}

/**
 * options: base (origin), path, token, tenant (id to preselect), stub(path, method) => object | undefined (answers an
 * API request here instead of on the server), speed (makes the page's clock run faster; localhost only).
 */
export async function openPage({ base, path = '/', token, tenant, stub, speed = 1 }) {
  const origin = new URL(base).origin;
  if (speed !== 1 && !['127.0.0.1', 'localhost'].includes(new URL(base).hostname)) {
    throw new Error('speed is only for the local test');
  }
  const chrome = [process.env.BROWSER, 'C:/Program Files/Google/Chrome/Application/chrome.exe', '/usr/bin/google-chrome']
    .find(p => p && existsSync(p));
  if (!chrome) throw new Error('Chrome not found; set BROWSER.');

  const profile = mkdtempSync(join(tmpdir(), 'signals-check-'));
  const child = spawn(chrome, [
    '--headless=new', '--disable-gpu', '--no-first-run', '--remote-debugging-port=0', `--user-data-dir=${profile}`,
    '--window-size=1280,900', 'about:blank',
  ], { stdio: 'ignore' });

  const portFile = join(profile, 'DevToolsActivePort');
  const [port, wsPath] = await until('Chrome starts', 30_000, () => {
    const lines = existsSync(portFile) ? readFileSync(portFile, 'utf8').split('\n') : [];
    return lines.length > 1 && lines;
  });
  const socket = new WebSocket(`ws://127.0.0.1:${port}${wsPath}`);
  await new Promise((resolve, reject) => { socket.onopen = resolve; socket.onerror = reject; });

  let nextId = 0;
  const pending = new Map();
  const send = (method, params = {}, sessionId) => new Promise((resolve, reject) => {
    const id = ++nextId;
    pending.set(id, { resolve, reject, method });
    socket.send(JSON.stringify({ id, method, params, sessionId }));
  });

  /** Every API request of the page: method, path (without /api/), startedAt, endedAt, status, stubbed. */
  const requests = [];
  const byId = new Map();
  const errors = [];
  let configuredAt = 0;
  let session;
  const cmd = (method, params) => send(method, params, session);

  const intercept = async ({ requestId, request }) => {
    const url = new URL(request.url);
    const json = (body, status = 200) => cmd('Fetch.fulfillRequest', {
      requestId, responseCode: status, responseHeaders: [{ name: 'Content-Type', value: 'application/json' }],
      body: Buffer.from(JSON.stringify(body)).toString('base64'),
    });
    if (url.origin !== origin) return cmd('Fetch.continueRequest', { requestId });
    if (url.pathname === '/configuration.json') {
      const { auth, ...config } = await (await fetch(url)).json();
      configuredAt = Date.now(); // the client library starts now
      return json(config);
    }
    if (!url.pathname.startsWith('/api/')) return cmd('Fetch.continueRequest', { requestId });
    const answer = stub?.(url.pathname.slice(5), request.method);
    if (answer !== undefined) return json(answer);
    const headers = Object.entries(request.headers).filter(([name]) => name.toLowerCase() !== 'authorization')
      .map(([name, value]) => ({ name, value }));
    if (token) headers.push({ name: 'Authorization', value: `Bearer ${token}` });
    return cmd('Fetch.continueRequest', { requestId, headers });
  };

  socket.onmessage = event => {
    const message = JSON.parse(event.data);
    if (message.id) {
      const { resolve, reject, method } = pending.get(message.id);
      pending.delete(message.id);
      return message.error ? reject(new Error(`${method}: ${message.error.message}`)) : resolve(message.result);
    }
    const p = message.params;
    if (message.method === 'Fetch.requestPaused') {
      // A page may abort a request while it is paused; Chrome then no longer knows its id.
      intercept(p).catch(error => { if (!/Invalid InterceptionId/.test(error.message)) errors.push(error.message); });
    } else if (message.method === 'Network.requestWillBeSent' && p.request.url.startsWith(`${origin}/api/`)) {
      const url = new URL(p.request.url);
      const entry = { method: p.request.method, path: url.pathname.slice(5), query: url.search, startedAt: Date.now() };
      byId.set(p.requestId, entry);
      requests.push(entry);
    } else if (message.method === 'Network.responseReceived' && byId.has(p.requestId)) {
      byId.get(p.requestId).status = p.response.status;
    } else if ((message.method === 'Network.loadingFinished' || message.method === 'Network.loadingFailed') && byId.has(p.requestId)) {
      byId.get(p.requestId).endedAt = Date.now();
    } else if (message.method === 'Runtime.exceptionThrown') {
      errors.push(p.exceptionDetails.exception?.description ?? p.exceptionDetails.text);
    }
  };

  const { targetId } = await send('Target.createTarget', { url: 'about:blank' });
  session = (await send('Target.attachToTarget', { targetId, flatten: true })).sessionId;
  await Promise.all([cmd('Page.enable'), cmd('Runtime.enable'), cmd('Network.enable')]);
  await cmd('Emulation.setFocusEmulationEnabled', { enabled: true });
  await cmd('Fetch.enable', { patterns: [{ urlPattern: `${origin}/api/*` }, { urlPattern: `${origin}/configuration.json*` }] });
  let script = '';
  // The key TenantSession uses when nobody signed in (clients/app-client/src/index.ts).
  if (tenant) script += `localStorage.setItem('ps-tenant:' + location.origin + ':anon', ${JSON.stringify(tenant)});`;
  if (speed !== 1) {
    script += `{ const now = Date.now, t0 = now(), set = window.setTimeout;
      Date.now = () => t0 + (now() - t0) * ${speed};
      window.setTimeout = (f, ms = 0, ...a) => set(f, ms / ${speed}, ...a); }`;
  }
  if (script) await cmd('Page.addScriptToEvaluateOnNewDocument', { source: script });
  await cmd('Page.navigate', { url: origin + path });

  return {
    requests, errors,
    /** When the page got its configuration, which is when the client library starts counting activity. */
    configuredAt: () => configuredAt,
    evaluate: async expression =>
      (await cmd('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true })).result.value,
    moveMouse: (x, y) => cmd('Input.dispatchMouseEvent', { type: 'mouseMoved', x, y }),
    close: async () => {
      const exited = new Promise(resolve => child.once('exit', resolve));
      send('Browser.close').catch(() => {}); // not awaited: the connection may close before the answer
      await Promise.race([exited, sleep(5_000)]);
      child.kill();
      // Chrome can hold its profile for a moment after it exits.
      try { rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 300 }); } catch { /* temp folder */ }
    },
  };
}
