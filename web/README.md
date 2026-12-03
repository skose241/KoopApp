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
      http.ts              Tüm isteklerin geçtiği fetch sarmalayıcı (base URL, Bearer, 401 refresh)
      generated/           ÜRETİLEN kod: elle düzenlemeyin
        koopapp.ts           TanStack Query hook'ları (örn. useGetSystemStatus)
        model/               TypeScript tipleri
        zod/                 Zod şemaları
    auth/                  Oturum (session.ts), izinler (permissions.ts, usePermissions, RequirePermission), PIN/TC/telefon doğrulayıcıları
    layout/AppLayout.tsx   Sol menü (izne göre) + üst bar (kullanıcı adı, Çıkış) + içerik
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

## Oturum yönetimi

- **Access token yalnızca bellekte** (`src/auth/session.ts`); sayfa yenilenince kaybolur. **Refresh token sessionStorage'da**:
  sayfa yenilemede oturum sessizce geri yüklenir, sekme/tarayıcı kapanınca oturum biter. Kooperatif paneli ortak
  bilgisayarlarda açılabileceği için localStorage'dan (kalıcı) bilerek kaçınıldı.
- **İleride httpOnly cookie'ye geçiş:** refresh token'ın `httpOnly + Secure + SameSite` cookie'de tutulması XSS'e karşı en güçlü
  yoldur (JS token'ı hiç okuyamaz). Bu **backend değişikliği gerektirir** (cookie yazma, CSRF önlemi, CORS `credentials`);
  yapılınca `session.ts` ve `http.ts` içindeki refresh mantığı sadeleşir.
- `src/api/http.ts` her isteğe `Authorization: Bearer` ekler. 401 alırsa **bir kez** oturumu yeniler ve isteği tekrarlar.
  Backend refresh token'ı her kullanımda döndürür ve **aynı token iki kez kullanılırsa tüm oturum ailesini iptal eder**; bu yüzden
  paralel 401'ler **tek bir refresh çağrısını** (paylaşılan promise) bekler. Test: `src/api/http.session.test.ts`.
- `/api/auth/*` uçlarına Bearer eklenmez, onlarda 401'de refresh denenmez (yanlış PIN oturumu bozmaz).
- Refresh başarısızsa (400/401) oturum temizlenir ve `/giris` sayfasında "Oturumunuz sona erdi" gösterilir. Geçici hatada
  (ağ/5xx/429) oturum silinmez.
- Bilinen sınır: tarayıcıda sekmeyi **çoğaltmak** sessionStorage'ı kopyalar; iki sekme aynı refresh token'ı kullanırsa backend
  bunu yeniden kullanım sayıp oturumu iptal eder (yeniden giriş gerekir).

## Yetkilendirme (izinler)

Menü ve sayfalar **izne** göre gösterilir, rol adına asla bakılmaz (`docs/roller-ve-izinler.md` ilke 1). İzin adları tek yerde:
`src/auth/permissions.ts` (backend kataloğuyla aynı). İzinler `GET /api/me/permissions` ile alınır (`usePermissions()`);
sayfalar `<RequirePermission anyOf={[...]}>` ile sarılır ve izinsiz doğrudan gidilirse 403 sayfası görünür. Menüden gizlemek
güvenlik değildir; asıl denetimi backend yapar.

## Geliştirmede admin ile ilk giriş

Backend Development'ta **sahte** bir admin oluşturur (şifresiz, aktivasyon bekliyor): TC `10000000078`, telefon `05550000001`
(bkz. `backend/README.md` → "Geliştirmede nasıl giriş yapılır"). Web'den:

1. Backend ve web açıkken `http://localhost:5173/giris/ilk-giris` adresine gidin (ya da giriş ekranında "İlk giriş").
2. Yukarıdaki TC ve telefonu girin, **SMS kodu gönder**.
3. SMS gitmez: 6 haneli kod **backend konsoluna** `[GELİŞTİRME SMS] ...` satırı olarak yazılır; web'deki kutulara girin.
4. Kolay olmayan 6 haneli bir PIN belirleyin (111111, 123456, 1900-2099 ile başlayanlar, TC/telefon parçaları reddedilir; ör. 739518).
   Panele giriş yapılmış olarak geçersiniz; sonraki girişlerde TC + PIN kullanılır.
5. PIN'i unutursanız (ya da 3 ardışık kilitten sonra PIN geçersiz olursa) `/giris/pin-unuttum` aynı akışı izler.

Not: `web/.env.development` geliştirmede TC kontrol hanesi doğrulamasını kapatır (örnek veride sahte TC olabilir); üretimde ve
testlerde her zaman açıktır.

## Sayfalar ve izinleri

| Yol                                                | İzin (en az biri)                                                                                 |
| -------------------------------------------------- | ------------------------------------------------------------------------------------------------- |
| `/giris`, `/giris/ilk-giris`, `/giris/pin-unuttum` | yok (anonim)                                                                                      |
| `/`, `/sistem-durumu`                              | yalnızca giriş                                                                                    |
| `/uyeler`                                          | `Members.Records.View.All` ya da `Members.Records.View.Basic` (Basic'te TC/telefon sütunları yok) |
| `/uyeler/ice-aktar`                                | `Members.Records.Import`                                                                          |
| `/roller` (yalnızca görüntüleme)                   | `Users.Roles.Manage`                                                                              |

## Üretim derlemesi: API adresi

`npm run build` (production) için `VITE_API_BASE_URL` **zorunludur**; tanımlı değilse build hata verir (istemci sessizce
`localhost`'a gitmesin diye). Örnek: `VITE_API_BASE_URL=https://api.ornek.com npm run build`. Geliştirmede (`npm run dev`)
varsayılan `http://localhost:5080` kalır.

## Hata biçimi

Backend hataları ProblemDetails'tir: `title` kısa sabit metin, kullanıcıya gösterilecek açıklama `detail`, ayırt edici `code`
(ör. `invalid_credentials`, `account_locked`, `otp_cooldown`, `rate_limited`, `import_busy`). İstemci davranışı **code'a** göre
seçilir; durum koduna ya da metne göre değil (`src/pages/login/authErrors.ts`).
