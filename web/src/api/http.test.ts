import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { server } from '../test/server';
import { ApiError, customFetch } from './http';

const URL_ = 'http://localhost:5080/x';
const get = () => customFetch<{ data: unknown; status: number }>('/x', {});

describe('customFetch', () => {
  it('JSON yanıtı { data, status } olarak döner', async () => {
    server.use(http.get(URL_, () => HttpResponse.json({ a: 1 })));
    const r = await get();
    expect(r.data).toEqual({ a: 1 });
    expect(r.status).toBe(200);
  });

  it('204 yanıtında data undefined olur', async () => {
    server.use(http.get(URL_, () => new HttpResponse(null, { status: 204 })));
    expect((await get()).data).toBeUndefined();
  });

  it('JSON olmayan (HTML) yanıtta ham SyntaxError yerine ApiError fırlatır', async () => {
    server.use(
      http.get(URL_, () =>
        HttpResponse.html('<html>Bad Gateway</html>', { status: 502 }),
      ),
    );
    const err = await get().catch((e: unknown) => e);
    expect(err).toBeInstanceOf(ApiError);
    expect((err as ApiError).status).toBe(502);
    expect((err as ApiError).message).toBe(
      'Sunucudan beklenmeyen yanıt alındı',
    );
  });

  it('problem+json hatasında title/detail/errors alanlarını taşır', async () => {
    server.use(
      http.get(URL_, () =>
        HttpResponse.json(
          {
            title: 'Doğrulama hatası',
            detail: 'Geçersiz',
            errors: { tc: ['Zorunlu'] },
          },
          {
            status: 400,
            headers: { 'Content-Type': 'application/problem+json' },
          },
        ),
      ),
    );
    const err = (await get().catch((e: unknown) => e)) as ApiError;
    expect(err).toBeInstanceOf(ApiError);
    expect(err.status).toBe(400);
    expect(err.title).toBe('Doğrulama hatası');
    expect(err.detail).toBe('Geçersiz');
    expect(err.errors).toEqual({ tc: ['Zorunlu'] });
  });
});
