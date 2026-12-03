import '@testing-library/jest-dom/vitest';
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
