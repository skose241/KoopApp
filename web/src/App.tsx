import { Route, Routes } from 'react-router-dom';
import AppLayout from './layout/AppLayout';
import NotFoundPage from './pages/NotFoundPage';
import SystemStatusPage from './pages/SystemStatusPage';

// Yeni sayfa: pages/ altına bileşeni yaz, buraya <Route> ekle,
// layout/AppLayout.tsx içindeki menü listesine bir öğe ekle.
export default function App() {
  return (
    <Routes>
      <Route element={<AppLayout />}>
        <Route index element={<SystemStatusPage />} />
        <Route path="sistem-durumu" element={<SystemStatusPage />} />
        <Route path="*" element={<NotFoundPage />} />
      </Route>
    </Routes>
  );
}
