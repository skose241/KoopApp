import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { getRefreshToken } from '../../auth/session';
import { server } from '../../test/server';
import { API, fakeSession, renderApp, typeOtp } from '../../test/utils';

const TC = '12345678264';
const PHONE = '0555 123 45 67';

const handlers = (calls: { start: number; set: unknown[] }) => [
  http.post(`${API}/api/auth/activation/start`, () => {
    calls.start++;
    return HttpResponse.json(
      {
        message:
          'Bilgiler doğruysa telefonunuza doğrulama kodu SMS ile gönderildi.',
      },
      { status: 202 },
    );
  }),
  http.post(`${API}/api/auth/activation/verify`, async ({ request }) => {
    const body = (await request.json()) as { code: string };
    return body.code === '246810'
      ? HttpResponse.json({
          passwordSetupToken: 'setup-token',
          expiresAtUtc: '2099-01-01T00:00:00Z',
        })
      : HttpResponse.json(
          { title: 'Doğrulama kodu hatalı ya da süresi dolmuş.' },
          { status: 400 },
        );
  }),
  http.post(`${API}/api/auth/password/set`, async ({ request }) => {
    calls.set.push(await request.json());
    return HttpResponse.json(fakeSession('acc', 'ref', 'Yeni Kullanıcı'));
  }),
  http.get(`${API}/api/me/permissions`, () =>
    HttpResponse.json({ userId: 'u1', permissions: [] }),
  ),
];

type User = ReturnType<typeof userEvent.setup>;

const startFlow = async (user: User) => {
  await user.type(await screen.findByLabelText('TC kimlik numarası'), TC);
  await user.type(screen.getByLabelText('Cep telefonu'), PHONE);
  await user.click(screen.getByRole('button', { name: /SMS kodu gönder/ }));
  await screen.findByText(/Bilgiler doğruysa telefonunuza SMS gönderildi/);
};

const goToPinStep = async (user: User) => {
  await startFlow(user);
  await typeOtp(user, '246810');
  await user.click(screen.getByRole('button', { name: /Doğrula/ }));
  await screen.findByText('Yeni PIN (tekrar)');
};

describe('İlk giriş (aktivasyon) akışı', () => {
  it('3 adım: bilgiler -> SMS kodu -> yeni PIN, sonunda giriş yapılmış olarak panele geçer', async () => {
    const calls = { start: 0, set: [] as unknown[] };
    server.use(...handlers(calls));
    renderApp('/giris/ilk-giris');
    const user = userEvent.setup();

    // Adım 1 -> 2: metin hesabın var olup olmadığını ima etmez
    await startFlow(user);
    expect(calls.start).toBe(1);
    // 60 sn geri sayım: "tekrar gönder" kapalı
    expect(
      screen.getByRole('button', {
        name: /Kodu tekrar gönder \(\d+ sn\)/,
      }),
    ).toBeDisabled();
    // Kod 6 haneden azken "Doğrula" kapalı
    expect(screen.getByRole('button', { name: /Doğrula/ })).toBeDisabled();

    // Adım 2 -> 3
    await typeOtp(user, '246810');
    await user.click(screen.getByRole('button', { name: /Doğrula/ }));
    expect(await screen.findByText('Yeni PIN (tekrar)')).toBeInTheDocument();

    // Adım 3: PIN belirle -> oturum açık, panele geçildi
    await typeOtp(user, '739518', 0);
    await typeOtp(user, '739518', 1);
    await user.click(
      screen.getByRole('button', { name: /PIN'i kaydet ve giriş yap/ }),
    );

    expect(await screen.findByText('Yeni Kullanıcı')).toBeInTheDocument();
    expect(calls.set).toEqual([
      { passwordSetupToken: 'setup-token', newPassword: '739518' },
    ]);
    expect(getRefreshToken()).toBe('ref');
  });

  it('yanlış SMS kodunda hata gösterir ve 2. adımda kalır', async () => {
    server.use(...handlers({ start: 0, set: [] }));
    renderApp('/giris/ilk-giris');
    const user = userEvent.setup();
    await startFlow(user);
    await typeOtp(user, '000000');
    await user.click(screen.getByRole('button', { name: /Doğrula/ }));
    expect(
      await screen.findByText('Doğrulama kodu hatalı ya da süresi dolmuş.'),
    ).toBeInTheDocument();
    expect(screen.queryByText('Yeni PIN (tekrar)')).not.toBeInTheDocument();
  });

  it('kolay PIN reddedilir ve NEDENİ söylenir; sunucuya gitmez', async () => {
    const calls = { start: 0, set: [] as unknown[] };
    server.use(...handlers(calls));
    renderApp('/giris/ilk-giris');
    const user = userEvent.setup();
    await goToPinStep(user);
    await typeOtp(user, '123456', 0);
    await typeOtp(user, '123456', 1);
    await user.click(
      screen.getByRole('button', { name: /PIN'i kaydet ve giriş yap/ }),
    );
    expect(
      await screen.findByText(/Ardışık rakamlar olamaz/),
    ).toBeInTheDocument();
    expect(calls.set).toHaveLength(0);
  });

  it('PIN ve tekrarı eşleşmezse uyarır', async () => {
    const calls = { start: 0, set: [] as unknown[] };
    server.use(...handlers(calls));
    renderApp('/giris/ilk-giris');
    const user = userEvent.setup();
    await goToPinStep(user);
    await typeOtp(user, '739518', 0);
    await typeOtp(user, '739519', 1);
    await user.click(
      screen.getByRole('button', { name: /PIN'i kaydet ve giriş yap/ }),
    );
    expect(
      await screen.findByText('PIN ve PIN tekrarı aynı olmalıdır.'),
    ).toBeInTheDocument();
    expect(calls.set).toHaveLength(0);
  });

  it('geçersiz telefon 1. adımda uyarılır', async () => {
    const calls = { start: 0, set: [] as unknown[] };
    server.use(...handlers(calls));
    renderApp('/giris/ilk-giris');
    const user = userEvent.setup();
    await user.type(await screen.findByLabelText('TC kimlik numarası'), TC);
    await user.type(screen.getByLabelText('Cep telefonu'), '02121234567');
    await user.click(screen.getByRole('button', { name: /SMS kodu gönder/ }));
    await waitFor(() =>
      expect(
        screen.getByText(/Geçerli bir cep telefonu numarası girin/),
      ).toBeInTheDocument(),
    );
    expect(calls.start).toBe(0);
  });

  it('otp_cooldown (429): geri sayım retryAfterSeconds ile başlar ve 2. adıma geçilmez', async () => {
    server.use(
      http.post(`${API}/api/auth/activation/start`, () =>
        HttpResponse.json(
          {
            title: 'Çok sık istek',
            status: 429,
            code: 'otp_cooldown',
            detail: 'Lütfen 30 saniye bekleyin.',
            retryAfterSeconds: 30,
          },
          { status: 429 },
        ),
      ),
    );
    renderApp('/giris/ilk-giris');
    const user = userEvent.setup();
    await user.type(await screen.findByLabelText('TC kimlik numarası'), TC);
    await user.type(screen.getByLabelText('Cep telefonu'), PHONE);
    await user.click(screen.getByRole('button', { name: /SMS kodu gönder/ }));
    expect(
      await screen.findByText('Lütfen 30 saniye bekleyin.'),
    ).toBeInTheDocument();
    expect(screen.queryByText('Yeni PIN (tekrar)')).not.toBeInTheDocument();
  });

  it('zayıf PIN sunucuda reddedilirse (weak_password) detail gösterilir', async () => {
    const calls = { start: 0, set: [] as unknown[] };
    // msw: önce verilen işleyici kazanır; özel olan başa, genel olanlar sona
    server.use(
      http.post(`${API}/api/auth/password/set`, () =>
        HttpResponse.json(
          {
            title: 'Şifre kabul edilmedi',
            status: 400,
            code: 'weak_password',
            detail: 'Bu PIN kabul edilmedi.',
          },
          { status: 400 },
        ),
      ),
      ...handlers(calls),
    );
    renderApp('/giris/ilk-giris');
    const user = userEvent.setup();
    await goToPinStep(user);
    await typeOtp(user, '739518', 0);
    await typeOtp(user, '739518', 1);
    await user.click(
      screen.getByRole('button', { name: /PIN'i kaydet ve giriş yap/ }),
    );
    expect(
      await screen.findByText('Bu PIN kabul edilmedi.'),
    ).toBeInTheDocument();
  });
});
