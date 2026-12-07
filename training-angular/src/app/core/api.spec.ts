import { api, loadRuntimeConfig, setApiBase } from './api';
import { environment } from '../../environments/environment';

describe('api / loadRuntimeConfig', () => {
  afterEach(() => {
    setApiBase(environment.apiBase);
  });

  it('api() prepends the current base', () => {
    setApiBase('https://example.test');
    expect(api('/x')).toBe('https://example.test/x');
  });

  it('loadRuntimeConfig overrides base when fetch returns 200 with apiBase', async () => {
    spyOn(window, 'fetch').and.resolveTo(
      new Response(JSON.stringify({ apiBase: 'https://cfg.test' }), { status: 200 })
    );
    await loadRuntimeConfig();
    expect(api('/y')).toBe('https://cfg.test/y');
  });

  it('loadRuntimeConfig keeps env fallback on 404', async () => {
    setApiBase('https://initial.test');
    spyOn(window, 'fetch').and.resolveTo(new Response('', { status: 404 }));
    await loadRuntimeConfig();
    expect(api('/z')).toBe('https://initial.test/z');
  });

  it('loadRuntimeConfig keeps env fallback on network error', async () => {
    setApiBase('https://initial.test');
    spyOn(window, 'fetch').and.rejectWith(new Error('offline'));
    await loadRuntimeConfig();
    expect(api('/z')).toBe('https://initial.test/z');
  });

  it('loadRuntimeConfig ignores empty apiBase field', async () => {
    setApiBase('https://initial.test');
    spyOn(window, 'fetch').and.resolveTo(
      new Response(JSON.stringify({ apiBase: '' }), { status: 200 })
    );
    await loadRuntimeConfig();
    expect(api('/z')).toBe('https://initial.test/z');
  });
});
