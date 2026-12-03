import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { getRefreshToken } from '../../auth/session';
import { server } from '../../test/server';
import { API, fakeSession, renderApp, typeOtp } from '../../test/utils';

const TC = '12345678264'; // geçerli sahte TC
// Backend ProblemDetails: title kısa sabit, kullanıcı metni detail, ayırt edici code
const problem = (status: number, title: string, code: string, detail: string) =>
  HttpResponse.json({ title, status, code, detail }, { status });

const fillAndSubmit = async (user: ReturnType<typeof userEvent.setup>) => {
  await user.type(await screen.findByLabelText('TC kimlik numarası'), TC);
  await typeOtp(user, '739518');
  await user.click(screen.getByRole('button', { name: /Giriş yap/ }));
};

describe('Giriş sayfası', () => {
  it('oturum yokken korumalı sayfa /giris sayfasına yönlendirir', async () => {
    renderApp('/uyeler');
    expect(
      await screen.findByLabelText('TC kimlik numarası'),
    ).toBeInTheDocument();
    expect(screen.getByText('PIN (6 haneli)')).toBeInTheDocument();
  });

  it('401 invalid_credentials: backend detail metni ve belirgin PIN sıfırlama bağlantısı gösterilir', async () => {
    const detail =
      "TC kimlik numarası ya da PIN hatalı. PIN'inizi unuttuysanız 'PIN'imi unuttum'u kullanın.";
    server.use(
      http.post(`${API}/api/auth/login`, () =>
        problem(401, 'Giriş başarısız', 'invalid_credentials', detail),
      ),
    );
    renderApp('/giris');
    await fillAndSubmit(userEvent.setup());
    expect(await screen.findByText(detail)).toBeInTheDocument();
    expect(
      screen.getByRole('button', { name: "PIN'imi unuttum" }).closest('a'),
    ).toHaveAttribute('href', '/giris/pin-unuttum');
    expect(getRefreshToken()).toBeNull();
  });

  it('429 account_locked: kilit mesajı gösterilir', async () => {
    server.use(
      http.post(`${API}/api/auth/login`, () =>
        problem(429, 'Hesap kilitli', 'account_locked', 'kilitli'),
      ),
    );
    renderApp('/giris');
    await fillAndSubmit(userEvent.setup());
    expect(
      await screen.findByText(
        "Çok fazla hatalı deneme. Hesabınız geçici olarak kilitlendi, 15 dakika sonra tekrar deneyin ya da 'PIN'imi unuttum'u kullanın.",
      ),
    ).toBeInTheDocument();
  });

  it('429 rate_limited: ayrı mesaj gösterilir (hesap kilidi değil)', async () => {
    server.use(
      http.post(`${API}/api/auth/login`, () =>
        problem(429, 'Çok sık istek', 'rate_limited', 'x'),
      ),
    );
    renderApp('/giris');
    await fillAndSubmit(userEvent.setup());
    expect(
      await screen.findByText(
        'Çok fazla istek gönderildi, lütfen biraz bekleyin.',
      ),
    ).toBeInTheDocument();
    expect(screen.queryByText(/kilitlendi/)).not.toBeInTheDocument();
  });

  it('geçersiz TC ve eksik PIN sunucuya gitmeden uyarılır', async () => {
    let calls = 0;
    server.use(
      http.post(`${API}/api/auth/login`, () => {
        calls++;
        return HttpResponse.json(fakeSession());
      }),
    );
    renderApp('/giris');
    const user = userEvent.setup();
    await user.type(await screen.findByLabelText('TC kimlik numarası'), '123');
    await user.click(screen.getByRole('button', { name: /Giriş yap/ }));
    expect(
      await screen.findByText('TC kimlik numarası 11 haneli olmalıdır.'),
    ).toBeInTheDocument();
    expect(calls).toBe(0);
  });

  it('başarılı girişte oturum açılır ve ilk istenen sayfaya dönülür', async () => {
    server.use(
      http.post(`${API}/api/auth/login`, () =>
        HttpResponse.json(fakeSession('a', 'r', 'Ayşe Yılmaz')),
      ),
      http.get(`${API}/api/me/permissions`, () =>
        HttpResponse.json({ userId: 'u1', permissions: [] }),
      ),
    );
    renderApp('/roller');
    await fillAndSubmit(userEvent.setup());
    // /roller'e dönüldü; izin olmadığı için 403 sayfası
    expect(
      await screen.findByText('Bu sayfayı görüntüleme yetkiniz yok'),
    ).toBeInTheDocument();
    expect(screen.getByText('Ayşe Yılmaz')).toBeInTheDocument();
    expect(getRefreshToken()).toBe('r');
  });
});

describe('Oturum geri yükleme ve süre dolması', () => {
  it('sayfa yenilenince sessionStorage refresh token ile oturum sessizce açılır', async () => {
    window.sessionStorage.setItem('koopapp.refreshToken', 'stored');
    const { resetSessionForTests } = await import('../../auth/session');
    resetSessionForTests(); // "sayfa yenilendi": bellek boş, depoda refresh token var
    let body: unknown;
    server.use(
      http.post(`${API}/api/auth/refresh`, async ({ request }) => {
        body = await request.json();
        return HttpResponse.json(fakeSession('a2', 'r2', 'Mehmet Kaya'));
      }),
      http.get(`${API}/api/me/permissions`, () =>
        HttpResponse.json({ userId: 'u1', permissions: [] }),
      ),
    );
    renderApp('/roller');
    expect(await screen.findByText('Mehmet Kaya')).toBeInTheDocument();
    expect(body).toEqual({ refreshToken: 'stored' });
    expect(getRefreshToken()).toBe('r2');
  });

  it("refresh başarısız olunca giriş sayfasına yönlenir, 'Oturumunuz sona erdi' gösterilir, oturum temizlenir", async () => {
    window.sessionStorage.setItem('koopapp.refreshToken', 'dead');
    const { resetSessionForTests } = await import('../../auth/session');
    resetSessionForTests();
    server.use(
      http.post(
        `${API}/api/auth/refresh`,
        () => new HttpResponse(null, { status: 401 }),
      ),
    );
    renderApp('/uyeler');
    expect(
      await screen.findByLabelText('TC kimlik numarası'),
    ).toBeInTheDocument();
    expect(screen.getByText(/Oturumunuz sona erdi/)).toBeInTheDocument();
    expect(getRefreshToken()).toBeNull();
  });

  it('çalışırken refresh başarısız olursa (paralel 401) giriş sayfasına düşer', async () => {
    const { setSession } = await import('../../auth/session');
    setSession(fakeSession('old', 'r1'));
    server.use(
      http.get(
        `${API}/api/me/permissions`,
        () => new HttpResponse(null, { status: 401 }),
      ),
      http.post(
        `${API}/api/auth/refresh`,
        () => new HttpResponse(null, { status: 401 }),
      ),
    );
    renderApp('/uyeler');
    await waitFor(() =>
      expect(screen.getByText(/Oturumunuz sona erdi/)).toBeInTheDocument(),
    );
    expect(getRefreshToken()).toBeNull();
  });

  it('Çıkış: sunucuya logout gider, oturum temizlenir, giriş sayfasına dönülür', async () => {
    const { setSession } = await import('../../auth/session');
    setSession(fakeSession('a', 'r-out'));
    let body: unknown;
    server.use(
      http.get(`${API}/api/me/permissions`, () =>
        HttpResponse.json({ userId: 'u1', permissions: [] }),
      ),
      http.post(`${API}/api/auth/logout`, async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderApp('/');
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: /Çıkış/ }));
    expect(
      await screen.findByLabelText('TC kimlik numarası'),
    ).toBeInTheDocument();
    expect(body).toEqual({ refreshToken: 'r-out' });
    expect(getRefreshToken()).toBeNull();
    // Elle çıkışta "oturum sona erdi" uyarısı çıkmaz
    expect(screen.queryByText(/Oturumunuz sona erdi/)).not.toBeInTheDocument();
  });
});
