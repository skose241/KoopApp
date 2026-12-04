import '@testing-library/jest-dom/vitest';
import { configure } from '@testing-library/react';
import { afterAll, afterEach, beforeAll } from 'vitest';
import { resetSessionForTests } from '../auth/session';
import { server } from './server';

// Antd (responsive/matchMedia kullanan bileşenler) jsdom'da bu API'yi bekler.
Object.defineProperty(window, 'matchMedia', {
  writable: true,
  value: (query: string) => ({
    matches: false,
    media: query,
    onchange: null,
    addEventListener: () => {},
    removeEventListener: () => {},
    addListener: () => {},
    removeListener: () => {},
    dispatchEvent: () => false,
  }),
});

// Testler gerçek backend'e bağlanmaz; MSW istekleri yakalar.
// onUnhandledFrame: 'error' => taklit edilmemiş bir istek testi bilerek patlatır.
beforeAll(() => server.listen({ onUnhandledFrame: 'error' }));
afterEach(() => {
  server.resetHandlers();
  // Oturum (bellek + sessionStorage) testler arasında sızmasın
  window.sessionStorage.clear();
  resetSessionForTests();
});
afterAll(() => server.close());

// Antd tablo/yükleme bileşenleri ResizeObserver kullanır; jsdom'da yoktur.
class ResizeObserverStub {
  observe() {}
  unobserve() {}
  disconnect() {}
}
globalThis.ResizeObserver ??= ResizeObserverStub;

// findBy*/waitFor varsayılanı 1000 ms: dosyanın ilk testinde lazy sayfa modülleri ve antd soğuk
// başlangıcı (tüm paket paralel koşarken CPU çekişmesi) bu süreyi aşabiliyordu. Başarılı
// durumda bekleme süresi uzamaz; yalnızca yavaş makinede gereksiz düşmeyi önler.
configure({ asyncUtilTimeout: 5000 });

// App.tsx'teki lazy sayfaları testler başlamadan yükle: ilk testin render'ı modül
// dönüştürmesini beklemesin. (Hook süresi, test süresinden bağımsızdır.)
beforeAll(async () => {
  await Promise.all([
    import('../pages/login/LoginPage'),
    import('../pages/login/ActivationPage'),
    import('../pages/login/PasswordResetPage'),
    import('../pages/members/MembersPage'),
    import('../pages/imports/ImportPage'),
    import('../pages/prices/PricesPage'),
    import('../pages/suppliers/SuppliersPage'),
    import('../pages/milk/MilkEntryPage'),
    import('../pages/milk/MilkRecordsPage'),
    import('../pages/roles/RolesPage'),
    import('../pages/users/UsersPage'),
    import('../pages/roleProposals/RoleProposalsPage'),
    import('../pages/phone/PhoneChangePage'),
    import('../pages/NotFoundPage'),
    import('../pages/SystemStatusPage'),
  ]);
}, 60_000);
