import { describe, it, expect } from 'vitest';
import { AuthClient } from './auth-client.js';

// AuthClient has a private constructor and dynamically imports @azure/msal-browser, so the full
// static `create()` path is not exercised here. Instead we test getAccountClaims() by attaching a
// fake msal instance to a prototype-created object: it has no private state to keep that affects
// this method (the only fields read are `this.msal.getActiveAccount()`), and the interface the
// fake implements is the only one the method sees.
function makeClient(msal: unknown): AuthClient {
  const client = Object.create(AuthClient.prototype) as AuthClient;
  (client as unknown as { msal: unknown }).msal = msal;
  return client;
}

describe('AuthClient.getAccountClaims', () => {
  it('returns oid and tid from the active account ID token claims', () => {
    const msal = {
      getActiveAccount: () => ({
        username: 'q@example.test',
        name: 'Q',
        homeAccountId: 'acct-1',
        idTokenClaims: { oid: 'o', tid: 't' },
      }),
    };
    const client = makeClient(msal);

    expect(client.getAccountClaims()).toEqual({ oid: 'o', tid: 't' });
  });

  it('returns null for both claims when there is no active account', () => {
    const msal = {
      getActiveAccount: () => null,
    };
    const client = makeClient(msal);

    expect(client.getAccountClaims()).toEqual({ oid: null, tid: null });
  });

  it('returns null for a missing claim when the active account has no idTokenClaims', () => {
    const msal = {
      getActiveAccount: () => ({
        username: 'q@example.test',
        homeAccountId: 'acct-1',
      }),
    };
    const client = makeClient(msal);

    expect(client.getAccountClaims()).toEqual({ oid: null, tid: null });
  });
});
