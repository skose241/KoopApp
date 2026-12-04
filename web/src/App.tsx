import { Spin } from 'antd';
import { lazy, Suspense } from 'react';
import { Navigate, Route, Routes } from 'react-router-dom';
import { Permissions } from './auth/permissions';
import RequireAuth from './auth/RequireAuth';
import RequirePermission from './auth/RequirePermission';
import AppLayout from './layout/AppLayout';

// Sayfalar rota bazlı lazy yüklenir: ilk açılışta yalnızca açılan sayfanın kodu iner.
const NotFoundPage = lazy(() => import('./pages/NotFoundPage'));
const SystemStatusPage = lazy(() => import('./pages/SystemStatusPage'));
const LoginPage = lazy(() => import('./pages/login/LoginPage'));
const ActivationPage = lazy(() => import('./pages/login/ActivationPage'));
const PasswordResetPage = lazy(() => import('./pages/login/PasswordResetPage'));
const MembersPage = lazy(() => import('./pages/members/MembersPage'));
const ImportPage = lazy(() => import('./pages/imports/ImportPage'));
const PricesPage = lazy(() => import('./pages/prices/PricesPage'));
const SuppliersPage = lazy(() => import('./pages/suppliers/SuppliersPage'));
const MilkEntryPage = lazy(() => import('./pages/milk/MilkEntryPage'));
const MilkRecordsPage = lazy(() => import('./pages/milk/MilkRecordsPage'));
const RolesPage = lazy(() => import('./pages/roles/RolesPage'));
const UsersPage = lazy(() => import('./pages/users/UsersPage'));
const RoleProposalsPage = lazy(
  () => import('./pages/roleProposals/RoleProposalsPage'),
);
const PhoneChangePage = lazy(() => import('./pages/phone/PhoneChangePage'));

// Yeni sayfa: pages/ altına bileşeni yaz, buraya <Route> ekle (izin gerekiyorsa <RequirePermission> ile sar),
// layout/AppLayout.tsx içindeki menü listesine bir öğe ekle.
export default function App() {
  return (
    <Suspense
      fallback={
        <Spin size="large" style={{ display: 'block', margin: '20vh auto' }} />
      }
    >
      <Routes>
        {/* Giriş ekranları: oturum gerekmez */}
        <Route path="giris" element={<LoginPage />} />
        <Route path="giris/ilk-giris" element={<ActivationPage />} />
        <Route path="giris/pin-unuttum" element={<PasswordResetPage />} />

        {/* Geri kalan her şey oturum ister; yoksa /giris'e yönlendirilir */}
        <Route element={<RequireAuth />}>
          <Route element={<AppLayout />}>
            {/* Sistem Durumu: giriş gerektirir, izin gerektirmez */}
            <Route index element={<SystemStatusPage />} />
            <Route path="sistem-durumu" element={<SystemStatusPage />} />
            <Route
              path="uyeler"
              element={
                <RequirePermission
                  anyOf={[
                    Permissions.MembersRecordsViewAll,
                    Permissions.MembersRecordsViewBasic,
                  ]}
                >
                  <MembersPage />
                </RequirePermission>
              }
            />
            {/* Eski adres: üye içe aktarma artık Excel İçe Aktarma sayfasının ilk sekmesi */}
            <Route
              path="uyeler/ice-aktar"
              element={<Navigate to="/ice-aktar" replace />}
            />
            <Route
              path="ice-aktar"
              element={
                <RequirePermission anyOf={[Permissions.MembersRecordsImport]}>
                  <ImportPage />
                </RequirePermission>
              }
            />
            {/* Fiyatları görmek herkese açık; düzenleme düğmeleri sayfa içinde izne göre gelir */}
            <Route
              path="fiyatlar"
              element={
                <RequirePermission anyOf={[Permissions.PricesCurrentView]}>
                  <PricesPage />
                </RequirePermission>
              }
            />
            <Route
              path="firmalar"
              element={
                <RequirePermission anyOf={[Permissions.ContractsPricesManage]}>
                  <SuppliersPage />
                </RequirePermission>
              }
            />
            <Route
              path="sut-girisi"
              element={
                <RequirePermission
                  anyOf={[
                    Permissions.MilkRecordsCreate,
                    Permissions.MilkRecordsEditAny,
                  ]}
                >
                  <MilkEntryPage />
                </RequirePermission>
              }
            />
            <Route
              path="sut-kayitlari"
              element={
                <RequirePermission anyOf={[Permissions.MilkRecordsViewAll]}>
                  <MilkRecordsPage />
                </RequirePermission>
              }
            />
            <Route
              path="roller"
              element={
                <RequirePermission anyOf={[Permissions.UsersRolesManage]}>
                  <RolesPage />
                </RequirePermission>
              }
            />
            <Route
              path="kullanicilar"
              element={
                <RequirePermission anyOf={[Permissions.UsersRolesManage]}>
                  <UsersPage />
                </RequirePermission>
              }
            />
            <Route
              path="rol-onerileri"
              element={
                <RequirePermission
                  anyOf={[
                    Permissions.UsersRolesApproveFinancial,
                    Permissions.UsersRolesManage,
                  ]}
                >
                  <RoleProposalsPage />
                </RequirePermission>
              }
            />
            <Route
              path="telefon-degistir"
              element={
                <RequirePermission anyOf={[Permissions.MembersPhoneChange]}>
                  <PhoneChangePage />
                </RequirePermission>
              }
            />
            <Route path="*" element={<NotFoundPage />} />
          </Route>
        </Route>
      </Routes>
    </Suspense>
  );
}
