import type { ApiClient } from './api-client.js';

export interface TenantInfo {
  tenantId: string;
  name: string;
  roles: string[];
}

/** Response of GET me/tenants. */
export interface MyTenantsResponse {
  registered: boolean;
  displayName: string | null;
  tenants: TenantInfo[];
}

export type TenantState =
  | { status: 'idle' }                                  // not signed in / not loaded
  | { status: 'loading' }
  | { status: 'not-registered'; displayName: string | null }
  | { status: 'selecting'; tenants: TenantInfo[] }
  | { status: 'selected'; tenant: TenantInfo; tenants: TenantInfo[] }
  | { status: 'error'; error: unknown };

export interface TenantSessionOptions {
  api: ApiClient;
  /** Request header that carries the tenant id (configuration.json tenancy.header). */
  header: string;
  /** Where the choice is remembered. Make it specific to the app and the signed-in account. */
  storageKey: string;
  /** Defaults to localStorage when it is available. */
  storage?: Pick<Storage, 'getItem' | 'setItem' | 'removeItem'>;
}

/** Pause after the first refusal; it doubles with every next one. */
const FIRST_PAUSE_MS = 250;
const MAX_PAUSE_MS = 60_000;
/** Longer than the server's membership cache (5 minutes): after this the pauses start over. */
const FORGET_REFUSALS_MS = 10 * 60_000;
/** About five minutes of pauses. After that, "not registered" is taken as true. */
const MAX_NOT_REGISTERED_CHECKS = 13;

/**
 * The framework-free half of the login flow after sign-in: find the tenants of the signed-in
 * user, pick one automatically or ask, remember the choice, send it on every request and
 * recover when the server rejects it. UI adapters only render {@link TenantSession.state}.
 *
 * Dispatches a `change` event whenever the state changes.
 */
export class TenantSession extends EventTarget {
  private readonly api: ApiClient;
  private readonly header: string;
  private readonly storageKey: string;
  private readonly storage: Pick<Storage, 'getItem' | 'setItem' | 'removeItem'> | null;

  private _state: TenantState = { status: 'idle' };
  private tenants: TenantInfo[] = [];
  private loading: Promise<TenantState> | null = null;
  private refusals = 0;
  private lastRefusalAt = 0;

  constructor(options: TenantSessionOptions) {
    super();
    this.api = options.api;
    this.header = options.header;
    this.storageKey = options.storageKey;
    this.storage = options.storage ?? defaultStorage();
  }

  get state(): TenantState {
    return this._state;
  }

  /** The selected tenant's id, or null while there is no selection. */
  get currentTenantId(): string | null {
    return this._state.status === 'selected' ? this._state.tenant.tenantId : null;
  }

  /** Loads the user's tenants and settles on a state. Calls made while loading share one request. */
  load(): Promise<TenantState> {
    return this.loading ?? this.startLoad(0);
  }

  /**
   * Resolves when no load is in flight, with the current state. Unlike load() it never starts a
   * request, so guards can wait for the startup load without fetching the tenants a second time.
   */
  ready(): Promise<TenantState> {
    return this.loading ?? Promise.resolve(this._state);
  }

  /** Chooses one of the loaded tenants and remembers it. Throws when it is not one of them. */
  select(tenantId: string): void {
    const tenant = this.tenants.find(t => t.tenantId === tenantId);
    if (!tenant) {
      throw new Error(`Unknown tenant: ${tenantId}`);
    }
    this.write(tenantId);
    this.setState({ status: 'selected', tenant, tenants: this.tenants });
  }

  /**
   * Forgets the remembered choice and starts again with the tenants already loaded: selected
   * when there is only one, otherwise the picker.
   */
  reset(): void {
    this.forget();
    if (this.tenants.length === 0) {
      return;
    }
    this.settle();
  }

  /** Whether the user has the role in the selected tenant. */
  hasRole(role: string): boolean {
    if (this._state.status !== 'selected') return false;
    return this._state.tenant.roles.some(r => r.toLowerCase() === role.toLowerCase());
  }

  /** Request headers for the selected tenant; empty while there is none. */
  headers(): Record<string, string> {
    const id = this.currentTenantId;
    return id ? { [this.header]: id } : {};
  }

  subscribe(listener: (state: TenantState) => void): () => void {
    const handler = () => listener(this._state);
    this.addEventListener('change', handler);
    return () => this.removeEventListener('change', handler);
  }

  /**
   * The server refused a request because of its tenant. Every automatic retry waits first, and longer
   * each time: another server instance may answer from an old membership cache for minutes.
   */
  refused(code: string, sentTenantId: string | null): void {
    // A late answer to a request of an earlier tenant says nothing about the current one.
    if (this._state.status === 'loading' || sentTenantId !== this.currentTenantId) return;
    if (code !== 'not_registered') {
      if (this.tenants.length === 0) return;
      if (this.tenants.length > 1) {
        this.reset();
        if (code === 'tenant_forbidden') this.recheckLater();
        return;
      }
      this.forget();
      this.tenants = []; // so that reset() cannot select the refused tenant during the pause
    }
    void this.startLoad(this.nextPause()).then(state => {
      if (state.status === 'error' || (state.status === 'not-registered' && code === 'tenant_forbidden')) {
        this.recheckLater();
      }
    });
  }

  private startLoad(pauseMs: number): Promise<TenantState> {
    const run: Promise<TenantState> = this.doLoad(pauseMs).finally(() => {
      if (this.loading === run) this.loading = null;
    });
    this.loading = run;
    return run;
  }

  private async doLoad(pauseMs: number): Promise<TenantState> {
    this.setState({ status: 'loading' });
    try {
      if (pauseMs > 0) await new Promise(resolve => setTimeout(resolve, pauseMs));
      this.apply(await this.api.get<MyTenantsResponse>('me/tenants'));
    } catch (error) {
      this.setState({ status: 'error', error });
    }
    return this._state;
  }

  private apply(response: MyTenantsResponse): void {
    if (!response.registered || response.tenants.length === 0) {
      this.tenants = [];
      this.forget();
      this.setState({ status: 'not-registered', displayName: response.displayName ?? null });
    } else {
      this.tenants = response.tenants;
      this.settle();
    }
  }

  private nextPause(): number {
    const now = Date.now();
    if (now - this.lastRefusalAt > FORGET_REFUSALS_MS) this.refusals = 0;
    this.lastRefusalAt = now;
    return Math.min(FIRST_PAUSE_MS * 2 ** this.refusals++, MAX_PAUSE_MS);
  }

  /** Reads the tenants again after a pause, without showing `loading`, unless the state changed meanwhile. */
  private recheckLater(): void {
    const before = this._state;
    const pauseMs = this.nextPause();
    if (before.status === 'not-registered' && this.refusals > MAX_NOT_REGISTERED_CHECKS) return;
    setTimeout(() => void this.recheck(before), pauseMs);
  }

  private async recheck(before: TenantState): Promise<void> {
    if (this._state !== before) return;
    let response: MyTenantsResponse | null = null;
    try {
      response = await this.api.get<MyTenantsResponse>('me/tenants');
    } catch {
      // still failing: the state stays as it is
    }
    if (this._state !== before) return;
    const found = response !== null && response.registered && response.tenants.length > 0;
    if (response !== null && (found || before.status !== 'not-registered')) {
      this.apply(response);
      if (this._state.status === 'not-registered') this.recheckLater();
    } else if (before.status !== 'selecting') {
      this.recheckLater();
    }
  }

  /** Picks the state from the loaded tenants and the remembered choice. */
  private settle(): void {
    if (this.tenants.length === 1) {
      this.write(this.tenants[0].tenantId);
      this.setState({ status: 'selected', tenant: this.tenants[0], tenants: this.tenants });
      return;
    }
    const stored = this.read();
    const remembered = stored ? this.tenants.find(t => t.tenantId === stored) : undefined;
    if (remembered) {
      this.setState({ status: 'selected', tenant: remembered, tenants: this.tenants });
      return;
    }
    if (stored) {
      this.forget(); // a stale choice: the user no longer belongs to that tenant
    }
    this.setState({ status: 'selecting', tenants: this.tenants });
  }

  private setState(state: TenantState): void {
    this._state = state;
    this.dispatchEvent(new Event('change'));
  }

  private read(): string | null {
    try {
      return this.storage?.getItem(this.storageKey) ?? null;
    } catch {
      return null;
    }
  }

  private write(tenantId: string): void {
    try {
      this.storage?.setItem(this.storageKey, tenantId);
    } catch {
      // storage unavailable (private mode, quota): the choice just is not remembered
    }
  }

  private forget(): void {
    try {
      this.storage?.removeItem(this.storageKey);
    } catch {
      // see write()
    }
  }
}

function defaultStorage(): Pick<Storage, 'getItem' | 'setItem' | 'removeItem'> | null {
  try {
    return typeof localStorage === 'undefined' ? null : localStorage;
  } catch {
    return null; // access can throw when site data is blocked
  }
}
