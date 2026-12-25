// Usage (repository root): node .plans/management-update-v1/visual/shoot.mjs <output folder>
// Builds the WebApp with main.visual.ts and saves one PNG per page and theme. Needs Google
// Chrome (set BROWSER to its path if it is not found). Edge does not work: its launcher exits before
// the screenshot is written.
import { execFile, execFileSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, statSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { dirname, extname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const app = resolve(here, '../../../apps/Management/WebApp');
const out = resolve(process.argv[2] ?? join(here, 'shots'));
const browser = [
  process.env.BROWSER,
  'C:/Program Files/Google/Chrome/Application/chrome.exe',
  '/usr/bin/google-chrome',
].find(p => p && existsSync(p));
if (!browser) throw new Error('No browser found; set BROWSER.');

const pages = [
  ['applications', '/applications'],
  ['application-settings', '/applications/a1'],
  ['application-roles', '/applications/a1', 'Roles'],
  ['application-tenants', '/applications/a1', 'Tenants'],
  ['confirm-dialog', '/applications/a1', 'Roles|Delete'],
  ['toast-error', '/applications/a1', 'Save'],
  ['tenant', '/applications/a1/tenants/t1'],
  ['team', '/applications/a1/tenants/t1/teams/g1'],
  ['users', '/users'],
  ['user-profile', '/users/u2?appId=a1'],
  ['user-memberships', '/users/u2?appId=a1', 'Memberships'],
  ['user-invitations', '/users/u2?appId=a1', 'Invitations'],
  ['invite-dialog', '/users/u2?appId=a1', 'Invitations|Create new invite link'],
  ['accept-invite', '/invite/' + 'A'.repeat(43)],
  ['no-access', '/no-access'],
  ['error', '/error?message=The%20management%20API%20returned%20HTTP%20500.'],
];

const work = mkdtempSync(join(tmpdir(), 'management-visual-'));
const entry = join(app, 'src/main.visual.ts');
let server;
try {
  copyFileSync(join(here, 'main.visual.ts'), entry);
  execFileSync(process.execPath, [
    join(app, 'node_modules/@angular/cli/bin/ng.js'), 'build', '--configuration', 'development',
    '--browser', 'src/main.visual.ts', '--output-path', join(work, 'dist'),
  ], { cwd: app, stdio: 'inherit' });

  const root = join(work, 'dist/browser');
  const types = { '.js': 'text/javascript', '.css': 'text/css', '.html': 'text/html', '.ico': 'image/x-icon' };
  server = createServer((req, res) => {
    let file = join(root, decodeURIComponent(new URL(req.url, 'http://x').pathname));
    if (!file.startsWith(root) || !existsSync(file) || statSync(file).isDirectory()) file = join(root, 'index.html');
    res.writeHead(200, { 'Content-Type': types[extname(file)] ?? 'application/octet-stream' });
    res.end(readFileSync(file));
  });
  await new Promise(done => server.listen(0, '127.0.0.1', done));
  const base = `http://127.0.0.1:${server.address().port}`;
  mkdirSync(out, { recursive: true });

  const jobs = pages.flatMap(([name, path, act]) => ['light', 'dark'].map(theme => {
    const url = new URL(path, base);
    url.searchParams.set('theme', theme);
    if (act) url.searchParams.set('act', act);
    return { file: join(out, `${name}-${theme}.png`), url: url.href };
  }));
  let failed = 0;
  let next = 0;
  await Promise.all([0, 1, 2, 3].map(async worker => {
    while (next < jobs.length) {
      const job = jobs[next++];
      rmSync(job.file, { force: true });
      await new Promise(done => execFile(browser, [
        '--headless=new', '--disable-gpu', '--hide-scrollbars', '--no-first-run',
        `--user-data-dir=${join(work, `profile-${worker}`)}`,
        '--window-size=1280,900', '--virtual-time-budget=4000', `--screenshot=${job.file}`, job.url,
      ], { timeout: 30000 }, done));
      if (!existsSync(job.file)) { failed++; console.error(`no screenshot: ${job.file}`); }
    }
  }));
  console.log(`${jobs.length - failed} of ${jobs.length} screenshots in ${out}`);
  process.exitCode = failed ? 1 : 0;
} finally {
  server?.close();
  rmSync(entry, { force: true });
  // The browser can hold its profile for a moment after it exits; a leftover temp folder is harmless.
  try { rmSync(work, { recursive: true, force: true, maxRetries: 5, retryDelay: 300 }); } catch { console.warn(`left behind: ${work}`); }
}
