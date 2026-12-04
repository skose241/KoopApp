import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { Permissions } from '../../auth/permissions';
import { server } from '../../test/server';
import { API, renderApp, signInWith } from '../../test/utils';

const full = {
  id: '11111111-1111-1111-1111-111111111111',
  memberCode: 'KOY-001',
  fullName: 'Ali Veli',
  nationalIdMasked: '123******64',
  phoneNumber: '+905551234567',
  neighborhood: 'Merkez',
  accountStatus: 'PendingActivation',
  isActive: true,
};
const basic = {
  id: full.id,
  memberCode: full.memberCode,
  fullName: full.fullName,
};

const listOf = (item: object) =>
  http.get(`${API}/api/members`, () =>
    HttpResponse.json({ items: [item], page: 1, pageSize: 20, totalCount: 1 }),
  );

describe('Üyeler sayfası', () => {
  it('View.Basic: yalnızca üye kodu ve ad soyad; TC/telefon sütunları görünmez', async () => {
    signInWith([Permissions.MembersRecordsViewBasic]);
    server.use(listOf(basic));
    renderApp('/uyeler');

    expect(await screen.findByText('KOY-001')).toBeInTheDocument();
    expect(
      screen.getByRole('columnheader', { name: 'Üye kodu' }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole('columnheader', { name: 'Ad soyad' }),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole('columnheader', { name: 'TC kimlik no' }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole('columnheader', { name: 'Telefon' }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole('columnheader', { name: 'Hesap durumu' }),
    ).not.toBeInTheDocument();
  });

  it('View.All: maskeli TC, telefon, mahalle ve Türkçe hesap durumu görünür', async () => {
    signInWith([Permissions.MembersRecordsViewAll]);
    server.use(listOf(full));
    renderApp('/uyeler');

    expect(await screen.findByText('123******64')).toBeInTheDocument();
    expect(screen.getByText('+905551234567')).toBeInTheDocument();
    expect(screen.getByText('Merkez')).toBeInTheDocument();
    expect(screen.getByText('Aktivasyon bekliyor')).toBeInTheDocument();
    expect(
      screen.getByRole('columnheader', { name: 'TC kimlik no' }),
    ).toBeInTheDocument();
  });

  it('arama sunucuya (debounce sonrası) gider ve satıra tıklayınca detay çekmecesi açılır', async () => {
    signInWith([Permissions.MembersRecordsViewAll]);
    const searches: (string | null)[] = [];
    server.use(
      http.get(`${API}/api/members`, ({ request }) => {
        searches.push(new URL(request.url).searchParams.get('search'));
        return HttpResponse.json({
          items: [full],
          page: 1,
          pageSize: 20,
          totalCount: 1,
        });
      }),
      http.get(`${API}/api/members/${full.id}`, () => HttpResponse.json(full)),
    );
    renderApp('/uyeler');
    const user = userEvent.setup();

    await user.type(
      await screen.findByPlaceholderText(/Ad soyad ya da üye kodu/),
      'Ali',
    );
    await vi.waitFor(() => expect(searches).toContain('Ali'));

    await user.click(await screen.findByText('Ali Veli'));
    expect(await screen.findByText('Üye detayı')).toBeInTheDocument();
    expect(await screen.findAllByText('Aktivasyon bekliyor')).not.toHaveLength(
      0,
    );
  });

  it('telefon değiştirme izni varsa satırda kısayol görünür ve aramayı üye koduyla doldurur', async () => {
    signInWith([
      Permissions.MembersRecordsViewAll,
      Permissions.MembersPhoneChange,
    ]);
    server.use(listOf({ ...full, userId: 'user-1' }));
    server.use(
      http.get(`${API}/api/users/phone-change-lookup`, () =>
        HttpResponse.json([]),
      ),
    );
    renderApp('/uyeler');
    const user = userEvent.setup();

    await user.click(
      await screen.findByRole('link', { name: /için telefonu değiştir/ }),
    );
    expect(await screen.findByDisplayValue('KOY-001')).toBeInTheDocument();
  });

  it('telefon değiştirme izni yoksa (Admin) kısayol görünmez', async () => {
    signInWith([
      Permissions.MembersRecordsViewAll,
      Permissions.UsersRolesManage,
    ]);
    server.use(listOf({ ...full, userId: 'user-1' }));
    renderApp('/uyeler');

    await screen.findByText('KOY-001');
    expect(
      screen.queryByRole('link', { name: /telefonu değiştir/ }),
    ).not.toBeInTheDocument();
  });
});
