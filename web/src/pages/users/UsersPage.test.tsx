import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { Permissions } from '../../auth/permissions';
import { server } from '../../test/server';
import {
  makeUser,
  pagedUsers,
  problem,
  rolesHandler,
} from '../../test/userFixtures';
import { API, findModal, renderApp, signInWith } from '../../test/utils';

const ADMIN_PERMS = [
  Permissions.UsersRolesManage,
  Permissions.MembersRecordsDeactivate,
];
const TC = '12345678264';

const serve = (user = makeUser()) => {
  server.use(
    rolesHandler(),
    http.get(`${API}/api/users`, () => HttpResponse.json(pagedUsers([user]))),
    http.get(`${API}/api/users/${user.id}`, () => HttpResponse.json(user)),
  );
};

const openDrawer = async (user: ReturnType<typeof userEvent.setup>) => {
  await user.click(await screen.findByText('Ayşe Yılmaz'));
  return await screen.findByText('Kullanıcı ayrıntısı');
};

describe('Kullanıcılar sayfası: liste', () => {
  it('maskeli TC, mali rolü ayırt eden etiket, durum ve bekleyen öneriyi gösterir', async () => {
    signInWith(ADMIN_PERMS);
    serve(
      makeUser({
        roleIds: ['r-farmer', 'r-staff'],
        accountStatus: 'PendingActivation',
        pendingProposals: [
          {
            proposalId: 'p1',
            roleId: 'r-board',
            roleName: 'Board',
            roleDisplayName: 'Yönetim Kurulu',
            proposedByUserId: 'a1',
            proposedByName: 'Admin Kişi',
            proposedAtUtc: '2026-12-03T09:00:00Z',
          },
        ],
      }),
    );
    renderApp('/kullanicilar');

    expect(await screen.findByText('123******64')).toBeInTheDocument();
    expect(screen.getByText('Çalışan (mali)')).toBeInTheDocument();
    expect(screen.getByText('Çiftçi')).toBeInTheDocument();
    expect(screen.getByText('Aktivasyon bekliyor')).toBeInTheDocument();
    expect(screen.getByText('Yönetim Kurulu')).toBeInTheDocument();
  });

  it('arama ve rol filtresi sunucuya gider', async () => {
    signInWith(ADMIN_PERMS);
    const calls: URLSearchParams[] = [];
    server.use(
      rolesHandler(),
      http.get(`${API}/api/users`, ({ request }) => {
        calls.push(new URL(request.url).searchParams);
        return HttpResponse.json(pagedUsers([makeUser()]));
      }),
    );
    renderApp('/kullanicilar');
    const user = userEvent.setup();

    await user.type(await screen.findByPlaceholderText(/Ad, üye kodu/), 'Ayşe');
    await waitFor(() =>
      expect(calls.some((c) => c.get('search') === 'Ayşe')).toBe(true),
    );

    await user.click(screen.getByLabelText('Role göre süz'));
    await user.click(await screen.findByTitle('Çalışan'));
    await waitFor(() =>
      expect(calls.some((c) => c.get('roleId') === 'r-staff')).toBe(true),
    );
  });
});

describe('Personel hesabı aç formu', () => {
  const openForm = async (user: ReturnType<typeof userEvent.setup>) => {
    await user.click(
      await screen.findByRole('button', { name: /Personel hesabı aç/ }),
    );
    return await screen.findByRole('dialog');
  };

  it('boş ve hatalı alanlarda gönderilmez, nedenini söyler', async () => {
    signInWith(ADMIN_PERMS);
    serve();
    let posted = 0;
    server.use(
      http.post(`${API}/api/users`, () => {
        posted++;
        return HttpResponse.json(makeUser(), { status: 201 });
      }),
    );
    renderApp('/kullanicilar');
    const user = userEvent.setup();
    const dialog = await openForm(user);

    await user.click(within(dialog).getByRole('button', { name: 'Hesabı aç' }));
    expect(
      await within(dialog).findByText('TC kimlik numarası gerekli.'),
    ).toBeInTheDocument();
    expect(within(dialog).getByText('Ad soyad gerekli.')).toBeInTheDocument();
    expect(
      within(dialog).getByText('Telefon numarası gerekli.'),
    ).toBeInTheDocument();

    await user.type(within(dialog).getByLabelText('TC kimlik numarası'), '123');
    await user.type(within(dialog).getByLabelText('Cep telefonu'), '0212 111');
    await user.click(within(dialog).getByRole('button', { name: 'Hesabı aç' }));
    expect(
      await within(dialog).findByText(
        'TC kimlik numarası 11 haneli olmalıdır.',
      ),
    ).toBeInTheDocument();
    expect(
      await within(dialog).findByText(
        /Geçerli bir cep telefonu numarası girin/,
      ),
    ).toBeInTheDocument();
    expect(posted).toBe(0);
  });

  it('başarıda kişinin ilk girişte kendi PIN ini belirleyeceğini açıklar', async () => {
    signInWith(ADMIN_PERMS);
    serve();
    let body: unknown;
    server.use(
      http.post(`${API}/api/users`, async ({ request }) => {
        body = await request.json();
        return HttpResponse.json(makeUser({ fullName: 'Mehmet Kaya' }), {
          status: 201,
        });
      }),
    );
    renderApp('/kullanicilar');
    const user = userEvent.setup();
    const dialog = await openForm(user);

    await user.type(within(dialog).getByLabelText('TC kimlik numarası'), TC);
    await user.type(within(dialog).getByLabelText('Ad soyad'), 'Mehmet Kaya');
    await user.type(
      within(dialog).getByLabelText('Cep telefonu'),
      '0555 123 45 67',
    );
    await user.click(within(dialog).getByRole('button', { name: 'Hesabı aç' }));

    expect(
      await within(dialog).findByText(/kendi PIN'ini belirleyecek/),
    ).toBeInTheDocument();
    expect(body).toEqual({
      nationalId: TC,
      fullName: 'Mehmet Kaya',
      phoneNumber: '0555 123 45 67',
    });
  });

  it('409 national_id_in_use ve phone_in_use için anlaşılır mesaj gösterir', async () => {
    signInWith(ADMIN_PERMS);
    serve();
    let code = 'national_id_in_use';
    server.use(
      http.post(`${API}/api/users`, () =>
        problem(409, code, 'ham sunucu metni'),
      ),
    );
    renderApp('/kullanicilar');
    const user = userEvent.setup();
    const dialog = await openForm(user);

    await user.type(within(dialog).getByLabelText('TC kimlik numarası'), TC);
    await user.type(within(dialog).getByLabelText('Ad soyad'), 'Mehmet Kaya');
    await user.type(
      within(dialog).getByLabelText('Cep telefonu'),
      '05551234567',
    );
    await user.click(within(dialog).getByRole('button', { name: 'Hesabı aç' }));
    expect(
      await within(dialog).findByText(
        /TC kimlik numarasıyla kayıtlı bir hesap/,
      ),
    ).toBeInTheDocument();

    code = 'phone_in_use';
    await user.click(within(dialog).getByRole('button', { name: 'Hesabı aç' }));
    expect(
      await within(dialog).findByText(/telefon numarası başka bir kişiye ait/),
    ).toBeInTheDocument();
  });
});

describe('Kullanıcı ayrıntısı: rol ekleme ve kaldırma', () => {
  it('mali rol seçilince Yönetim Kurulu onayı uyarısı çıkar; ProposalCreated mesajı gösterilir', async () => {
    signInWith(ADMIN_PERMS);
    serve(makeUser({ roleIds: ['r-farmer'] }));
    let body: unknown;
    server.use(
      http.post(`${API}/api/users/user-1/roles`, async ({ request }) => {
        body = await request.json();
        return HttpResponse.json({
          status: 'ProposalCreated',
          proposalId: 'p1',
        });
      }),
    );
    renderApp('/kullanicilar');
    const user = userEvent.setup();
    await openDrawer(user);

    expect(
      screen.queryByText('Bu rol Yönetim Kurulu onayından sonra geçerli olur.'),
    ).not.toBeInTheDocument();
    await user.click(await screen.findByRole('radio', { name: /Çalışan/ }));
    expect(
      screen.getByText('Bu rol Yönetim Kurulu onayından sonra geçerli olur.'),
    ).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Onaya gönder' }));
    expect(
      await screen.findByText('Öneri Yönetim Kurulu onayına gönderildi.'),
    ).toBeInTheDocument();
    expect(body).toEqual({ roleId: 'r-staff' });
  });

  it('mali olmayan rol doğrudan eklenir, uyarı çıkmaz', async () => {
    signInWith(ADMIN_PERMS);
    serve(makeUser());
    server.use(
      http.post(`${API}/api/users/user-1/roles`, () =>
        HttpResponse.json({ status: 'Assigned', proposalId: null }),
      ),
    );
    renderApp('/kullanicilar');
    const user = userEvent.setup();
    await openDrawer(user);

    await user.click(await screen.findByRole('radio', { name: /Çiftçi/ }));
    expect(
      screen.queryByText('Bu rol Yönetim Kurulu onayından sonra geçerli olur.'),
    ).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Rolü ekle' }));
    expect(await screen.findByText('Rol eklendi.')).toBeInTheDocument();
  });

  it('Admin rolü olan kişide mali roller nedeniyle birlikte devre dışı olur', async () => {
    signInWith(ADMIN_PERMS);
    serve(makeUser({ roleIds: ['r-admin'] }));
    renderApp('/kullanicilar');
    const user = userEvent.setup();
    await openDrawer(user);

    expect(
      await screen.findByRole('radio', { name: /Çalışan/ }),
    ).toBeDisabled();
    expect(
      screen.getByRole('radio', { name: /Yönetim Kurulu/ }),
    ).toBeDisabled();
    expect(screen.getByRole('radio', { name: /Çiftçi/ })).toBeEnabled();
    expect(
      screen.getAllByText(/Yönetici mali rol alamaz/).length,
    ).toBeGreaterThan(0);
  });

  it('mali rolü olan kişide Admin rolü nedeniyle birlikte devre dışı olur', async () => {
    signInWith(ADMIN_PERMS);
    serve(makeUser({ roleIds: ['r-staff'] }));
    renderApp('/kullanicilar');
    const user = userEvent.setup();
    await openDrawer(user);

    expect(
      await screen.findByRole('radio', { name: /Yönetici/ }),
    ).toBeDisabled();
    expect(
      screen.getByText(/Mali rolü olan kişi Yönetici olamaz/),
    ).toBeInTheDocument();
    expect(screen.getByRole('radio', { name: /Çiftçi/ })).toBeEnabled();
  });

  it.each([
    [
      'admin_financial_conflict',
      /Yönetici \(Admin\) rolü ile mali bir rol aynı kişide olamaz/,
    ],
    ['role_already_assigned', /Bu rol kişide zaten var\./],
    ['proposal_exists', /onay bekleyen bir öneri var/],
    ['role_unassignable', /hiç kimseye verilemez/],
  ])('rol eklerken 409 %s anlaşılır gösterilir', async (code, text) => {
    signInWith(ADMIN_PERMS);
    serve(makeUser());
    server.use(
      http.post(`${API}/api/users/user-1/roles`, () => problem(409, code)),
    );
    renderApp('/kullanicilar');
    const user = userEvent.setup();
    await openDrawer(user);

    await user.click(await screen.findByRole('radio', { name: /Çiftçi/ }));
    await user.click(screen.getByRole('button', { name: 'Rolü ekle' }));
    // Sunucu metni "Sunucu metni" değil, Türkçe eşlenmiş mesaj gösterilir
    expect(await screen.findByText(text)).toBeInTheDocument();
    expect(screen.queryByText('Sunucu metni')).not.toBeInTheDocument();
  });

  it('rol kaldırmada onay penceresi çıkar; onaylanmadan istek gitmez', async () => {
    signInWith(ADMIN_PERMS);
    serve(makeUser({ roleIds: ['r-farmer'] }));
    let removed = 0;
    server.use(
      http.delete(`${API}/api/users/user-1/roles/r-farmer`, () => {
        removed++;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderApp('/kullanicilar');
    const user = userEvent.setup();
    await openDrawer(user);

    await user.click(
      await screen.findByRole('button', { name: 'Çiftçi rolünü kaldır' }),
    );
    const dialog = await findModal('Rolü kaldır');
    await user.click(within(dialog).getByRole('button', { name: 'Vazgeç' }));
    expect(removed).toBe(0);

    await user.click(
      screen.getByRole('button', { name: 'Çiftçi rolünü kaldır' }),
    );
    const dialog2 = await findModal('Rolü kaldır');
    await user.click(
      within(dialog2).getByRole('button', { name: 'Rolü kaldır' }),
    );
    expect(await screen.findByText('Rol kaldırıldı.')).toBeInTheDocument();
    expect(removed).toBe(1);
  });

  it('son Yöneticinin rolü kaldırılırken last_admin anlaşılır gösterilir', async () => {
    signInWith(ADMIN_PERMS);
    serve(makeUser({ roleIds: ['r-admin'] }));
    server.use(
      http.delete(`${API}/api/users/user-1/roles/r-admin`, () =>
        problem(409, 'last_admin'),
      ),
    );
    renderApp('/kullanicilar');
    const user = userEvent.setup();
    await openDrawer(user);

    await user.click(
      await screen.findByRole('button', { name: 'Yönetici rolünü kaldır' }),
    );
    const dialog = await findModal('Rolü kaldır');
    await user.click(
      within(dialog).getByRole('button', { name: 'Rolü kaldır' }),
    );
    expect(
      await screen.findByText(/en az bir aktif Yönetici/),
    ).toBeInTheDocument();
  });

  it('bekleyen öneri ayrıntıda görünür ve onayla geri çekilir', async () => {
    signInWith(ADMIN_PERMS);
    serve(
      makeUser({
        pendingProposals: [
          {
            proposalId: 'p1',
            roleId: 'r-staff',
            roleName: 'Staff',
            roleDisplayName: 'Çalışan',
            proposedByUserId: 'a1',
            proposedByName: 'Admin Kişi',
            proposedAtUtc: '2026-12-03T09:00:00Z',
          },
        ],
      }),
    );
    let withdrawn = 0;
    server.use(
      http.post(`${API}/api/role-proposals/p1/withdraw`, () => {
        withdrawn++;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderApp('/kullanicilar');
    const user = userEvent.setup();
    await openDrawer(user);

    expect(
      await screen.findByText('Onay bekleyen öneriler'),
    ).toBeInTheDocument();
    expect(screen.getByText(/Öneren: Admin Kişi/)).toBeInTheDocument();
    await user.click(
      screen.getByRole('button', { name: 'Çalışan önerisini geri çek' }),
    );
    const dialog = await findModal('Öneriyi geri çek');
    await user.click(within(dialog).getByRole('button', { name: 'Geri çek' }));
    expect(await screen.findByText('Öneri geri çekildi.')).toBeInTheDocument();
    expect(withdrawn).toBe(1);
  });
});

describe('Kullanıcı ayrıntısı: pasifleştirme', () => {
  it('Members.Records.Deactivate izni yoksa düğme görünmez', async () => {
    signInWith([Permissions.UsersRolesManage]);
    serve();
    renderApp('/kullanicilar');
    const user = userEvent.setup();
    await openDrawer(user);
    await screen.findByText('Rol ekle');
    expect(
      screen.queryByRole('button', { name: 'Pasifleştir' }),
    ).not.toBeInTheDocument();
  });

  it('onay penceresinden sonra pasifleştirir; last_admin hatasını açıklar', async () => {
    signInWith(ADMIN_PERMS);
    serve();
    let mode: 'ok' | 'last' = 'last';
    server.use(
      http.post(`${API}/api/users/user-1/deactivate`, () =>
        mode === 'last'
          ? problem(409, 'last_admin')
          : HttpResponse.json({ userId: 'user-1', isActive: false }),
      ),
    );
    renderApp('/kullanicilar');
    const user = userEvent.setup();
    await openDrawer(user);

    await user.click(
      await screen.findByRole('button', { name: 'Pasifleştir' }),
    );
    let dialog = await findModal('Kişiyi pasifleştir');
    await user.click(
      within(dialog).getByRole('button', { name: 'Pasifleştir' }),
    );
    expect(
      await screen.findByText(/en az bir aktif Yönetici/),
    ).toBeInTheDocument();

    mode = 'ok';
    // Kapanan penceredeki düğme DOM'da kalabilir; çekmecedeki düğmeye tıkla
    await user.click(
      screen
        .getAllByRole('button', { name: 'Pasifleştir' })
        .find((b) => !b.closest('.ant-modal'))!,
    );
    dialog = await findModal('Kişiyi pasifleştir');
    await user.click(
      within(dialog).getByRole('button', { name: 'Pasifleştir' }),
    );
    expect(
      await screen.findByText('Kişi pasifleştirildi.'),
    ).toBeInTheDocument();
  });

  it('pasif kişi için Tekrar aktifleştir görünür', async () => {
    signInWith(ADMIN_PERMS);
    serve(makeUser({ isActive: false }));
    server.use(
      http.post(`${API}/api/users/user-1/activate`, () =>
        HttpResponse.json({ userId: 'user-1', isActive: true }),
      ),
    );
    renderApp('/kullanicilar');
    const user = userEvent.setup();
    await openDrawer(user);

    await user.click(
      await screen.findByRole('button', { name: 'Tekrar aktifleştir' }),
    );
    const dialog = await findModal('Kişiyi aktifleştir');
    await user.click(
      within(dialog).getByRole('button', { name: 'Aktifleştir' }),
    );
    expect(
      await screen.findByText('Kişi tekrar aktifleştirildi.'),
    ).toBeInTheDocument();
  });
});
