# KoopApp Web (Kooperatif Paneli)

React + TypeScript + Vite + Ant Design + TanStack Query. API istemcisi Orval ile backend'in OpenAPI tanımından üretilir.

## Ön koşullar

- Node.js 24 veya üzeri (CI Node 24 kullanır) ve npm.
- Çalışan backend: `http://localhost:5080` (bkz. `backend/README.md`).
- Backend'in veritabanı için Docker Desktop (PostgreSQL konteyneri).

## Çalıştırma

```bash
cd web
npm ci                 # package-lock.json'a birebir uyarak kurar
npm run dev            # http://localhost:5173
```

Farklı adres için `web/.env.local` içine `VITE_API_BASE_URL=http://...` yazın.

| Komut                  | Ne yapar                                                     |
| ---------------------- | ------------------------------------------------------------ |
| `npm run lint`         | ESLint                                                       |
| `npm run typecheck`    | `tsc --noEmit`                                               |
| `npm test -- --run`    | Vitest (API, MSW ile taklit edilir; gerçek backend gerekmez) |
| `npm run build`        | Üretim derlemesi (`dist/`)                                   |
| `npm run api:generate` | OpenAPI'den API kodunu yeniden üretir                        |
| `npm run format`       | Prettier                                                     |

## Klasör yapısı

```
web/
  orval.config.ts          Orval ayarı (girdi: ../backend/openapi/koopapp.json)
  src/
    main.tsx               Giriş: Ant Design (tr_TR), TanStack Query, Router sağlayıcıları
    App.tsx                Rota tanımları
    queryClient.ts         TanStack Query varsayılanları
    dayjs.ts               Türkçe locale + Türkiye saati yardımcısı
    api/
      http.ts              Tüm isteklerin geçtiği fetch sarmalayıcı (base URL, ileride JWT)
      generated/           ÜRETİLEN kod: elle düzenlemeyin
        koopapp.ts           TanStack Query hook'ları (örn. useGetSystemStatus)
        model/               TypeScript tipleri
        zod/                 Zod şemaları
    layout/AppLayout.tsx   Sol menü + üst bar + içerik
    pages/                 Sayfalar
    test/                  Test altyapısı (MSW sunucusu, jsdom ayarları)
```

## API değişince

1. Backend'de endpoint ekle/değiştir (`.WithName("...")` ile operationId ver).
2. `cd backend && dotnet build` — `backend/openapi/koopapp.json` güncellenir.
3. `cd web && npm run api:generate` — `src/api/generated/` güncellenir.
4. Backend'in OpenAPI dosyasını ve üretilen web kodunu birlikte commit edin.

Üretilen dosyalar **bilerek repoya commit edilir**: böylece kod okunabilir ve incelenebilir, ve CI üretimi yeniden çalıştırıp `git diff` ile karşılaştırarak commit edilen kodun güncel olduğunu doğrular. Güncel değilse CI kırılır. Bu dosyaları elle düzenlemeyin; değişiklik Orval ayarında (`orval.config.ts`) ya da `src/api/http.ts` içinde yapılır.

## Yeni sayfa ekleme

1. `src/pages/YeniSayfa.tsx` bileşenini yazın. Veri için `src/api/generated/koopapp.ts` içindeki hook'ları kullanın (API'yi elle `fetch` ile çağırmayın).
2. `src/App.tsx` içine `<Route path="yeni-sayfa" element={<YeniSayfa />} />` ekleyin.
3. `src/layout/AppLayout.tsx` içindeki `menuItems` listesine menü öğesini ekleyin.
4. Kullanıcıya görünen tüm metinler Türkçe olmalı; yanına bir test ekleyin (örnek: `SystemStatusPage.test.tsx`).
