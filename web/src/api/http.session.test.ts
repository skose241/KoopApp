import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import {
  clearSession,
  getAccessToken,
  getRefreshToken,
  getSessionSnapshot,
  setSession,
} from '../auth/session';
import { server } from '../test/server';
import { API, fakeSession } from '../test/utils';
import { customFetch } from './http';

const get = (path = '/x') =>
  customFetch<{ data: unknown; status: number }>(path, {});

// "new" token kabul edilir, diğerleri reddedilir
const protectedEndpoint = (path = '/x') =>
  http.get(`${API}${path}`, ({ request }) =>
    request.headers.get('Authorization') === 'Bearer new'
      ? HttpResponse.json({ ok: true })
      : new HttpResponse(null, { status: 401 }),
  );

describe('customFetch oturum yönetimi', () => {
  it('Authorization: Bearer başlığını ekler', async () => {
    setSession(fakeSession('tok'));
    let header: string | null = null;
    server.use(
      http.get(`${API}/x`, ({ request }) => {
        header = request.headers.get('Authorization');
        return HttpResponse.json({});
      }),
    );
    await get();
    expect(header).toBe('Bearer tok');
  });

  it('3 paralel istek 401 alınca refresh TAM 1 kez çağrılır ve üçü de başarıyla tekrarlanır', async () => {
    setSession(fakeSession('old', 'r1'));
    const refreshBodies: unknown[] = [];
    server.use(
      protectedEndpoint(),
      http.post(`${API}/api/auth/refresh`, async ({ request }) => {
        refreshBodies.push(await request.json());
        await delay(50); // diğer iki isteğin de 401 alıp beklemesi için zaman tanı
        return HttpResponse.json(fakeSession('new', 'r2'));
      }),
    );

    const results = await Promise.all([get(), get(), get()]);

    expect(refreshBodies).toEqual([{ refreshToken: 'r1' }]);
    expect(results.map((r) => r.status)).toEqual([200, 200, 200]);
    expect(getAccessToken()).toBe('new');
    expect(getRefreshToken()).toBe('r2'); // rotation: yeni refresh token saklandı
  });

  it("zaten yenilenmiş token varken gelen eski token 401'i yeniden refresh tetiklemez", async () => {
    setSession(fakeSession('old', 'r1'));
    let refreshCalls = 0;
    server.use(
      protectedEndpoint(),
      http.post(`${API}/api/auth/refresh`, () => {
        refreshCalls++;
        return HttpResponse.json(fakeSession('new', 'r2'));
      }),
    );
    await get();
    await get(); // yeni token'la doğrudan başarılı
    expect(refreshCalls).toBe(1);
  });

  it('refresh başarısızsa oturum temizlenir ve ilk 401 hata olarak döner', async () => {
    setSession(fakeSession('old', 'r1'));
    server.use(
      protectedEndpoint(),
      http.post(
        `${API}/api/auth/refresh`,
        () => new HttpResponse(null, { status: 401 }),
      ),
    );

    await expect(get()).rejects.toMatchObject({ status: 401 });

    expect(getAccessToken()).toBeNull();
    expect(getRefreshToken()).toBeNull();
    expect(getSessionSnapshot()).toMatchObject({
      status: 'anonymous',
      endReason: 'expired',
    });
  });

  it('refresh geçici hatayla (503) başarısız olursa oturum SİLİNMEZ', async () => {
    setSession(fakeSession('old', 'r1'));
    server.use(
      protectedEndpoint(),
      http.post(
        `${API}/api/auth/refresh`,
        () => new HttpResponse(null, { status: 503 }),
      ),
    );
    await expect(get()).rejects.toMatchObject({ status: 401 });
    expect(getRefreshToken()).toBe('r1');
    expect(getSessionSnapshot().status).toBe('authenticated');
  });

  it("auth uçlarına Bearer eklenmez ve 401'de refresh denenmez", async () => {
    setSession(fakeSession('old', 'r1'));
    let header: string | null = 'unset';
    let refreshCalls = 0;
    server.use(
      http.post(`${API}/api/auth/login`, ({ request }) => {
        header = request.headers.get('Authorization');
        return new HttpResponse(null, { status: 401 });
      }),
      http.post(`${API}/api/auth/refresh`, () => {
        refreshCalls++;
        return HttpResponse.json(fakeSession('new', 'r2'));
      }),
    );

    await expect(
      customFetch('/api/auth/login', { method: 'POST', body: '{}' }),
    ).rejects.toMatchObject({ status: 401 });

    expect(header).toBeNull();
    expect(refreshCalls).toBe(0);
    expect(getAccessToken()).toBe('old'); // yanlış PIN oturumu bozmaz
  });

  it('çıkış sırasında uçuştaki yenileme yanıtı gelirse oturum yeniden AÇILMAZ', async () => {
    setSession(fakeSession('old', 'r1'));
    server.use(
      protectedEndpoint(),
      http.post(`${API}/api/auth/refresh`, async () => {
        await delay(60);
        return HttpResponse.json(fakeSession('new', 'r2'));
      }),
    );

    const pending = get().catch((e: unknown) => e);
    await delay(20); // refresh uçuşta
    clearSession('manual'); // kullanıcı çıkış yaptı
    const result = await pending;

    expect(result).toMatchObject({ status: 401 }); // istek tekrarlanmadı
    expect(getAccessToken()).toBeNull();
    expect(getRefreshToken()).toBeNull();
    expect(getSessionSnapshot()).toMatchObject({
      status: 'anonymous',
      endReason: 'manual',
    });
  });

  it('hata gövdesindeki code ve retryAfterSeconds ApiError üzerinde okunur', async () => {
    server.use(
      http.get(`${API}/x`, () =>
        HttpResponse.json(
          {
            title: 'Çok sık istek',
            detail: 'bekleyin',
            code: 'otp_cooldown',
            retryAfterSeconds: 42,
          },
          { status: 429 },
        ),
      ),
    );
    await expect(get()).rejects.toMatchObject({
      status: 429,
      code: 'otp_cooldown',
      retryAfterSeconds: 42,
      detail: 'bekleyin',
    });
  });
});
