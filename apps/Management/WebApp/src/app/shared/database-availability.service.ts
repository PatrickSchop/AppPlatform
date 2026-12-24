import { Injectable, inject } from '@angular/core';
import { API_CLIENT } from '@patrickschop/app-client-angular';
import type { ApiClient } from '@patrickschop/app-client';

interface HealthResponse {
  status: string;
  database?: 'ok' | 'unavailable' | 'skipped';
}

/**
 * The database is Azure SQL serverless, which pauses when idle and needs up to a minute to resume.
 * /api/health tries a connection (which starts the resume) and answers within 2 seconds, so the
 * app polls it until the database answers instead of letting the first real request time out.
 */
@Injectable({ providedIn: 'root' })
export class DatabaseAvailabilityService {
  private api = inject(API_CLIENT) as unknown as ApiClient;

  /** Resolves once the database answers (or the API does not check it); keeps polling until then. */
  async waitUntilAvailable(retryDelayMs = 1000): Promise<void> {
    for (;;) {
      let health: HealthResponse | null = null;
      try {
        health = await this.api.get<HealthResponse>('health');
      } catch {
        // The API itself is starting too (Function App cold start): keep polling.
      }
      if (health?.database === 'ok' || health?.database === 'skipped') {
        return;
      }
      await new Promise(resolve => setTimeout(resolve, retryDelayMs));
    }
  }
}
