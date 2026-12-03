import { Navigate, Outlet, useLocation } from 'react-router-dom';
import FullPageSpin from './FullPageSpin';
import { useAuth } from './useAuth';
import { useSessionRestore } from './useSessionRestore';

// Korumalı rotaları sarar: oturum yoksa /giris'e yönlendirir, girişten sonra istenen sayfaya dönülür.
export default function RequireAuth() {
  const { status, endReason } = useAuth();
  const location = useLocation();
  useSessionRestore();

  if (status === 'loading') return <FullPageSpin />;
  if (status === 'anonymous') {
    return (
      <Navigate
        to="/giris"
        replace
        state={{
          // Elle çıkışta eski sayfaya dönmeyiz (başka biri giriş yapabilir)
          from: endReason === 'manual' ? undefined : location,
          expired: endReason === 'expired',
        }}
      />
    );
  }
  return <Outlet />;
}
