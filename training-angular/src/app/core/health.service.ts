import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { api } from './api';

export type HealthStatus = 'Healthy' | 'Degraded' | 'Unhealthy' | 'Unknown';

interface HealthResponse {
  status: HealthStatus;
}

const POLL_INTERVAL_MS = 30_000;

@Injectable({ providedIn: 'root' })
export class HealthService {
  readonly status = signal<HealthStatus>('Unknown');
  private timer: ReturnType<typeof setInterval> | null = null;

  constructor() {
    const destroyRef = inject(DestroyRef);
    void this.refresh();
    this.timer = setInterval(() => void this.refresh(), POLL_INTERVAL_MS);
    destroyRef.onDestroy(() => {
      if (this.timer !== null) clearInterval(this.timer);
    });
  }

  async refresh(): Promise<void> {
    try {
      const res = await fetch(api('/health'), { cache: 'no-store' });
      // /health returns 503 for Unhealthy but still JSON; treat body as source of truth.
      const body = (await res.json().catch(() => null)) as HealthResponse | null;
      this.status.set(body?.status ?? 'Unhealthy');
    } catch {
      this.status.set('Unknown');
    }
  }
}
