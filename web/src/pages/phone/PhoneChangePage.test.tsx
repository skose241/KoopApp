import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { Permissions } from '../../auth/permissions';
import { server } from '../../test/server';
import { problem } from '../../test/userFixtures';
import { API, renderApp, signInWith, typeOtp } from '../../test/utils';

const person = (overrides: object = {}) => ({
  userId: 'user-1',
  fullName: 'Ayşe Yılmaz',
  nationalIdMasked: '123******64',
  memberCode: 'KOY-001',
  accountActivated: true,
  isActive: true,
  ...overrides,
});

const lookup = (items: object[], seen: (string | null)[] = []) =>
  http.get(`${API}/api/users/phone-change-lookup`, ({ request }) => {
    seen.push(new URL(request.url).searchParams.get('search'));
    return HttpResponse.json(items);
  });

type User = ReturnType<typeof userEvent.setup>;

const choose = async (user: User, name = 'Ayşe') => {
  await user.type(await screen.findByLabelText('Kişi ara'), name);
  await user.click(
    await screen.findByRole('button', { name: /için telefonu değiştir/ }),
  );
};

const PHONE = '0555 987 65 43';

describe('Telefon değiştirme sayfası', () => {
  it('arama sunucuya gider; pasif kişi soluk gösterilir', async () => {
    signInWith([Permissions.MembersPhoneChange]);
    const seen: (string | null)[] = [];
    server.use(
      lookup(
        [
          person(),
          person({ userId: 'u2', fullName: 'Pasif Kişi', isActive: false }),
        ],
        seen,
      ),
    );
    renderApp('/telefon-degistir');
    const user = userEvent.setup();

    await user.type(await screen.findByLabelText('Kişi ara'), 'Kişi');
    const pasifRow = (await screen.findByText('Pasif Kişi')).closest('tr')!;
    expect(seen).toContain('Kişi');
    expect(within(pasifRow).getByText('Pasif')).toBeInTheDocument();
    expect(pasifRow).toHaveStyle({ opacity: '0.55' });
    expect(screen.getByText('Ayşe Yılmaz').closest('tr')).not.toHaveStyle({
      opacity: '0.55',
    });
  });

  it('?ara= ile gelen kısayol aramayı doldurur', async () => {
    signInWith([Permissions.MembersPhoneChange]);
    const seen: (string | null)[] = [];
    server.use(lookup([person()], seen));
    renderApp('/telefon-degistir?ara=KOY-001');

    expect(await screen.findByDisplayValue('KOY-001')).toBeInTheDocument();
    expect(await screen.findByText('Ayşe Yılmaz')).toBeInTheDocument();
    expect(seen).toContain('KOY-001');
  });

  it('iki adım: kod gönder, kodu gir; aktif hesapta eski telefon ve bekleme süresi uyarısı çıkar', async () => {
    signInWith([Permissions.MembersPhoneChange]);
    let startBody: unknown;
    let verifyBody: unknown;
    server.use(
      lookup([person()]),
      http.post(
        `${API}/api/users/user-1/phone-change/start`,
        async ({ request }) => {
          startBody = await request.json();
          return HttpResponse.json({
            expiresAtUtc: '2099-01-01T00:00:00Z',
            accountActivated: true,
            passwordResetHoldHours: 72,
          });
        },
      ),
      http.post(
        `${API}/api/users/user-1/phone-change/verify`,
        async ({ request }) => {
          verifyBody = await request.json();
          return HttpResponse.json({
            oldPhoneNotified: true,
            passwordResetHoldUntilUtc: '2026-12-06T09:00:00Z',
          });
        },
      ),
    );
    renderApp('/telefon-degistir');
    const user = userEvent.setup();

    await choose(user);
    // Adım 1: hesap kullanımda uyarısı
    expect(
      screen.getByText('Bu kişinin hesabı kullanımda'),
    ).toBeInTheDocument();
    await user.type(screen.getByLabelText('Yeni cep telefonu'), PHONE);
    await user.click(screen.getByRole('button', { name: 'Kod gönder' }));

    // Adım 2: 72 saat uyarısı ve kod kutuları
    expect(await screen.findByText(/72 saat boyunca/)).toBeInTheDocument();
    expect(screen.getByText(/eski telefona/)).toBeInTheDocument();
    expect(startBody).toEqual({ newPhoneNumber: PHONE });
    expect(
      screen.getByRole('button', { name: 'Doğrula ve değiştir' }),
    ).toBeDisabled();
    await typeOtp(user, '123456');
    await user.click(
      screen.getByRole('button', { name: 'Doğrula ve değiştir' }),
    );

    expect(
      await screen.findByText('Telefon numarası değiştirildi'),
    ).toBeInTheDocument();
    expect(
      screen.getByText(/Eski telefona bilgilendirme SMS/),
    ).toBeInTheDocument();
    expect(verifyBody).toEqual({ newPhoneNumber: PHONE, code: '123456' });
  });

  it('aktive edilmemiş hesapta bekleme süresi uyarısı çıkmaz', async () => {
    signInWith([Permissions.MembersPhoneChange]);
    server.use(
      lookup([person({ accountActivated: false })]),
      http.post(`${API}/api/users/user-1/phone-change/start`, () =>
        HttpResponse.json({
          expiresAtUtc: '2099-01-01T00:00:00Z',
          accountActivated: false,
          passwordResetHoldHours: 72,
        }),
      ),
    );
    renderApp('/telefon-degistir');
    const user = userEvent.setup();

    await choose(user);
    expect(
      screen.queryByText('Bu kişinin hesabı kullanımda'),
    ).not.toBeInTheDocument();
    await user.type(screen.getByLabelText('Yeni cep telefonu'), PHONE);
    await user.click(screen.getByRole('button', { name: 'Kod gönder' }));
    expect(
      await screen.findByText(/numarasına SMS ile 6 haneli kod/),
    ).toBeInTheDocument();
    expect(screen.queryByText(/saat boyunca/)).not.toBeInTheDocument();
  });

  it('bekleme süresi 0 ise "0 saat" yazılmaz, eski telefon uyarısı kalır', async () => {
    signInWith([Permissions.MembersPhoneChange]);
    server.use(
      lookup([person()]),
      http.post(`${API}/api/users/user-1/phone-change/start`, () =>
        HttpResponse.json({
          expiresAtUtc: '2099-01-01T00:00:00Z',
          accountActivated: true,
          passwordResetHoldHours: 0,
        }),
      ),
    );
    renderApp('/telefon-degistir');
    const user = userEvent.setup();

    await choose(user);
    await user.type(screen.getByLabelText('Yeni cep telefonu'), PHONE);
    await user.click(screen.getByRole('button', { name: 'Kod gönder' }));
    expect(await screen.findByText(/eski telefona/)).toBeInTheDocument();
    expect(screen.queryByText(/saat boyunca/)).not.toBeInTheDocument();
  });

  it('geçersiz telefon sunucuya gitmeden reddedilir', async () => {
    signInWith([Permissions.MembersPhoneChange]);
    server.use(lookup([person()]));
    renderApp('/telefon-degistir');
    const user = userEvent.setup();

    await choose(user);
    await user.type(
      screen.getByLabelText('Yeni cep telefonu'),
      '0212 111 22 33',
    );
    await user.click(screen.getByRole('button', { name: 'Kod gönder' }));
    expect(
      await screen.findByText(/Geçerli bir cep telefonu numarası girin/),
    ).toBeInTheDocument();
  });

  it.each([
    [429, 'otp_cooldown', /30 saniye sonra tekrar deneyin/],
    [429, 'rate_limited', /çok fazla kod istendi/],
    [503, 'sms_unavailable', /SMS şu anda gönderilemiyor/],
    [409, 'phone_in_use', /başka bir kişiye ait/],
    [400, 'phone_unchanged', /şu anki numarayla aynı/],
  ])(
    'kod gönderirken %i %s anlaşılır gösterilir',
    async (status, code, text) => {
      signInWith([Permissions.MembersPhoneChange]);
      server.use(
        lookup([person()]),
        http.post(`${API}/api/users/user-1/phone-change/start`, () =>
          HttpResponse.json(
            { title: 'Hata', detail: 'ham metin', code, retryAfterSeconds: 30 },
            { status },
          ),
        ),
      );
      renderApp('/telefon-degistir');
      const user = userEvent.setup();

      await choose(user);
      await user.type(screen.getByLabelText('Yeni cep telefonu'), PHONE);
      await user.click(screen.getByRole('button', { name: 'Kod gönder' }));
      expect(await screen.findByText(text)).toBeInTheDocument();
      expect(screen.queryByText('ham metin')).not.toBeInTheDocument();
    },
  );

  it('yanlış kodda invalid_code anlaşılır gösterilir ve adım 2 de kalınır', async () => {
    signInWith([Permissions.MembersPhoneChange]);
    server.use(
      lookup([person()]),
      http.post(`${API}/api/users/user-1/phone-change/start`, () =>
        HttpResponse.json({
          expiresAtUtc: '2099-01-01T00:00:00Z',
          accountActivated: true,
          passwordResetHoldHours: 72,
        }),
      ),
      http.post(`${API}/api/users/user-1/phone-change/verify`, () =>
        problem(400, 'invalid_code'),
      ),
    );
    renderApp('/telefon-degistir');
    const user = userEvent.setup();

    await choose(user);
    await user.type(screen.getByLabelText('Yeni cep telefonu'), PHONE);
    await user.click(screen.getByRole('button', { name: 'Kod gönder' }));
    await screen.findByText(/72 saat boyunca/);
    await typeOtp(user, '000000');
    await user.click(
      screen.getByRole('button', { name: 'Doğrula ve değiştir' }),
    );

    expect(
      await screen.findByText(/Girilen kod hatalı ya da süresi dolmuş/),
    ).toBeInTheDocument();
    expect(
      screen.getByRole('button', { name: 'Doğrula ve değiştir' }),
    ).toBeInTheDocument();
  });
});
