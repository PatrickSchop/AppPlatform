import { Injectable, InjectionToken, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { DatabaseStatusStore, type DatabaseStatus, type WaitForDatabaseOptions } from '@patrickschop/app-client';
import { API_CLIENT } from './injection-tokens';

/** Optional: override the wait's time limit or delays. */
export const DATABASE_WAIT_OPTIONS = new InjectionToken<WaitForDatabaseOptions>('DATABASE_WAIT_OPTIONS');

/**
 * Waits for the database before the router navigates. Use with
 * provideRouter(routes, withDisabledInitialNavigation()) and call start() from the root component;
 * the first navigation runs once the database answers, because route guards query it.
 */
@Injectable({ providedIn: 'root' })
export class DatabaseStatusService {
  private readonly router = inject(Router);
  private readonly store = new DatabaseStatusStore(
    inject(API_CLIENT) as { get<T>(path: string): Promise<T> },
    inject(DATABASE_WAIT_OPTIONS, { optional: true }) ?? {},
  );
  private readonly state = signal<DatabaseStatus>(this.store.getStatus());
  private navigated = false;

  /** 'waiting', 'ready' or 'failed'. */
  readonly status = this.state.asReadonly();

  constructor() {
    this.store.subscribe(() => {
      const status = this.store.getStatus();
      this.state.set(status);
      if (status === 'ready' && !this.navigated) {
        this.navigated = true;
        this.router.initialNavigation();
      }
    });
  }

  /** Idempotent. */
  start(): Promise<void> {
    return this.store.start();
  }

  /** After 'failed': wait again. */
  retry(): Promise<void> {
    return this.store.retry();
  }
}
