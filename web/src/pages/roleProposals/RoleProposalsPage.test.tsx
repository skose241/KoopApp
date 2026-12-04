import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { Permissions } from '../../auth/permissions';
import { server } from '../../test/server';
import { problem } from '../../test/userFixtures';
import { API, findModal, renderApp, signInWith } from '../../test/utils';

const proposal = (overrides: object = {}) => ({
  id: 'p1',
  targetUserId: 'user-1',
  targetFullName: 'Ayşe Yılmaz',
  targetNationalIdMasked: '123******64',
  targetCurrentRoleNames: ['Çiftçi'],
  roleId: 'r-staff',
  roleName: 'Staff',
  roleDisplayName: 'Çalışan',
  proposedByUserId: 'a1',
  proposedByName: 'Admin Kişi',
  proposedAtUtc: '2026-12-03T09:00:00Z',
  status: 'Pending',
  decidedByUserId: null,
  decidedByName: null,
  decidedAtUtc: null,
  ...overrides,
});

const listHandler = (byStatus: Record<string, object[]>, seen: string[] = []) =>
  http.get(`${API}/api/role-proposals`, ({ request }) => {
    const status = new URL(request.url).searchParams.get('status') ?? '';
    seen.push(status);
    const items = byStatus[status] ?? [];
    return HttpResponse.json({
      items,
      page: 1,
      pageSize: 20,
      totalCount: items.length,
    });
  });

const BOARD = [Permissions.UsersRolesApproveFinancial];

describe('Rol önerileri sayfası', () => {
  it('bekleyen öneri: kime, hangi rol, kim önerdi, ne zaman; Kurul için Onayla/Reddet görünür', async () => {
    signInWith(BOARD);
    server.use(listHandler({ Pending: [proposal()] }));
    renderApp('/rol-onerileri');

    expect(await screen.findByText('Ayşe Yılmaz')).toBeInTheDocument();
    expect(screen.getByText('123******64')).toBeInTheDocument();
    expect(screen.getByText('Çalışan')).toBeInTheDocument();
    expect(screen.getByText('Admin Kişi')).toBeInTheDocument();
    expect(screen.getByText('03.12.2026 12:00')).toBeInTheDocument(); // UTC 09:00 = TR 12:00
    expect(
      screen.getByRole('button', { name: /önerisini onayla/ }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole('button', { name: /önerisini reddet/ }),
    ).toBeInTheDocument();
  });

  it('Users.Roles.Manage sahibi (Admin) salt okunur görür: karar düğmesi yok', async () => {
    signInWith([Permissions.UsersRolesManage]);
    server.use(listHandler({ Pending: [proposal()] }));
    renderApp('/rol-onerileri');

    expect(await screen.findByText('Ayşe Yılmaz')).toBeInTheDocument();
    expect(
      screen.getByText(/yalnızca görüntüleyebilirsiniz/),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: /onayla/ }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: /reddet/ }),
    ).not.toBeInTheDocument();
  });

  it('onay penceresinden sonra onaylar ve sonucu söyler', async () => {
    signInWith(BOARD);
    server.use(listHandler({ Pending: [proposal()] }));
    let approved = 0;
    server.use(
      http.post(`${API}/api/role-proposals/p1/approve`, () => {
        approved++;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderApp('/rol-onerileri');
    const user = userEvent.setup();

    await user.click(
      await screen.findByRole('button', { name: /önerisini onayla/ }),
    );
    const dialog = await findModal('Öneriyi onayla');
    expect(approved).toBe(0);
    await user.click(within(dialog).getByRole('button', { name: 'Onayla' }));

    expect(
      await screen.findByText(/Ayşe Yılmaz kişisine "Çalışan" rolü verildi/),
    ).toBeInTheDocument();
    expect(approved).toBe(1);
  });

  it('onayda 409 admin_financial_conflict anlaşılır gösterilir', async () => {
    signInWith(BOARD);
    server.use(
      listHandler({ Pending: [proposal()] }),
      http.post(`${API}/api/role-proposals/p1/approve`, () =>
        problem(409, 'admin_financial_conflict'),
      ),
    );
    renderApp('/rol-onerileri');
    const user = userEvent.setup();

    await user.click(
      await screen.findByRole('button', { name: /önerisini onayla/ }),
    );
    const dialog = await findModal('Öneriyi onayla');
    await user.click(within(dialog).getByRole('button', { name: 'Onayla' }));
    expect(
      await screen.findByText(
        /Yönetici \(Admin\) rolü ile mali bir rol aynı kişide olamaz/,
      ),
    ).toBeInTheDocument();
  });

  it('reddetme de onay penceresi ister; Vazgeç istek göndermez', async () => {
    signInWith(BOARD);
    server.use(listHandler({ Pending: [proposal()] }));
    let rejected = 0;
    server.use(
      http.post(`${API}/api/role-proposals/p1/reject`, () => {
        rejected++;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderApp('/rol-onerileri');
    const user = userEvent.setup();

    await user.click(
      await screen.findByRole('button', { name: /önerisini reddet/ }),
    );
    let dialog = await findModal('Öneriyi reddet');
    await user.click(within(dialog).getByRole('button', { name: 'Vazgeç' }));
    expect(rejected).toBe(0);

    await waitFor(() =>
      expect(
        screen.getAllByRole('button', { name: /önerisini reddet/ }),
      ).toHaveLength(1),
    );
    await user.click(screen.getByRole('button', { name: /önerisini reddet/ }));
    dialog = await findModal('Öneriyi reddet');
    await user.click(within(dialog).getByRole('button', { name: 'Reddet' }));
    expect(await screen.findByText(/önerisi reddedildi/)).toBeInTheDocument();
    expect(rejected).toBe(1);
  });

  it('Geçmiş sekmesi karar verilmiş önerileri sonuç ve karar veren ile gösterir', async () => {
    signInWith(BOARD);
    const seen: string[] = [];
    server.use(
      listHandler(
        {
          Pending: [proposal()],
          Approved: [
            proposal({
              id: 'p2',
              targetFullName: 'Veli Demir',
              status: 'Approved',
              decidedByName: 'Kurul Üyesi',
              decidedAtUtc: '2026-12-02T10:00:00Z',
            }),
          ],
        },
        seen,
      ),
    );
    renderApp('/rol-onerileri');
    const user = userEvent.setup();

    await screen.findByText('Ayşe Yılmaz');
    await user.click(screen.getByRole('tab', { name: 'Geçmiş' }));
    expect(await screen.findByText('Veli Demir')).toBeInTheDocument();
    expect(
      within(screen.getByRole('table')).getByText('Onaylandı'),
    ).toBeInTheDocument();
    expect(screen.getByText(/Kurul Üyesi/)).toBeInTheDocument();
    expect(seen).toContain('Approved');
    expect(
      screen.queryByRole('button', { name: /önerisini onayla/ }),
    ).not.toBeInTheDocument();
  });
});
