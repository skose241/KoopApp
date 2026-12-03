# Oturum Notları

Bu dosya, her sohbetin sonunda Claude tarafından güncellenir. Amaç, bir sonraki sohbette kaldığımız yerden devam edebilmektir.
En yeni oturum en üstte yer alır.

**Format:** Tarih → Yapılanlar → Alınan kararlar → Açık konular / Sıradaki adımlar

---

## 2026-12-03 — Oturum 1: Projeyi tanıma ve düzen

### Yapılanlar
- Tüm proje dosyaları okundu: `CLAUDE.md` (proje tanımı, iş kuralları, roller, teknoloji paketi) ve `.claude/agents/` altındaki 4 ajan tanımı.
- `oturum-notlari.md` (bu dosya) oluşturuldu.
- `.gitignore` oluşturuldu; `.vscode/` klasörü artık GitHub'a gönderilmeyecek.
- `CLAUDE.md` dosyasına "oturum notları" kuralı eklendi: Claude her sohbet başında bu dosyayı okuyacak, sohbet kapanırken özet yazacak.

### Projenin şu anki durumu
- Henüz **hiç kod yok**. Repoda yalnızca dokümantasyon ve ajan tanımları var.
- Ajanlar: `backend-agent` (ASP.NET Core + EF Core + PostgreSQL), `web-agent` (React + Ant Design yönetim paneli), `mobile-agent` (React Native + Expo çiftçi/çalışan uygulaması), `reviewer-agent` (kod yazmaz; derler, test eder, tutarlılık kontrolü yapar). Hepsi `sonnet` modelinde çalışıyor.

### Alınan kararlar
- `.vscode/` kişisel editör ayarı sayıldı, repoya dahil edilmiyor.
- Oturum notları repoda tutuluyor (git ile takip ediliyor).
- **Su (sulama) kuralları netleşti ve `CLAUDE.md` dosyasına işlendi:**
  - Çiftçi başı aralıksız kullanım sınırı vardır (örn. 4 saat).
  - Birden fazla havuz var. Her birinin kapasitesi (örn. 10 saat) ve dolum süresi ayrı tanımlanır.
  - Dolum güneş paneliyle yapıldığından süre tahminidir, bulutlu havada 1-2 saat uzayabilir. Çalışan takvimi kaydırabilir.
  - Çiftçinin iki rezervasyonu arasında kooperatifin belirlediği kadar gün olmalı (örn. 10 gün / 2 hafta).
  - Bazı havuzlar/bölgeler aynı anda açılamaz (bölge kısıtları).
  - Çiftçi saat seçmez, **başvuru yapar**. Çalışan başvuruyu inceleyip uygun havuz ve zamana **elle yerleştirir**. Sistem kural ihlallerini uyarı olarak gösterir, sonuç SMS ile bildirilir.
  - Tüm bu ayarlar kooperatif tarafından sisteme girilir ve değiştirilebilir.
- **Teknoloji paketi revize edildi** (tüm öneriler kabul edildi, `CLAUDE.md` içinde her değişikliğin yanında sebebi yazılı):
  - MediatR çıkarıldı → kendi CQRS handler yapımız (lisans riski + gereksiz katman).
  - .NET 10 LTS, JWT + refresh token, Hangfire.PostgreSql (Redis gerek yok).
  - PDF: okuma PdfPig (sadece metin tabanlı), üretme QuestPDF. İçe aktarmada ana yol Excel.
  - OpenAPI + Orval: web/mobil tipleri, Zod şemaları ve TanStack Query hook'ları backend'den otomatik üretilecek.
  - Mobil: expo-sqlite (AsyncStorage değil), expo-notifications, react-native-gifted-charts. Web: Ant Design Charts.
  - Altyapı: Caddy (HTTPS), günlük `pg_dump` yedeği sunucu dışına.
  - Yeni "Temel Teknik Kurallar" bölümü: para için `decimal`, fiyat geçmişi üzerine yazılmaz, TC no şifreli (KVKK), offline eşitlemede çift kayıt önlenir.
  - Ajan tanımları (`.claude/agents/`) yeni pakete göre güncellendi.

- **Yol haritası kabul edildi** → `docs/yol-haritasi.md` (Faz 0–7). Öncelik **önce web paneli**, mobil sonra.
- Çalışma düzeni: kullanıcı kodu okur/sorgular, değişiklik yapmaz; işi ajanlar yapar. Her faz ayrı dalda geliştirilir, PR ile `main`'e birleştirilir.
- **Faz 0 tamamlandı** (dal `faz-0-iskelet`, PR açıldı — birleştirme kararı kullanıcıda):
  - Backend: .NET 10, kendi CQRS altyapısı (`backend/src/KoopApp.Api/Common/Cqrs/`), `GET /api/system/status`, OpenAPI → `backend/openapi/koopapp.json`, 7 test.
  - Web: Vite + React + Ant Design (Türkçe), Orval ile üretilen kod `web/src/api/generated/`, "Sistem Durumu" sayfası, 7 test.
  - Docker: PostgreSQL 17, **host portu 5433** (5432 makinede başka PostgreSQL tarafından kullanılıyor). Çalıştırmadan önce Docker Desktop açık olmalı.
  - CI (GitHub Actions): backend + web job'ları; OpenAPI ve üretilen kodun güncelliğini kontrol ediyor.
  - `.gitattributes` ile LF satır sonu (CRLF uyarıları kalktı).
  - reviewer-agent incelemesi: kritik bulgu yok; 3 önemli bulgu (hata mesajı sızıntısı, CI'ın yeni dosyaları görmemesi, hata yönetimi testleri) düzeltildi.
- Çalışma akışı oturdu: ajan işi yapar → ben build/testleri kendim tekrar çalıştırırım → reviewer-agent inceler → düzeltme → PR.

- Faz 0 PR'ı (#1) CI'dan geçti, kullanıcı tarafından `main`'e birleştirildi; `faz-0-iskelet` dalı silindi.
- **Faz 1 başladı** (dal `faz-1-roller`). **Rol ve izin modeli onaylandı** → `docs/roller-ve-izinler.md`:
  - Yetki kontrolü hep **izin** üzerinden; rol = izin paketi. Bir kişi birden fazla role sahip olabilir.
  - Yeni rol: **Kasiyer** (veresiye satış girer). Nakit borç iki adımlı: **muhasebe onaylar, kasiyer kasadan öder**.
  - Süt kaydı: çalışan aynı gün içinde düzeltir, sonrasında yalnızca muhasebe.
  - Hakediş: muhasebe hazırlar, **yönetim kurulu onaylar**, ay kilitlenir; sonraki düzeltmeler yeni aya düzeltme kaydı olarak girer.
  - **Admin mali veriye erişemez**, yalnızca teknik yönetim.
  - Çıkar çatışması kuralı **kaldırıldı** (bazı işleri tek kişi yürütüyor, onaylayacak ikinci kişi yok). Denetim, her değişikliğin audit kaydına düşmesiyle sağlanıyor.

### Açık konular / Sıradaki adımlar
- **Örnek Excel geldi:** `kooperatif-ornek.xlsx` (gitignore'da, kişisel veri içerebilir). Analizi `docs/ornek-veri-analizi.md` dosyasında: 7 sayfa, üye içe aktarma sütunları, hakediş formülü (Faz 3'te kabul testi olacak). Excel'e göre alınan kararlar:
  - Sulama: hem tek seferlik (örn. 4 saat) hem aylık toplam (örn. 15 saat/ay) sınır.
  - Nakit borç: muhasebe onaylar, kasiyer öder (rol belgesi ve izinler güncellendi).
  - Fiyat: her kayıt kendi tarihindeki geçerli fiyatla hesaplanır.
  - Çalışanlar tek "Çalışan" rolünde (görev ayrımı izinlere yansımaz).
  - Market ürün açıklaması: bir sonraki ay temizlenir, tutar kalır (Excel'deki nota göre — önceki açık soru kapandı).
- **İzin/rol altyapısı + audit tamamlandı** (commit `9d139c1`, taslak PR #2, CI yeşil): 6 rol, 38 izin (belgeyle birebir, testle korunuyor), `.RequirePermission(...)`, audit eski/yeni değer + "kimin adına", audit tablosu DB trigger'ı ile değiştirilemez. 49 test (18'i gerçek PostgreSQL ile). Entegrasyon testleri için `KOOPAPP_TEST_DB` ortam değişkeni gerekir (bkz. `backend/README.md`).
  - Not: seed, var olan rolün izinlerini güncellemez → katalog değişince geliştirme DB'si sıfırlanmalı (yapıldı).
  - Ertelenen ayrıntılar: audit görüntüleme ekranı yazılırken "Audit.View.All teknik kayıtları da kapsar" kuralı sorguda uygulanacak; alışveriş/borç görüntüleme izinleri Faz 3'te gerekirse ayrılacak; nakit borcun onay→ödeme durum geçişleri Faz 3'te.
- **Üye kaydı + Excel içe aktarma tamamlandı** (commit `c7897a7`, CI yeşil, 134 test). TC şifreli (Data Protection) + HMAC hash, API'de maskeli. İçe aktarma iki adımlı (önizleme → uygula), hepsi-ya-da-hiçbiri, üye koduna göre idempotent. Örnek Excel önizlemede: 15 eklenecek, 0 hata, 15 uyarı (TC kontrol hanesi; geliştirmede uyarı, gerçek ortamda hata). Repoda örnek dosyadan kişisel veri olmadığı tarandı.
  - `AsOfPeriod` (açılış bakiyesi dönemi) = bakiyenin düşüleceği ilk hakediş ayı (örnek Excel'de Kasım mahsuplaşması üye listesindeki devri kullanıyor → 2026-11).
  - **Yayından önce yapılacak:** Data Protection anahtarlarını sertifikayla şifreleme (`ProtectKeysWithCertificate`) + anahtar yedeği; `NationalId:HashKey` ortam değişkeninden.
  - Küçük açıklar (sonra): eşzamanlı iki içe aktarmada ikincisi 500 alır (kullanıcı dostu mesaj yok); Türkçe İ/ı araması collation'a bağlı.
- **Giriş kararları:** giriş tanımlayıcısı TC (personel dahil; TC kullanıcı seviyesine taşınıyor); telefon tekil kalıyor (ailede tek çiftçi hesabı); **şifre 6 haneli rakam (PIN)**, kolay PIN'ler reddedilir, 5 yanlışta 15 dk kilit, 3 ardışık kilitte PIN geçersiz → OTP ile yeni PIN. Anahtar koruma/rotasyon Faz 7'ye eklendi (`docs/yol-haritasi.md`). backend-agent giriş işini yapıyor.
- **Web ekranları tamamlandı** (commit `5b1fb27`, 95 web testi): giriş/aktivasyon/PIN unuttum, izne göre menü, üyeler, Excel içe aktarma (önizleme+onay), roller matrisi (salt okunur).
- **Faz 1 incelemesi (reviewer-agent):** kritik yok, 7 önemli bulgu. Kullanıcı kararları: (1) Excel içe aktarma **yalnızca Muhasebe**'de (Admin, bakiye tutarlarını görebiliyor ve telefon değiştirip hesap ele geçirebiliyordu); aktif hesabın telefonu Excel'le değiştirilemez; (2) audit'te ad/telefon gibi kişisel alanlar için yalnızca "değişti" yazılır (KVKK silme hakkı); (3) personel hesabı açma, rol atama, üye pasifleştirme **ayrı PR olarak hemen ardından**. Rol belgesi güncellendi. Teknik düzeltmeler (PIN sayacı yarışı, kullanıcı numaralandırma, OTP engelleme, zip bomb, anahtar koruma vb.) backend-agent'ta; ardından web düzeltmeleri, sonra yeniden inceleme.
- **İnceleme düzeltmeleri tamamlandı** (commit `bb19d21`, CI yeşil): backend 225 test, web 104 test. Kullanıcı isteğiyle **reviewer'ın tekrar kontrolü sonraya bırakıldı** — PR #2 taslaktan çıkmadan önce yapılacak.
  - Geliştirme admin'i: TC `10000000078` (yalnızca yerel deneme hesabı; PIN repoya yazılmaz — bilinmiyorsa "PIN'imi unuttum" ile sıfırlanır, OTP backend konsoluna düşer). Kilitlenirse: `docker exec koopapp-db psql -U koopapp -d koopapp -c 'DELETE FROM "LoginThrottles";'`.
  - Docker DB portu compose'da `127.0.0.1`'e bağlandı; etkili olması için `cd docker && docker compose up -d` (konteyner yeniden oluşur, veri volume'da kalır).
  - Web production build'i `VITE_API_BASE_URL` olmadan bilerek hata verir (CI'da yer tutucu adres var).
- **İleride yapılacak (kullanıcı isteği, uygun bir anda):** Muhasebe, Yönetim Kurulu ve Admin rolleri için girişte **PIN + SMS (OTP)** şartı (iki adımlı doğrulama). Neden: bu roller web panelinden mali verilere ve sistem yönetimine erişiyor; 6 haneli PIN tek başına zayıf kalıyor. Çiftçi/çalışan/kasiyer için yalnızca PIN devam eder. Yol haritasına da eklendi.
- **Giriş (kimlik doğrulama) tamamlandı** (198 backend testi). Uç noktalar `/api/auth/*`: aktivasyon (TC+telefon → OTP → PIN belirleme), giriş (TC+PIN), şifre sıfırlama, refresh (rotation + çalınma tespiti), logout. TC artık `Users` tablosunda (Member'dan taşındı). Bootstrap admin: geliştirmede sahte TC `10000000078` / tel `05550000001`, OTP konsola yazılır (adımlar `backend/README.md`'de).
  - Sonraya kalanlar: mobilde ağ kesintisinde refresh tekrarına kısa tolerans (mobil fazında karar); eski OTP/refresh kayıtlarının periyodik temizliği (Hangfire); gerçek SMS arka planda gönderilmeli (Faz 5); Caddy arkasında `ForwardedHeaders` (Faz 7); production şu an bilerek açılmıyor (gerçek SMS gönderici yok).
- Faz 1 kalan sıra: web'de giriş ekranı, üye listesi/içe aktarma ekranı, kullanıcı/rol yönetimi → reviewer-agent → PR #2 taslaktan çıkar.
- Veritabanı şemasının (varlıklar: Süt kaydı, Yem/Gübre/İlaç siparişi, Su rezervasyonu, Makine talebi, Alışveriş/Borç, Depo stoğu, Sözleşme/Fiyat geçmişi, Dönem tanımları) ilgili fazlarda tasarlanması.
- Su için ertelenen sorular (acil değil, su rezervasyonu kodlanırken kodun o anki durumuna göre karar verilecek): Çiftçi başvururken tercih ettiği gün/saat aralığını belirtebilecek mi? Havuz takvimi kayınca etkilenen çiftçilere otomatik SMS gidecek mi?
