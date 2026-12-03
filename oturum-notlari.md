# Oturum Notları

Bu dosya, her sohbetin sonunda Claude tarafından güncellenir. Amaç, bir sonraki sohbette kaldığımız yerden devam edebilmektir.
En yeni oturum en üstte yer alır.

**Format:** Tarih → Yapılanlar → Alınan kararlar → Açık konular / Sıradaki adımlar

---

## ▶ Bir sonraki sohbette İLK İŞ

0. **Kullanıcıya ayrıntılı anlatım (kullanıcının açık isteği):** Sohbet açılınca, aşağıdaki "Oturum 2" bölümündeki **"Kullanıcıya anlatılacaklar"** kısmını esas alarak, kullanıcı yönetimi işinin başından reviewer turunun sonuna kadar yapılan her şeyi **ayrıntılı ve sade Türkçe** anlat: ne yapıldı, hangi kararlar alındı, neden, reviewer ne buldu. Özellikle web ajanı çalışırken ve sonrasında (kullanıcı "plana bağlı kalarak kendin cevapla" dedikten sonra) yapılanları atlamadan anlat.
1. **Reviewer bulgularına karar** (dal `faz-1-kullanici-yonetimi`, henüz PR yok). Bulgu 1 **kullanıcı kararı** ister (aşağıda seçenekler). Bulgu 2 PR öncesi düzeltilmeli (reviewer önerisi). Bulgu 3–7 küçük: bu PR'da mı sonra mı, kullanıcıya sor.
2. Düzeltmeler → testleri kendim çalıştır → kısa reviewer turu → **PR aç** (kullanıcı PR'ı bu sohbete bıraktı). Birleştirme kararı kullanıcıda.
3. Sonra Faz 2 (süt ve fiyatlar) — `docs/yol-haritasi.md`.

**Hatırlatma — çalışma düzeni:** Kullanıcı kodu okur ve sorgular, değiştirmez; işi ajanlar yapar. Ajan bitirince build/testleri **kendim tekrar çalıştırırım**, sonra reviewer, sonra PR. Her faz ayrı dalda, PR ile `main`'e. Kullanıcıyla Türkçe ve sade.

**Ortam:** Docker Desktop açık olmalı. DB `localhost:5433`. Entegrasyon testleri için:
`KOOPAPP_TEST_DB="Host=localhost;Port=5433;Database=koopapp_test;Username=koopapp;Password=koopapp_dev"`

---

## 2026-12-03 — Oturum 2: Faz 1 tekrar incelemesi, PR #2 birleşti, kullanıcı yönetimi

### Yapılanlar

**A) Faz 1 tekrar incelemesi ve PR #2 (`faz-1-roller`) — birleşti**
- Docker açıldı; `docker compose up -d` ile DB yeniden başlatıldı (port 5433 artık yalnızca `127.0.0.1`'e açık). İlk denemede port bir süre meşgul kaldı, ikinci denemede açıldı.
- Reviewer tekrar incelemesi: ilk incelemenin 1, 2, 3, 5 numaralı bulguları kapandı; 4 (telefon başına OTP sınırı) ve 6 (Excel) kısmen; yeni Y1 (TC'yi bilen herkes uzaktan kilitleyip PIN'i geçersiz kılabiliyor) ve Y2 (Caddy arkasında IP sınırı ortak kova) bulguları çıktı.
- Web testleri bu makinede sürekli düşüyordu (3 test, ilk render zaman aşımı) → web ajanı düzeltti (`asyncUtilTimeout`, lazy sayfa ön yüklemesi, test zaman sınırları).
- **Kullanıcı kararlarıyla düzeltmeler** (commit `f992101`, `dd17d07`, `1b43ac0`):
  - **Kilit TC + IP:** (TC, IP) çifti 5 yanlışta 15 dk; TC başına IP'den bağımsız geniş sınır 1 saatte 30 yanlış → 1 saat kilit; "3 ardışık kilitte PIN geçersiz" yalnızca geniş sınıra bağlı (tek IP tetikleyemez). Kilit kararı zaman damgasından değil atomik sayaçtan. IP okuma tek yerde (`ClientIp.cs`), IP hash'li saklanır.
  - **OTP telefon kotası** yalnızca gerçekten giden SMS'leri sayar; kota dolunca yanıt aynı, SMS sessizce gitmez.
  - **Excel:** satırlar ClosedXML'den önce akış olarak sayılır; açılmış boyut 20 MB; sayfa yolu workbook ilişkilerinden çözülür; `xl/externalLinks/` önbelleği sayılmaz.
  - `CLAUDE.md` Kimlik Doğrulama bölümü yeni kilit kurallarıyla güncellendi.
- Reviewer 3 tur daha baktı; kritik/önemli bulgu kalmadı. PR #2 açıklaması yeniden yazıldı (kapsam, düzeltmeler, bilinen riskler), taslaktan çıkarıldı, **kullanıcı birleştirdi** (2026-12-03).
- Kullanıcı geliştirme admin'iyle giriş yapıp sistemi görüntüledi (PIN "PIN'imi unuttum" ile yeniden belirlendi; PIN hiçbir yere yazılmadı).

**B) Kullanıcı yönetimi (dal `faz-1-kullanici-yonetimi`, PR henüz yok)**
- Commit'ler: `277bcdd` (rol belgesi), `7b2ff58` (backend), `520e9a5` (dar arama ucu), `1e042d0` (web). Hepsi GitHub'a gönderildi.
- Testler (kendim çalıştırdım): backend **360/360** (30 domain + 159 birim + 171 entegrasyon), web **149/149** (3 ardışık çalıştırma), tsc + lint temiz, OpenAPI/Orval güncel.

### Kullanıcıya anlatılacaklar (sonraki sohbetin başında ayrıntılı anlat)

1. **Kararlar ve belge** (`docs/roller-ve-izinler.md`, ilke 9 ve 10 yeni):
   - **Mali rol** = başkalarının mali verisini gören/değiştiren izin içeren rol (izin içeriğine bakılır, ada değil). Bugün: Çalışan, Kasiyer, Muhasebe, Yönetim Kurulu. Çiftçi mali değil (yalnızca kendi kaydı) → Admin aynı zamanda çiftçi olabilir.
   - Mali rolü **Admin önerir, Yönetim Kurulu onaylar**. Admin rolü + mali rol aynı kişide birleşemez (öneri ve onay anında kontrol). Mali rol kaldırma onay beklemez. Kullanıcı Çalışan'ın da kurul onayına bağlı olmasını onayladı.
   - **Telefon değişikliği** ayrı izin (Çalışan, Muhasebe; Admin'de yok). Aktif hesapta: yeni telefona SMS kodu, eski telefona "numaranız değiştirildi" SMS'i, 72 saat "PIN'imi unuttum" kapalı (mevcut PIN çalışır). Aktive edilmemiş hesapta hemen geçerli. Neden: değişikliği yapan personel numarayı kendi telefonuyla değiştirip hesabı ele geçirmesin.
   - Rol izinlerinin panelden düzenlenmesi **yok** (sonraya).
   - Üye olmayan personelin telefonu için **dar arama ucu** (kullanıcı kararı): telefon yetkisi olan kişiyi ad + maskeli TC ile arar, rol/telefon görmez, boş aramada sonuç yok, en fazla 20.
2. **Backend ne yapıyor:** personel hesabı açma (aktive edilmemiş; kişi ilk girişte kendi PIN'ini belirler); rol atama/öneri/onay/ret/geri çekme (`RoleAssignmentProposals` tablosu, kalıcı tarihçe); son aktif Admin korunur (advisory lock); pasifleştirme/aktifleştirme (Yönetim Kurulu + Admin; pasif kişi hiçbir şey yapamaz, refresh token'lar iptal); izinler her istekte DB'den okunur → rol değişikliği anında etkili; `Users.PhoneNumber` tekil; Admin'e mali izin eklenirse uygulama açılmaz; belge ↔ katalog testi artık belgeyi doğrudan okuyor. Migration `20261203195648_UserManagement` (geliştirme DB'sinde telefon çakışması yok, kontrol edildi).
   - Ajanın kendi verdiği kararlar: aktifleştirme pasifleştirme izniyle; telefon değişikliğinde açık oturumlar kapanmaz ama kullanılmamış SMS kodları iptal; personel ekranlarında hatalar açıkça gösterilir (giriş ekranındaki gizlilik gerekmez); pasif kişiler arama sonucunda soluk görünür.
3. **Web ekranları:** *Kullanıcılar* (Admin: liste, personel aç, rol ekle/kaldır; mali rol seçilince "Yönetim Kurulu onayından sonra geçerli olur" uyarısı; Admin↔mali çakışmasında seçenek devre dışı; pasifleştir/aktifleştir), *Rol önerileri* (Kurul onay/ret, geçmiş sekmesi, menüde bekleyen rozeti; Admin salt okunur), *Telefon değiştir* (Çalışan/Muhasebe: kişi ara → yeni numaraya kod → doğrula; aktif hesapta 72 saat uyarısı; Admin göremez; üye listesinden kısayol).
4. **Kullanıcının "plana bağlı kalarak kendin cevapla" talimatından sonra:** web ajanı hiç soru sormadı (benim karar vermem gerekmedi). Testleri 3 kez çalıştırıp commit'ledim (`1e042d0`), dalın tamamını reviewer'a verdim. PR açılmadı (kullanıcı isteği).

### Reviewer bulguları — kullanıcı yönetimi (henüz düzeltilmedi)

Testler reviewer'da da: backend 360/360, web 149/149, tsc/lint temiz, üretilen kod güncel, migration gerçek DB'de Up/Down/tekrar denendi. **Kritik bulgu yok.** Hüküm: **"PR açılmadan önce Bulgu 1 ve 2 ele alınmalı."**

- **Bulgu 1 — ÖNEMLİ (kullanıcı kararı gerekli):** Admin kendi kontrol ettiği personel hesabıyla mali role girebilir. Yol: Admin personel hesabı açar, telefon olarak kendi ikinci hattını yazar → hesaba mali rol önerir → Kurul ekranda yalnızca ad/maskeli TC/öneren'i görüp onaylar → Admin hesabı kendi telefonundaki kodla aktive eder, mali veriye ulaşır. Admin↔mali kuralı bunu yakalamaz (ayrı kimlik). Hesap **açılırken** yazılan telefon, ilke 10'un açık kalan kapısı. Reviewer'ın seçenekleri:
  - (a) Onay ekranında "hesap henüz aktive edilmemiş / Admin tarafından açıldı" uyarısı (öneri satırına `AccountActivated`, `CreatedBy`).
  - (b) Personel hesabının telefonu Çalışan/Muhasebe tarafından teyit edilsin ya da onay ekranında maskeli telefon gösterilsin, Kurul kişiyle teyit etsin.
  - (c) Aktive edilmemiş hesaba mali rol önerisi reddedilsin (tek başına yetmez: Admin önce aktive edip sonra önerebilir) → (a)/(b) ile birlikte.
  - Karar ne olursa ilke 9 veya 10'a bir cümle eklenmeli.
- **Bulgu 2 — ÖNEMLİ (gelecekte tehlikeli, PR öncesi düzeltilmeli):** `Users.Roles.ApproveFinancial` (ve `Members.Phone.Change`) "ayrıcalıklı" sayılmıyor. Bugün istismar yok (yalnızca Kurul'da). Ama ileride yalnızca bu izni taşıyan bir rol "mali olmayan" sayılır → Admin kendine atayıp kendi önerisini onaylar. Öneri: bu izinleri taşıyan rol de Admin ile birleşemesin (`RoleClassification` / `AdminFinancialGuard`) + test.
- **Bulgu 3 — küçük:** Belge ↔ katalog testi izin düzeyindeki "mali" işaretini belgeden okumuyor; beklenen liste testin içinde elle duruyor (matris işaretleri ise gerçekten belgeden okunuyor, sağlam). Öneri: belgeye mali izin listesi eklenip test onu okusun.
- **Bulgu 4 — küçük:** Admin üye listesinden (`GET /api/members`, tam görünüm) üyelerin telefonunu görüyor. Belgeyle çelişmiyor (Admin'de "Üye bilgilerini görüntüleme" var), ama `UserListItem`'daki "telefon hiç gösterilmez" niyetiyle tutarsız. Karar: kabul mü, Admin'den telefon alanı gizlensin mi?
- **Bulgu 5 — küçük:** `sms_unavailable` hata kodu `ApiErrorCodes` sabiti değil, düz metin (`UserOperations.cs`, web `userErrors.ts`).
- **Bulgu 6 — küçük:** Telefon ekranı `holdHours = 0` olursa "0 saat" yazar (`PhoneChangePage.tsx`); `holdHours > 0` koşulu.
- **Bulgu 7 — küçük:** Migration'daki tekil telefon indeksi, gerçek veride aynı telefonu taşıyan iki kullanıcı varsa düşer → üretime geçmeden kontrol sorgusu. Açılış denetimi "Admin + mali rol aynı kişide" durumunu kullanıcı düzeyinde denetlemiyor (eklenebilir).
- **Reviewer notu (ileride):** Üye ekleme/düzenleme ucu henüz yok; yazılırken aktive edilmemiş hesabın telefonunu Admin'in değiştirememesi (ilke 10) gözetilmeli. Kabul edilen risk: Çalışan/Muhasebe Admin ve Kurul dahil herkesin telefonunu değiştirebilir; savunma 72 saat + eski telefona SMS.
- Web ajanının backend notları (bilgi): OpenAPI'de hata yanıtları `void` tipli; `accountStatus` şemada nullable.

### Alınan kararlar (Oturum 2)
- Kilit TC + IP; OTP telefon kotası yalnızca gerçek SMS (CLAUDE.md'de).
- Y2 (proxy arkasında gerçek IP) Faz 7'de gerçek kurulumda test edilecek (`docs/yol-haritasi.md`).
- Mali rol ataması: Admin önerir + Kurul onaylar; Çalışan da mali rol; Admin↔mali birleşemez.
- Telefon değişikliği: ayrı izin, Admin'de yok, 72 saat bekleme + eski telefona SMS; dar kişi arama ucu.
- Rol izinlerini panelden düzenleme şimdilik yok.
- PR'lar faz başına; birleştirme kararı kullanıcıda. Kullanıcı yönetimi PR'ı sonraki sohbete bırakıldı.

### Açık konular / Sıradaki adımlar
- Yukarıdaki "İLK İŞ": anlatım → Bulgu 1 kararı → Bulgu 2 (+ küçükler) düzeltme → reviewer → PR.
- Faz 5: SMS kotası dolunca arayüzde "kod gelmediyse bir süre sonra tekrar deneyin" notu.
- Faz 7: Y2 gerçek IP testi; IP iki yerde okunuyor (`ClientIp.cs` + `Program.cs` hız sınırlayıcı), birlikte düzeltilecek.
- Kilit/OTP sayaç tablolarının periyodik temizliği (Hangfire).
- Başka bir projeye ait `koopnet-pgadmin` konteyneri Docker'da sürekli yeniden başlıyor (KoopApp'i etkilemiyor).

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
