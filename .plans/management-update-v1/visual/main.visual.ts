// Visual check of the Management WebApp with a fake API and a fake signed-in administrator.
// shoot.mjs copies this file to src/main.visual.ts, builds it, takes the screenshots and removes it.
// Never part of the deployed app. Query parameters: theme=light|dark, act=<text of a button to click>.
import { provideZoneChangeDetection } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';
import { provideRouter, withDisabledInitialNavigation } from '@angular/router';
import { TenantSession } from '@patrickschop/app-client';
import { API_CLIENT, APP_CONFIG, AUTH_CLIENT, TENANT_SESSION } from '@patrickschop/app-client-angular';
import { AppComponent } from './app/app';
import { routes } from './app/app.routes';

const params = new URLSearchParams(location.search);
const theme = params.get('theme');
if (theme) document.documentElement.dataset['theme'] = theme;

const roles = [
  { id: 'r1', name: 'admin', displayName: 'Administrator', isDeprecated: false, assignmentCount: 2 },
  { id: 'r2', name: 'viewer', displayName: 'Viewer', isDeprecated: false, assignmentCount: 0 },
  { id: 'r3', name: 'old', displayName: 'Old role', isDeprecated: true, assignmentCount: 0 },
];
const tenants = [
  { id: 't1', name: 'Default', isDisabled: false },
  { id: 't2', name: 'Globex', isDisabled: true },
];
const teams = [
  { id: 'g1', name: 'Default', isDefault: true },
  { id: 'g2', name: 'Operations', isDefault: false },
];
const users = [
  { id: 'u1', displayName: 'Person P', email: 'p@example.test', status: 'active', createdUtc: '2026-10-21T00:00:00Z' },
  { id: 'u2', displayName: 'Person Q', email: null, status: 'invited', createdUtc: '2026-10-21T00:00:00Z' },
  { id: 'u3', displayName: 'Person R', email: null, status: 'disabled', createdUtc: '2026-10-21T00:00:00Z' },
];
const invitation = {
  invitationId: 'i1', url: 'https://example.test/invite/visual-check', expiresUtc: '2026-12-31T00:00:00Z',
};
const answers: Array<[RegExp, unknown]> = [
  [/^\/?health$/, { status: 'ok', database: 'ok' }],
  [/me\/tenants$/, { registered: true, displayName: 'Person P', tenants: [{ tenantId: 't1', name: 'Default', roles: ['admin'] }] }],
  [/admin\/applications$/, [
    { id: 'a1', key: 'management', displayName: 'Application management', tenancy: 'Multi', tenantCount: 2, userCount: 3, isDisabled: false },
    { id: 'a2', key: 'recipes', displayName: 'Recipes', tenancy: 'Single', tenantCount: 1, userCount: 1, isDisabled: true },
  ]],
  [/teams\/[^/]+\/members$/, [
    { memberId: 'm1', userId: 'u1', displayName: 'Person P', roles: ['admin'] },
    { memberId: 'm2', userId: 'u2', displayName: 'Person Q', roles: [] },
  ]],
  [/\/teams$/, teams],
  [/applications\/[^/]+\/tenants$/, tenants],
  [/applications\/[^/]+\/users$/, users],
  [/applications\/[^/]+\/users\/[^/]+$/, {
    ...users[1],
    memberships: [{ appKey: 'management', tenantName: 'Default', teamName: 'Default', memberId: 'm2', roles: ['admin'] }],
  }],
  [/applications\/[^/]+$/, { id: 'a1', key: 'management', displayName: 'Application management', tenancy: 'Multi', isDisabled: false, roles, tenants }],
  [/users\/[^/]+\/invitations$/, [{ id: 'i1', expiresUtc: '2026-12-31T00:00:00Z', status: 'open' }]],
  [/invitations\/[^/]+$/, { displayName: 'Person Q', applications: ['Application management', 'Recipes'], expiresUtc: '2026-12-31T00:00:00Z' }],
];
const get = async (path: string) => {
  const hit = answers.find(([pattern]) => pattern.test(path));
  if (!hit) throw Object.assign(new Error(`no fake answer for ${path}`), { status: 404, body: { error: 'not_found' } });
  return hit[1];
};
const refuse = async () => {
  throw Object.assign(new Error('API error 409'), { status: 409, body: { error: 'last_admin' } });
};
const api: any = { get, post: async () => invitation, put: refuse, patch: refuse, delete: refuse };
const auth: any = {
  getAccount: () => ({ name: 'Person P', username: 'p@example.test' }),
  getAccountClaims: () => ({ oid: '00000000-0000-0000-0000-000000000001', tid: '00000000-0000-0000-0000-000000000002' }),
  getError: () => null,
  isSignedIn: () => true,
  getAccessToken: async () => null,
  signIn: async () => {}, signOut: async () => {}, switchAccount: async () => {},
};

bootstrapApplication(AppComponent, {
  providers: [
    provideZoneChangeDetection({ eventCoalescing: true }),
    provideRouter(routes, withDisabledInitialNavigation()),
    { provide: APP_CONFIG, useValue: { title: 'Application Management' } },
    { provide: API_CLIENT, useValue: api },
    { provide: AUTH_CLIENT, useValue: auth },
    { provide: TENANT_SESSION, useValue: new TenantSession({ api, header: 'X-Tenant-Id', storageKey: 'visual' } as any) },
  ],
}).then(() => {
  const act = params.get('act');
  if (!act) return;
  const labels = act.split('|');
  labels.forEach((label, i) => setTimeout(() => {
    const button = Array.from(document.querySelectorAll('button')).find(b => b.textContent!.trim() === label);
    if (!button) document.body.dataset['visualMissing'] = label;
    button?.click();
  }, 1000 + i * 500));
}).catch(error => console.error(error));
