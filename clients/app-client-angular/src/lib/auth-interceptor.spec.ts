import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it, beforeEach, vi } from 'vitest';
import type { PlatformAuth } from '@patrickschop/app-client';
import { platformAuthInterceptor } from './auth-interceptor';
import { APP_CONFIG, AUTH_CLIENT } from './injection-tokens';

function fakeAuth(token: string | null): PlatformAuth {
  return {
    getAccount: () => null,
    getAccountClaims: () => ({ oid: null, tid: null }),
    getError: () => null,
    isSignedIn: () => false,
    getAccessToken: vi.fn(async () => token),
    signIn: vi.fn(async () => {}),
    switchAccount: vi.fn(async () => {}),
    signOut: vi.fn(async () => {}),
  };
}

function setup(token: string | null) {
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(withInterceptors([platformAuthInterceptor])),
      provideHttpClientTesting(),
      { provide: APP_CONFIG, useValue: { api: { root: '/api' } } },
      { provide: AUTH_CLIENT, useValue: token === null ? null : fakeAuth(token) },
    ],
  });
  const http = TestBed.inject(HttpClient);
  const controller = TestBed.inject(HttpTestingController);
  return { http, controller };
}

/** The interceptor is async (it fetches the token in a Promise), so wait a couple of microtasks
 *  before asserting on the intercepted request. */
async function flushAsync() {
  await Promise.resolve();
  await Promise.resolve();
}

describe('platformAuthInterceptor', () => {
  beforeEach(() => {
    TestBed.resetTestingModule();
  });

  it('attaches Bearer token to /api/data', async () => {
    const { http, controller } = setup('the-token');
    http.get('/api/data').subscribe({ next: () => {}, error: () => {} });
    await flushAsync();
    const req = controller.expectOne('/api/data');
    expect(req.request.headers.get('Authorization')).toBe('Bearer the-token');
    req.flush({});
  });

  it('does NOT attach Bearer token to /apix/data', async () => {
    const { http, controller } = setup('the-token');
    http.get('/apix/data').subscribe({ next: () => {}, error: () => {} });
    await flushAsync();
    const req = controller.expectOne('/apix/data');
    expect(req.request.headers.has('Authorization')).toBe(false);
    req.flush({});
  });

  it('attaches Bearer token to /api (exact match)', async () => {
    const { http, controller } = setup('the-token');
    http.get('/api').subscribe({ next: () => {}, error: () => {} });
    await flushAsync();
    const req = controller.expectOne('/api');
    expect(req.request.headers.get('Authorization')).toBe('Bearer the-token');
    req.flush({});
  });

  it('does NOT attach Bearer token to /configuration.json', async () => {
    const { http, controller } = setup('the-token');
    http.get('/configuration.json').subscribe({ next: () => {}, error: () => {} });
    const req = controller.expectOne('/configuration.json');
    expect(req.request.headers.has('Authorization')).toBe(false);
    req.flush({});
  });
});
