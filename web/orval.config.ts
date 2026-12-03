import { defineConfig } from 'orval';

// Girdi: backend'in build sırasında ürettiği OpenAPI dosyası (repoda commit'li).
// Üretilen dosyalar da commit edilir; elle düzenlenmez (bkz. README).
const input = '../backend/openapi/koopapp.json';

export default defineConfig({
  // 1) TanStack Query hook'ları + TypeScript tipleri
  api: {
    input,
    output: {
      target: 'src/api/generated/koopapp.ts',
      schemas: 'src/api/generated/model',
      client: 'react-query',
      httpClient: 'fetch',
      clean: true,
      override: {
        // Tüm istekler kendi fetch sarmalayıcımızdan geçer (base URL, ileride JWT)
        mutator: { path: 'src/api/http.ts', name: 'customFetch' },
      },
    },
  },
  // 2) Zod şemaları (ileride form/yanıt doğrulaması için); ayrı klasörde
  zod: {
    input,
    output: {
      target: 'src/api/generated/zod/koopapp.zod.ts',
      client: 'zod',
      clean: true,
    },
  },
});
