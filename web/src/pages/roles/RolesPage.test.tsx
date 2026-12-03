import { screen, within } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { Permissions } from '../../auth/permissions';
import { server } from '../../test/server';
import { API, renderApp, signInWith } from '../../test/utils';

describe('Roller ve izinler', () => {
  it('izin satırları x rol sütunları matrisini ve "yakında" notunu gösterir', async () => {
    signInWith([Permissions.UsersRolesManage]);
    server.use(
      http.get(`${API}/api/roles`, () =>
        HttpResponse.json([
          {
            id: '1',
            name: 'Admin',
            displayName: 'Yönetici (Admin)',
            permissions: ['Users.Roles.Manage'],
          },
          { id: '2', name: 'Farmer', displayName: 'Çiftçi', permissions: [] },
        ]),
      ),
      http.get(`${API}/api/permissions`, () =>
        HttpResponse.json([
          {
            name: 'Users.Roles.Manage',
            description: 'Kullanıcı ve rol yönetimi',
            group: 'Üyeler ve kullanıcılar',
            isFinancial: false,
          },
          {
            name: 'Milk.Records.View.All',
            description: 'Tüm süt kayıtlarını görüntüleme',
            group: 'Süt',
            isFinancial: true,
          },
        ]),
      ),
    );
    renderApp('/roller');

    expect(
      await screen.findByText('Kullanıcı ve rol yönetimi'),
    ).toBeInTheDocument();
    expect(
      screen.getByText('Rol izinlerini değiştirme yakında'),
    ).toBeInTheDocument();
    expect(
      screen.getByRole('columnheader', { name: 'Yönetici (Admin)' }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole('columnheader', { name: 'Çiftçi' }),
    ).toBeInTheDocument();
    // Mali izin etiketlenir
    const row = screen
      .getByText('Tüm süt kayıtlarını görüntüleme')
      .closest('tr')!;
    expect(within(row).getByText('Mali')).toBeInTheDocument();
    // Admin'de yönetim izni var, Çiftçi'de yok
    expect(screen.getAllByLabelText('Yönetici (Admin): var')).toHaveLength(1);
    expect(screen.queryByLabelText('Çiftçi: var')).not.toBeInTheDocument();
  });
});
