import type { AccountInfo } from './auth-client.js';

/** What apps use of the API client. Structural, so it matches across duplicate package copies. */
export interface PlatformApi {
  get<T>(path: string, init?: RequestInit): Promise<T>;
  post<T>(path: string, body?: unknown, init?: RequestInit): Promise<T>;
  put<T>(path: string, body?: unknown, init?: RequestInit): Promise<T>;
  patch<T>(path: string, body?: unknown, init?: RequestInit): Promise<T>;
  delete<T>(path: string, init?: RequestInit): Promise<T>;
}

/** Identity claims of the signed-in account, from the ID token MSAL validated. Display only. */
export interface AccountClaims {
  /** Object id of the user in their directory. */
  oid: string | null;
  /** Id of the directory that issued the identity (personal accounts: 9188040d-6c67-4c5b-b112-36a304b66dad). */
  tid: string | null;
}

/** What apps use of the auth client. */
export interface PlatformAuth {
  getAccount(): AccountInfo | null;
  getAccountClaims(): AccountClaims;
  getError(): string | null;
  isSignedIn(): boolean;
  getAccessToken(): Promise<string | null>;
  signIn(): Promise<void>;
  switchAccount(): Promise<void>;
  signOut(): Promise<void>;
}
