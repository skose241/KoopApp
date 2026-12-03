# Oturum Notları

Bu dosya, her sohbetin sonunda Claude tarafından güncellenir. Amaç, bir sonraki sohbette kaldığımız yerden devam edebilmektir.
En yeni oturum en üstte yer alır.

**Format:** Tarih → Yapılanlar → Alınan kararlar → Açık konular / Sıradaki adımlar

---

## ▶ Bir sonraki sohbette İLK İŞ

1. **reviewer-agent ile Faz 1 düzeltmelerinin tekrar kontrolü** (kullanıcı isteği). Dal: `faz-1-roller`, taslak PR **#2**. Kontrol edilecek commit: `bb19d21` (inceleme bulgularının düzeltilmesi). İlk incelemenin 7 önemli bulgusu (aşağıda "Faz 1 incelemesi") gerçekten kapandı mı, yeni sorun çıktı mı?
2. Reviewer temiz derse → PR #2'yi taslaktan çıkar, açıklamasını güncelle (bilinen riskler dahil), **birleştirme kararı kullanıcıda**.
3. Ardından ayrı PR: **kullanıcı yönetimi** (personel hesabı açma, rol atama, üye pasifleştirme). Kural: sunucu Admin rolüne mali izin eklenmesini reddetmeli.

**Hatırlatma — çalışma düzeni:** Kullanıcı kodu okur ve sorgular, değiştirmez; işi ajanlar yapar. Ajan bitirince build/testleri **kendim tekrar çalıştırırım**, sonra reviewer, sonra PR. Her faz ayrı dalda, PR ile `main`'e. Kullanıcıyla Türkçe ve sade.

**Ortam:** Docker Desktop açık olmalı. DB `localhost:5433`. Entegrasyon testleri için:
`KOOPAPP_TEST_DB="Host=localhost;Port=5433;Database=koopapp_test;Username=koopapp;Password=koopapp_dev"`

---

## 2026-12-03 — Oturum 1: Projeyi tanıma, Faz 0 ve Faz 1

### Yapılanlar

**Düzen ve belgeler**
- Proje dosyaları okundu. `oturum-notlari.md` ve `.gitignore` oluşturuldu (`.vscode/` ve `kooperatif-ornek.xlsx` repoya gitmez). `CLAUDE.md`'ye oturum notları kuralı eklendi.
- `.gitattributes`: tüm metin dosyaları LF (CRLF uyarıları zararsız, git düzeltiyor).
- Belgeler: `docs/yol-haritasi.md` (Faz 0–7), `docs/roller-ve-izinler.md` (rol/izin matrisi, onaylı), `docs/ornek-veri-analizi.md` (örnek Excel'in yapısı; kişisel veri yok).

**Faz 0 — Temel iskelet** (PR #1, `main`'e birleştirildi)
- Backend: .NET 10, kendi CQRS altyapısı (MediatR yok; `backend/src/KoopApp.Api/Common/Cqrs/`), Serilog, OpenAPI → `backend/openapi/koopapp.json`.
- Web: Vite + React + TypeScript + Ant Design (Türkçe), Orval ile üretilen kod `web/src/api/generated/` (elle düzenlenmez).
- Docker: PostgreSQL 17, host portu **5433** (5432 makinede başka bir PostgreSQL'de).
- CI: GitHub Actions (backend + web; OpenAPI ve üretilen kod güncel mi kontrolü; postgres service ile entegrasyon testleri).

**Faz 1 — Üyeler, roller, giriş** (dal `faz-1-roller`, taslak PR #2, CI yeşil; son commit `fa39937`)
- İzin tabanlı yetkilendirme: 6 rol, 38 izin (belgeyle birebir, testle korunuyor), `.RequirePermission(...)`; kodda rol adıyla kontrol yok.
- İşlem kaydı (audit): kim/kimin adına/ne zaman/eski-yeni değer; tablo DB trigger'ıyla değiştirilemez; kişisel alanlar yalnızca "değişti".
- Üye kaydı + Excel içe aktarma: TC şifreli (Data Protection) + HMAC arama özeti, API'de maskeli; iki adım (önizleme → uygula), hepsi-ya-da-hiçbiri, üye koduna göre tekrar yüklenebilir; zararlı dosya koruması.
- Giriş: TC + 6 haneli PIN; ilk giriş/PIN unuttum = TC + telefon → SMS OTP → PIN; JWT (15 dk) + refresh token (30 gün, rotation, çalınma tespiti, 90 gün mutlak ömür). Geliştirmede SMS backend konsoluna yazılır.
- Web: giriş/ilk giriş/PIN unuttum, izne göre menü, üyeler listesi, Excel içe aktarma (önizleme + onay), roller matrisi (salt okunur).
- Testler: backend **225** (30 domain + 121 birim + 74 gerçek PostgreSQL), web **104**.
- Örnek Excel önizlemesi: 15 eklenecek, 0 hata, 15 uyarı (sahte TC'ler kontrol hanesine uymuyor; geliştirmede uyarı, gerçek ortamda hata).

**Faz 1 incelemesi (reviewer-agent)** — kritik yok, 7 önemli bulgu; hepsi `bb19d21`'de düzeltildi:
1. Paralel PIN denemelerinde sayaç kaybı + 500 → atomik sayaçlar.
2. Kayıtlı TC'lerin anlaşılabilmesi (numaralandırma) → kayıtlı/kayıtsız TC için birebir aynı 401/429.
3. Admin'in Excel ile bakiye görmesi ve telefon değiştirip hesap ele geçirmesi → içe aktarma yalnızca Muhasebe; aktif hesabın telefonu Excel'le değişmez.
4. Başkasının OTP almasını engelleme → sınırlar (TC, telefon) çiftine göre.
5. Data Protection anahtarları şifresiz → sertifikayla koruma, production'da zorunlu.
6. Zip bomb Excel → açmadan önce boyut/satır kontrolü, eşzamanlılık sınırı.
7. Kullanıcı yönetimi eksik → ayrı PR olarak sonra (kullanıcı kararı).

### Alınan kararlar

**İş kuralları (`CLAUDE.md`'ye işlendi)**
- **Sulama:** tek seferlik sınır (örn. 4 saat, aralıksız) + aylık toplam sınır (örn. 15 saat/ay); birden fazla havuz, her birinin kapasitesi ve tahmini dolum süresi (güneş paneli, bulutlu havada 1-2 saat kayma); iki rezervasyon arası gün sınırı; bölge kısıtları; çiftçi **başvurur**, çalışan **yerleştirir**, sistem kural ihlalini uyarır, sonuç SMS. Tüm ayarları kooperatif girer.
- **Fiyat:** her kayıt kendi tarihindeki geçerli fiyatla hesaplanır; fiyatlar üzerine yazılmaz.
- **Nakit borç:** iki adımlı — muhasebe onaylar, kasiyer kasadan öder.
- **Market açıklaması:** sonraki ay temizlenir, tutar kalır.
- **Hakediş formülü** örnek Excel'deki `Ay_Sonu_Mahsuplasma` sayfasıyla aynı; Faz 3'te kabul testi olacak. Açılış bakiyesi dönemi (`AsOfPeriod`) = bakiyenin düşüleceği ilk hakediş ayı.

**Teknoloji paketi (`CLAUDE.md`'de her değişikliğin sebebiyle)**
- MediatR yok; .NET 10 LTS; OpenAPI + Orval; PdfPig/QuestPDF; expo-sqlite; Caddy; günlük `pg_dump` yedeği; Hangfire PostgreSQL üzerinde (Redis yok).
- Temel teknik kurallar: para `decimal`/`numeric`, fiyat geçmişi, TC şifreli (KVKK), offline eşitlemede çift kayıt önleme.

**Roller ve izinler (`docs/roller-ve-izinler.md`)**
- Yetki hep izinle; rol = izin paketi; bir kişi birden fazla role sahip olabilir.
- Roller: Çiftçi, Çalışan (tek rol, görev ayrımı yok), Kasiyer (yeni), Muhasebe, Yönetim Kurulu, Admin.
- Süt kaydı: çalışan aynı gün düzeltir, sonrasında yalnızca muhasebe.
- Hakediş: muhasebe hazırlar, **kurul onaylar**, ay kilitlenir; sonraki düzeltme yeni aya düzeltme kaydı.
- **Admin mali veriye erişemez** (dolaylı yollar dahil); Excel içe aktarma yalnızca Muhasebe.
- Çıkar çatışması kuralı **yok** (tek kişinin yürüttüğü işler var); denetim audit ile.
- Audit'te ad/telefon gibi kişisel alanlar için yalnızca "değişti" (KVKK silme hakkı).

**Giriş (`CLAUDE.md` "Kimlik Doğrulama")**
- Giriş tanımlayıcısı **TC** (personel dahil; TC kullanıcı hesabında tutulur).
- Telefon tekil: bir ailede tek çiftçi hesabı var.
- **Şifre = 6 haneli rakam (PIN)**, herkes için. Kolay PIN'ler reddedilir (aynı haneler, ardışık/tekrar desenleri, 19xx/20xx ile başlayan, kişinin TC/telefon parçası). 5 yanlışta 15 dk kilit; 3 ardışık kilitte PIN geçersiz → OTP ile yeni PIN.

**Çalışma**
- Öncelik **önce web paneli**, mobil sonra.
- Gerçek kişisel veri içeren dosyalar repoya girmez; testler kendi sahte verisini üretir. PIN/şifre gibi değerler notlara ve repoya yazılmaz.

### Açık konular / Sıradaki adımlar

**Hemen (yukarıdaki "İLK İŞ")**: reviewer tekrar kontrolü → PR #2 → kullanıcı yönetimi PR'ı → Faz 2 (süt ve fiyatlar).

**İleride yapılacak (kullanıcı isteği)**
- Muhasebe, Yönetim Kurulu ve Admin için girişte **PIN + SMS (OTP)** (iki adımlı doğrulama). Hangi rollerde isteneceği ayarlanabilir olmalı (rol adına bağlı değil). En geç yayından önce.

**Yayından önce (Faz 7, `docs/yol-haritasi.md`)**
- Data Protection anahtarlarını sertifikayla koruma + tek seferlik anahtar rotasyonu (TC'leri yeniden şifreleme); anahtarların sunucu dışına yedeği. `NationalId:HashKey`, `Jwt:SigningKey` ortam değişkeninden.
- **Y2 — gerçek IP testi (son aşamada, gerçek Caddy kurulumunda):** proxy arkasında tüm istekler tek IP görünür → IP hız sınırı herkese ortak olur, "TC + IP" kilidi işlevini kaybeder. Farklı istemcilerin farklı IP göründüğü ve sahte `X-Forwarded-For` ile IP değiştirilemediği test edilecek. Ayrıntı: `docs/yol-haritasi.md` Faz 7.
- Proxy arkasında `ForwardedHeaders`; production CORS, HSTS, güvenlik başlıkları; web build'inde `VITE_API_BASE_URL` (verilmezse build bilerek hata verir).
- Production şu an **bilerek açılmıyor** (gerçek SMS gönderici yok — Faz 5).

**Sonraya kalan teknik ayrıntılar**
- Eski OTP / refresh / `LoginThrottles` kayıtlarının periyodik temizliği (Hangfire).
- SMS kotası dolunca kullanıcı sessizce SMS almıyor (güvenlik gereği). Faz 5'te arayüze "kod gelmediyse bir süre sonra tekrar deneyin" notu eklenmeli.
- Gerçek SMS gönderimi arka planda olmalı (yanıt süresi farkı numaralandırmaya yol açmasın) — Faz 5.
- Mobilde ağ kesintisinde refresh tekrarına kısa tolerans — mobil fazında karar.
- Audit görüntüleme ekranında "Audit.View.All teknik kayıtları da kapsar" kuralı; alışveriş/borç görüntüleme izinleri Faz 3'te gerekirse ayrılır; nakit borcun onay→ödeme durum geçişleri Faz 3'te.
- Türkçe İ/ı araması veritabanı collation'ına bağlı.
- Excel'de tüm sütunları biçimlendirilmiş (dimension çok büyük görünen) meşru dosyalar reddedilebilir — gerçek kullanımda görülürse gevşetilir.
- Seed var olan rolün izinlerini güncellemez → izin kataloğu değişirse geliştirme DB'si sıfırlanır.

**Su için ertelenen sorular** (su rezervasyonu kodlanırken karar verilecek): Çiftçi başvururken tercih ettiği gün/saat aralığını belirtebilecek mi? Havuz takvimi kayınca etkilenen çiftçilere otomatik SMS gidecek mi?

**Geliştirme ortamı notları**
- Geliştirme admin'i: TC `10000000078`, telefon `05550000001` (sahte, yalnızca yerel). PIN repoya yazılmaz; bilinmiyorsa "PIN'imi unuttum" → OTP backend konsoluna düşer. Kilitlenirse: `docker exec koopapp-db psql -U koopapp -d koopapp -c 'DELETE FROM "LoginThrottles";'`.
- Docker DB portu compose'da `127.0.0.1`'e bağlandı; etkili olması için bir kez `cd docker && docker compose up -d` (veri volume'da kalır).
- Ajanlar (`.claude/agents/`): backend-agent, web-agent, mobile-agent, reviewer-agent (kod yazmaz). Web ajanı `.github/` ve `backend/`'e dokunamaz — CI değişikliklerini ben yaparım.
