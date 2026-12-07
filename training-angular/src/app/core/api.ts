import { environment } from '../../environments/environment';

let apiBase = environment.apiBase;

export function setApiBase(value: string): void {
  apiBase = value;
}

export function api(path: string): string {
  return `${apiBase}${path}`;
}

export async function loadRuntimeConfig(): Promise<void> {
  try {
    const res = await fetch('/assets/config.json', { cache: 'no-store' });
    if (!res.ok) return;
    const cfg = await res.json() as { apiBase?: string };
    if (cfg?.apiBase) setApiBase(cfg.apiBase);
  } catch {
    // Keep compile-time fallback if runtime config unavailable
  }
}
