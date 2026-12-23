import { TestBed } from '@angular/core/testing';
import { HealthService } from './health.service';

describe('HealthService', () => {
  let fetchSpy: jasmine.Spy;

  beforeEach(() => {
    fetchSpy = spyOn(window, 'fetch');
    TestBed.configureTestingModule({});
  });

  function okResponse(status: string): Response {
    return new Response(JSON.stringify({ status }), { status: 200 });
  }

  it('parses Healthy from body on construction', async () => {
    fetchSpy.and.callFake(() => Promise.resolve(okResponse('Healthy')));

    const svc = TestBed.inject(HealthService);
    await svc.refresh();

    expect(svc.status()).toBe('Healthy');
    expect(fetchSpy.calls.count()).toBeGreaterThanOrEqual(1);
  });

  it('parses Degraded from body', async () => {
    fetchSpy.and.callFake(() => Promise.resolve(okResponse('Degraded')));

    const svc = TestBed.inject(HealthService);
    await svc.refresh();

    expect(svc.status()).toBe('Degraded');
  });

  it('503 body is still honoured as the source of truth', async () => {
    // /health returns 503 for Unhealthy but still JSON — treat body, not status code.
    fetchSpy.and.callFake(() => Promise.resolve(new Response(JSON.stringify({ status: 'Unhealthy' }), { status: 503 })));

    const svc = TestBed.inject(HealthService);
    await svc.refresh();

    expect(svc.status()).toBe('Unhealthy');
  });

  it('falls back to Unhealthy when body is not parseable', async () => {
    fetchSpy.and.callFake(() => Promise.resolve(new Response('not-json', { status: 503 })));

    const svc = TestBed.inject(HealthService);
    await svc.refresh();

    expect(svc.status()).toBe('Unhealthy');
  });

  it('falls back to Unknown on network error', async () => {
    fetchSpy.and.rejectWith(new Error('offline'));

    const svc = TestBed.inject(HealthService);
    await svc.refresh();

    expect(svc.status()).toBe('Unknown');
  });

  it('polls every 30 seconds', async () => {
    jasmine.clock().install();
    try {
      fetchSpy.and.callFake(() => Promise.resolve(okResponse('Healthy')));

      const svc = TestBed.inject(HealthService);
      // Drain the construction-time refresh.
      await svc.refresh();
      const initialCalls = fetchSpy.calls.count();

      jasmine.clock().tick(30_000);
      expect(fetchSpy.calls.count()).toBeGreaterThan(initialCalls);

      jasmine.clock().tick(30_000);
      expect(fetchSpy.calls.count()).toBeGreaterThan(initialCalls + 1);
    } finally {
      jasmine.clock().uninstall();
    }
  });

  it('clears the interval when the injector is destroyed', () => {
    jasmine.clock().install();
    try {
      fetchSpy.and.callFake(() => Promise.resolve(okResponse('Healthy')));

      TestBed.inject(HealthService);
      const callsAfterCtor = fetchSpy.calls.count();

      TestBed.resetTestingModule();

      jasmine.clock().tick(120_000);
      // No further fetch calls after the DestroyRef hook fires.
      expect(fetchSpy.calls.count()).toBe(callsAfterCtor);
    } finally {
      jasmine.clock().uninstall();
    }
  });
});
