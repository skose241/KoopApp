import { Spin } from 'antd';
import { lazy, Suspense } from 'react';
import { Route, Routes } from 'react-router-dom';
import AppLayout from './layout/AppLayout';

// Sayfalar rota bazlı lazy yüklenir: ilk açılışta yalnızca açılan sayfanın kodu iner.
const NotFoundPage = lazy(() => import('./pages/NotFoundPage'));
const SystemStatusPage = lazy(() => import('./pages/SystemStatusPage'));

// Yeni sayfa: pages/ altına bileşeni yaz, buraya <Route> ekle,
// layout/AppLayout.tsx içindeki menü listesine bir öğe ekle.
export default function App() {
  return (
    <Suspense
      fallback={
        <Spin size="large" style={{ display: 'block', margin: '20vh auto' }} />
      }
    >
      <Routes>
        <Route element={<AppLayout />}>
          <Route index element={<SystemStatusPage />} />
          <Route path="sistem-durumu" element={<SystemStatusPage />} />
          <Route path="*" element={<NotFoundPage />} />
        </Route>
      </Routes>
    </Suspense>
  );
}
