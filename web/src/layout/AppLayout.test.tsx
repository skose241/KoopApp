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
    expect(within(menu).queryByText('İçe Aktarma')).not.toBeInTheDocument();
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
    expect(await within(menu).findByText('İçe Aktarma')).toBeInTheDocument();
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

  it('Admin izin paketinde (içe aktarma izni yok) "İçe Aktarma" menüde görünmez, sayfa 403 verir', async () => {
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
    expect(within(menu).queryByText('İçe Aktarma')).not.toBeInTheDocument();
  });

  // Backend kataloğundaki varsayılan izin paketleri (kullanıcı yönetimi ile ilgili kısım)
  const adminPerms = [
    Permissions.MembersRecordsViewAll,
    Permissions.MembersRecordsManage,
    Permissions.MembersRecordsDeactivate,
    Permissions.UsersRolesManage,
  ];
  const staffPerms = [
    Permissions.MembersRecordsViewAll,
    Permissions.MembersPhoneChange,
  ];
  const boardPerms = [
    Permissions.MembersRecordsViewAll,
    Permissions.MembersRecordsDeactivate,
    Permissions.UsersRolesApproveFinancial,
  ];

  const pendingList = (count: number) =>
    http.get(`${API}/api/role-proposals`, () =>
      HttpResponse.json({
        items: [],
        page: 1,
        pageSize: 1,
        totalCount: count,
      }),
    );

  it('Admin: Kullanıcılar ve Rol Önerileri görünür; Telefon Değiştir görünmez ve sayfa 403 verir', async () => {
    signInWith(adminPerms);
    server.use(statusOk());
    renderApp('/');
    const menu = await screen.findByRole('menu');
    expect(await within(menu).findByText('Kullanıcılar')).toBeInTheDocument();
    expect(within(menu).getByText('Rol Önerileri')).toBeInTheDocument();
    expect(
      within(menu).queryByText('Telefon Değiştir'),
    ).not.toBeInTheDocument();
  });

  it('Admin telefon değiştirme sayfasına doğrudan gidince 403 görür', async () => {
    signInWith(adminPerms);
    renderApp('/telefon-degistir');
    expect(
      await screen.findByText('Bu sayfayı görüntüleme yetkiniz yok'),
    ).toBeInTheDocument();
    expect(screen.queryByLabelText('Kişi ara')).not.toBeInTheDocument();
  });

  it('Çalışan/Muhasebe: Telefon Değiştir görünür; Kullanıcılar ve Rol Önerileri görünmez, sayfaları 403 verir', async () => {
    signInWith(staffPerms);
    server.use(statusOk());
    renderApp('/');
    const menu = await screen.findByRole('menu');
    expect(
      await within(menu).findByText('Telefon Değiştir'),
    ).toBeInTheDocument();
    expect(within(menu).queryByText('Kullanıcılar')).not.toBeInTheDocument();
    expect(within(menu).queryByText('Rol Önerileri')).not.toBeInTheDocument();
  });

  it.each(['/kullanicilar', '/rol-onerileri'])(
    'telefon izni olan ama rol yönetimi izni olmayan kişi %s sayfasında 403 görür',
    async (route) => {
      signInWith(staffPerms);
      renderApp(route);
      expect(
        await screen.findByText('Bu sayfayı görüntüleme yetkiniz yok'),
      ).toBeInTheDocument();
    },
  );

  it('Yönetim Kurulu: Rol Önerileri görünür, bekleyen sayısı rozette çıkar; Kullanıcılar ve Telefon görünmez', async () => {
    signInWith(boardPerms);
    server.use(statusOk(), pendingList(3));
    renderApp('/');
    const menu = await screen.findByRole('menu');
    const item = await within(menu).findByText('Rol Önerileri');
    expect(item).toBeInTheDocument();
    expect(await within(menu).findByText('3')).toBeInTheDocument();
    expect(within(menu).queryByText('Kullanıcılar')).not.toBeInTheDocument();
    expect(
      within(menu).queryByText('Telefon Değiştir'),
    ).not.toBeInTheDocument();
  });

  it('bekleyen öneri yoksa rozet görünmez', async () => {
    signInWith(boardPerms);
    server.use(statusOk(), pendingList(0));
    renderApp('/');
    const menu = await screen.findByRole('menu');
    await within(menu).findByText('Rol Önerileri');
    expect(menu.querySelector('.ant-badge')).toBeNull();
  });

  it('Süt ve fiyat menüsü izne göre: fiyat görme herkese açık, düzenleme/süt yalnızca ilgili izinle', async () => {
    // Admin paketi: fiyatları görür, süt ve firma yönetimi görmez
    signInWith([Permissions.PricesCurrentView, Permissions.UsersRolesManage]);
    server.use(statusOk());
    const first = renderApp('/');
    let menu = await screen.findByRole('menu');
    expect(await within(menu).findByText('Fiyatlar')).toBeInTheDocument();
    expect(within(menu).queryByText('Firmalar')).not.toBeInTheDocument();
    expect(within(menu).queryByText('Süt Girişi')).not.toBeInTheDocument();
    expect(within(menu).queryByText('Süt Kayıtları')).not.toBeInTheDocument();
    first.unmount();

    // Muhasebe paketi: hepsi
    signInWith([
      Permissions.PricesCurrentView,
      Permissions.ContractsPricesManage,
      Permissions.MilkRecordsViewAll,
      Permissions.MilkRecordsEditAny,
    ]);
    renderApp('/');
    menu = await screen.findByRole('menu');
    expect(await within(menu).findByText('Firmalar')).toBeInTheDocument();
    expect(within(menu).getByText('Süt Girişi')).toBeInTheDocument();
    expect(within(menu).getByText('Süt Kayıtları')).toBeInTheDocument();
  });
});
