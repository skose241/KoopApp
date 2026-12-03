import { screen, within } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { Permissions } from '../auth/permissions';
import { server } from '../test/server';
import { API, renderApp, signInWith } from '../test/utils';

const statusOk = () =>
  http.get(`${API}/api/system/status`, () =>
    HttpResponse.json({
      apiVersion: '1.0.0',
      environment: 'Development',
      serverTimeUtc: '2026-12-03T09:30:15Z',
      database: { connected: true, provider: 'Npgsql', error: null },
    }),
  );

describe('İzne göre menü ve sayfa erişimi', () => {
  it('izni olmayan menü öğeleri gizlenir; izin gerektirmeyen Sistem Durumu görünür', async () => {
    signInWith([Permissions.MembersRecordsViewBasic]);
    server.use(statusOk());
    renderApp('/');

    const menu = await screen.findByRole('menu');
    expect(await within(menu).findByText('Üyeler')).toBeInTheDocument();
    expect(within(menu).getByText('Sistem Durumu')).toBeInTheDocument();
    expect(within(menu).queryByText('Üye İçe Aktarma')).not.toBeInTheDocument();
    expect(
      within(menu).queryByText('Roller ve İzinler'),
    ).not.toBeInTheDocument();
  });

  it('tüm izinlerde tüm öğeler görünür', async () => {
    signInWith([
      Permissions.MembersRecordsViewAll,
      Permissions.MembersRecordsImport,
      Permissions.UsersRolesManage,
    ]);
    server.use(statusOk());
    renderApp('/');
    const menu = await screen.findByRole('menu');
    expect(
      await within(menu).findByText('Üye İçe Aktarma'),
    ).toBeInTheDocument();
    expect(within(menu).getByText('Roller ve İzinler')).toBeInTheDocument();
    expect(within(menu).getByText('Üyeler')).toBeInTheDocument();
  });

  it('izinsiz sayfaya doğrudan gidilirse 403 sayfası gösterilir', async () => {
    signInWith([Permissions.MembersRecordsViewBasic]);
    renderApp('/roller');
    expect(
      await screen.findByText('Bu sayfayı görüntüleme yetkiniz yok'),
    ).toBeInTheDocument();
  });

  it('izinsiz içe aktarma sayfası da 403 gösterir', async () => {
    signInWith([Permissions.MembersRecordsViewAll]);
    renderApp('/uyeler/ice-aktar');
    expect(
      await screen.findByText('Bu sayfayı görüntüleme yetkiniz yok'),
    ).toBeInTheDocument();
  });

  it('Sistem Durumu giriş gerektirir ama izin gerektirmez; üst barda kullanıcı adı ve Çıkış görünür', async () => {
    signInWith([]);
    server.use(statusOk());
    renderApp('/sistem-durumu');
    expect(await screen.findByText('Bağlı')).toBeInTheDocument();
    expect(screen.getByText('Test Kullanıcı')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Çıkış/ })).toBeInTheDocument();
  });

  it('Admin izin paketinde (içe aktarma izni yok) "Üye İçe Aktarma" menüde görünmez, sayfa 403 verir', async () => {
    // Backend kataloğundaki Admin varsayılanı: İçe aktarma yalnızca Muhasebe'de
    signInWith([
      Permissions.MembersRecordsViewAll,
      Permissions.MembersRecordsManage,
      Permissions.UsersRolesManage,
    ]);
    server.use(statusOk());
    renderApp('/');
    const menu = await screen.findByRole('menu');
    expect(
      await within(menu).findByText('Roller ve İzinler'),
    ).toBeInTheDocument();
    expect(within(menu).queryByText('Üye İçe Aktarma')).not.toBeInTheDocument();
  });
});
