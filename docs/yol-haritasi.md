# KoopApp Yol Haritası

> Kabul tarihi: 2026-12-03. Öncelik: **önce kooperatif web paneli, mobil sonra.**
> Gerekçe: Veri girişi (üye, fiyat, süt) kooperatif tarafında başlar; çiftçinin mobilde görecek bir şeyi olması için önce verinin girilmesi gerekir.

## Çalışma düzeni
* Her özellikte sıra: **backend-agent** API'yi yazar → **web-agent** paneli yazar → (ilgili fazda) **mobile-agent** → faz sonunda **reviewer-agent** kontrol eder.
* Her faz/özellik **ayrı bir dalda** geliştirilir ve **pull request** ile `main`'e birleştirilir. `main`'e doğrudan kod yazılmaz.
* Para ve hakediş ile ilgili fazlardan önce kurallar `docs/` altında yazılıp kullanıcıyla netleştirilir, sonra kodlanır.
* Kullanıcı kodu okur ve sorgular; değişiklikleri ajanlar yapar. Bu yüzden kod okunabilir, açıklamalı ve "neden"i belli olacak şekilde yazılır.

## Fazlar

### Faz 0 — Temel iskelet
* Klasör yapısı: `backend/`, `web/`, `mobile/` (sonra), `docker/`, `docs/`
* Docker Compose ile geliştirme veritabanı (PostgreSQL)
* Backend iskeleti: .NET 10, katmanlar, Serilog, OpenAPI, sağlık (health) endpoint'i
* Web iskeleti: Vite + React + TypeScript + Ant Design + TanStack Query + Orval
* GitHub Actions: her push'ta derleme ve testler
* **Uçtan uca ince dilim:** web sayfası → API → veritabanı bağlantısının çalıştığını gösteren tek ekran
* Mobil iskelet, web önceliği nedeniyle mobil ilk kez gerektiğinde kurulacak.

### Faz 1 — Üyeler, roller, giriş
* Çiftçi ve çalışan varlıkları, izin tabanlı rol modeli
* Excel'den üye içe aktarma
* TC + telefon ile ilk giriş, OTP, şifre belirleme, JWT + refresh token (SMS ilk aşamada sahte servis ile konsola yazılır)

### Faz 2 — Süt ve fiyatlar
* Sözleşme ve fiyat geçmişi (geçerlilik tarihli)
* Çalışanın günlük sabah/akşam süt girişi
* Çiftçinin günlük/aylık süt ve kazanç görünümü, fiyat grafiği

### Faz 3 — Hakediş ve borç
* Alışveriş merkezi işlemleri, veresiye ve nakit borç
* Aylık hakediş hesabı (süt geliri − hizmetler − borç, eksi bakiye devri) — en çok testle korunan kod
* Hakediş dökümü PDF

### Faz 4 — Ürün talepleri ve depo
* Yem, gübre/ilaç siparişleri, depo stoğu
* Hizmet dönemleri (hangi hizmet hangi tarihlerde alınabilir)
* Çalışanın çiftçi adına işlemlerinin kaydı

### Faz 5 — Rezervasyonlar
* Su: başvuru → çalışan yerleştirmesi, havuz ve bölge kuralları
* Makine: talep → onay → gün/saat seçimi
* Gerçek SMS entegrasyonu

### Faz 6 — Mobil offline, bildirimler, raporlar
* Offline süt girişi ve eşitleme, push bildirimleri, kooperatif raporları

### Faz 7 — Yayına alma
* VPS kurulumu, Caddy, yedekleme, gerçek verilerin aktarılması
* **Yayın güvenliği (Faz 1 incelemesinden):** proxy arkasında `ForwardedHeaders` (rate limit gerçek IP'ye göre çalışsın); production CORS yapılandırması, HSTS ve güvenlik başlıkları; web build'inde `VITE_API_BASE_URL` zorunlu.
  * **Gerçek IP testi (Faz 1 tekrar incelemesi, Y2):** Caddy arkasında `ForwardedHeaders` yokken tüm istekler proxy'nin IP'siyle gelir. Bu durumda IP başına hız sınırı herkesin paylaştığı tek kovaya döner (biri doldurursa kimse giriş yapamaz) ve "TC + IP" hesap kilidi IP ayrımını kaybeder. Yayından önce **gerçek kurulumda** (Caddy + API) test edilmeli: farklı istemcilerin farklı IP olarak görüldüğü, yalnızca Caddy'nin `X-Forwarded-For` başlığına güvenildiği (dışarıdan sahte başlık gönderilerek IP değiştirilemediği), kilit ve hız sınırlarının kişi başına çalıştığı doğrulanmalı. IP iki yerde okunuyor: `Infrastructure/Security/ClientIp.cs` (giriş kilidi) ve `Program.cs`'teki hız sınırlayıcı. İkisi birlikte düzeltilmeli (tercihen hız sınırlayıcı da `IClientIpResolver`'ı kullanmalı).
* **Yetkili roller için iki adımlı giriş:** Muhasebe, Yönetim Kurulu ve Admin girişinde PIN'e ek olarak SMS ile OTP şartı. (En geç yayından önce; uygun bir anda daha erken de yapılabilir. Hangi rollerde isteneceği izin/rol ayarına bağlanmalı, rol adına değil.)
* **Anahtar güvenliği:** Data Protection anahtarlarını sertifikayla (şifreli `.pfx`) koruma; yayından önce oluşmuş şifresiz anahtarlar için bir kez **anahtar rotasyonu** (TC'leri yeni anahtarla yeniden şifreleme, eski anahtarı iptal); `NationalId:HashKey` değişirse tüm arama özetlerinin yeniden hesaplanması. Anahtarların sunucu dışına yedeklenmesi.
