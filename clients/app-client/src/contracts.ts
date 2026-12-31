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

/** Options of one signal subscription. */
export interface SignalSubscribeOptions {
  /** Headers for the wait request, for example a player's token. Read again for every request. */
  headers?: () => Record<string, string>;
}

/** What apps use of the signal client. */
export interface PlatformSignals {
  /**
   * Calls the listener when the topic changed, and once shortly after subscribing. Returns the unsubscribe
   * function. Throws when the app has signals off.
   * When the server refuses the topic, the listener is called once and waiting for that topic stops, until it
   * is subscribed again or reset() is called.
   */
  subscribe(topic: string, listener: () => void, options?: SignalSubscribeOptions): () => void;
  /** Keeps waiting while the user is away. Returns the release function. */
  hold(): () => void;
  /** Counts as user activity: the idle time starts again. For example when a game changed. */
  keepAlive(): void;
}
