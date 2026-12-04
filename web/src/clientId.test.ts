import { afterEach, describe, expect, it, vi } from 'vitest';
import { newClientId } from './clientId';

const UUID_V4 =
  /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/;

describe('newClientId', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('randomUUID varsa onu kullanır', () => {
    expect(newClientId()).toMatch(UUID_V4);
  });

  it('güvenli olmayan bağlamda (randomUUID yok) yine geçerli UUID v4 üretir', () => {
    const real = globalThis.crypto;
    vi.stubGlobal('crypto', {
      getRandomValues: real.getRandomValues.bind(real),
    });
    const a = newClientId();
    const b = newClientId();
    expect(a).toMatch(UUID_V4);
    expect(b).toMatch(UUID_V4);
    expect(a).not.toBe(b);
  });
});
