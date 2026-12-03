# Tarım Kooperatifi Projesi

> **Oturum notları kuralı (Claude için):**
> * Her sohbetin başında `oturum-notlari.md` dosyasını oku ve kaldığımız yeri oradan hatırla.
> * Kullanıcı sohbeti kapatacağını söylediğinde ("kapatıyorum", "bitirelim", "özet al" vb.), o oturumun özetini `oturum-notlari.md` dosyasının **en üstüne** (önceki oturumların üstüne) ekle.
> * Özet Türkçe ve kullanıcının okuyabileceği sadelikte olmalı; başlıklar: Yapılanlar, Alınan kararlar, Açık konular / Sıradaki adımlar.

## Kavramlar
* süt
* yem
* gübre/ilaç
* su
* hizmet
* alışveriş
* borç
* dağıtım

---

## Kooperatifin İşleyişi
Bu proje köydeki tarım kooperatifi için düşünülmüştür. Kooperatifin işleyişi şu şekildedir:

* Her gün sabah-akşam olmak üzere minibüslerle köylülerden sütü toplar ve sözleşmeli olduğu süt firmasının tırlarına yükleyerek satışa gönderir.
* Süt miktarı elektronik ölçüm cihazı üzerinden yapılır ve kayıt deftere tutulur. *(Projenin ilerleyen süreçlerinde bu kaydın cihazdan doğrudan sisteme yüklenebilmesi planlanmaktadır.)*
* Çiftçilerin isteğine göre her ay sözleşmeli olduğu yem firmasından yem satışı yapar. Dağıtım yapacak olan tırlardan yemi, köylüye kooperatif çalışanları dağıtır.
* Tarımda kullanılması amacıyla gübre/ilaç satışı yapar.
* Tarım için sulama sistemini de kooperatif üstlenmektedir. Su hizmeti saatlik olarak verilmektedir ve kooperatif tarafından bir üst sınır vardır.
  * **Çiftçi başı sınır (iki katmanlı):** (1) Tek seferlik sınır: bir seferde kullanılabilecek en fazla saat (örn. 4 saat), aralıksız kullanılır. (2) Aylık toplam sınır: bir çiftçinin ay içindeki toplam sulama saati (örn. 15 saat/ay).
  * **Birden fazla havuz vardır.** Her havuzun kendi kapasitesi (örn. 10 saatte boşalır) ve dolum süresi vardır. Kapasite dolunca, örneğin 2 çiftçiden sonra, ara verilir ve havuz doldurulur.
  * **Dolum süresi tahminidir:** Havuzlar güneş paneliyle doldurulur. Bulutlu havalarda dolum 1-2 saat uzayabilir. Bu yüzden sistem dolum süresini kesin değil, tahmini bir değer olarak tutar ve çalışan gerçekleşen duruma göre takvimi kaydırabilir.
  * **Rezervasyon aralığı:** Bir çiftçi, iki rezervasyonu arasında kooperatifin belirlediği kadar gün olacak şekilde başvurabilir (örn. 10 gün / 2 hafta).
  * **Bölge kısıtları:** Bazı havuzlar/bölgeler aynı anda açılamaz. Hangi bölgelerin birlikte açılabileceği kooperatif tarafından tanımlanır.
  * **Akış başvuru + yerleştirme şeklindedir:** Çiftçi kendisi saat seçmez, başvuru yapar. Kooperatif çalışanı başvuruyu inceler ve çiftçiyi uygun havuz ve zaman aralığına yerleştirir. Sonuç (onay/red, atanan gün-saat) SMS ile bildirilir. Sistem, çalışana kuralları ihlal eden yerleştirmeleri uyarı olarak göstermelidir.
  * Bu çalışma düzenini (çiftçi başı sınır, havuz kapasiteleri, tahmini dolum süreleri, rezervasyon aralığı, bölge kısıtları) **kooperatif sisteme kendisi girer** ve değiştirebilir. Sabit kodlanmamalıdır.
* Tarım için ayrıca kendi makinaları vardır ve çiftçinin kullanımı için hazırda beklemektedir. Talep+onay usulü çalışır.
* Aynı zamanda kooperatife bağlı bir alışveriş merkezi vardır ve burada; aldığı malzemeler için sözleşmeli olduğu firmalar, malzemeyi kendisi indirir.
* Alışveriş merkezinde veresiye ve borç olarak nakit yardımı seçeneği de mevcuttur. Bu yardımlar, çiftçinin ileriki ayından kesilir. Eksi bakiye de gene ileriki döneme aktarılır. Nakit borç iki adımlıdır: muhasebe onaylar, kasiyer kasadan öder.
* Kooperatife bağlı depo bulunmaktadır. Burada fazladan yem/gübre vs tutulmakta ve çiftçinin talebi sonrası kişiye özel satışı yapılmaktadır.
* Kooperatif vereceği her hizmetin hangi dönemlerde alınabileceğini kendisi belirlemektedir.
* Her ay sonunda çiftçi; satmış olduğu sütten gelen kazancından kooperatiften aldığı hizmet bedelinin düşmesi ile kalan kadar para alır.

---

## Projedeki Amaç
Bu projedeki amaç şu şekildedir:

* Çiftçi, satmış olduğu süt miktarını ve kazancını günlük/aylık periyotlarda görebilmelidir.
* Ayrıca her ay almayı planladığı yem miktarını sisteme kendisi girebilmelidir.
* Çiftçi, tarım dönemlerinde gübre/ilaç için sistem üzerinden sipariş verebilmelidir. Bu sipariş, köy deposunda kendisine elden teslim edilecektir.
* Sulama zamanlarında rezervasyon talebini, sınırlar çerçevesinde ve boş olan vakitlere göre online şekilde yapabilmelidir. Onaylanma süreci ie kooperatif çalışanları ilgilenir.
* Makine kullanımı için talep oluşturabilmeli ve kabul görürse o hizmetten yararlanabileceği gün ve saati seçmelidir.
* Alışveriş merkezindeki aylık işlemlerini görebilmelidir. *(sadece tutar bilgisi sabit kalmalı, diğer ay ürün açıklaması kaybolmalıdır-depolama şişkinliği problemi)*
* Ayrıca kooperatif deposundaki malzeme stoku sistem üzerinden görüntülenebilmeli hem çiftçiye hem de kooperatife tetikte beklemesi için kullanılmalıdır.

---

## Projenin İşleyişi
* Kooperatif tarafına web sitesi, çiftçi tarafına ise mobil uygulama düşünülmektedir. Çalışanlar da mobil üzerinden işlem yapabilmelidir.
* Çiftçi, aldığı/verdiği her hizmetin bedelini görebilmeli ve hem fiyat dalgalanmalarını inceleyebilmeli (zamana bağlı fiyat grafiği) hem de geleceğe yönelik hesaplama yapabilmelidir. Projenin çiftçi tarafındaki asıl amacı budur.
* Kooperatif tarafında ise sözleşme bilgileri, üye işlemleri, çalışanlar, geçmiş ve geleceğe yönelik raporların vs listelenmesi ve vereceği hizmet bedelinin hesaplanmasında yardımcı olunması amaçlanmaktadır.
* Çalışanlar, çiftçilerin talepleri doğrultusunda onlar adına yem/su/gübre talebinde bulunabilmelidirler. Bu işlemler kayıt altına alınıp kimin yaptığı görüntülenebilmelidir.
* Dağıtım firmalarının sözleşme ve fiyat bilgileri sisteme giriş yapılmalı ve fiyat kaydı tutulmalıdır.
* Her bir çiftçi, kendine özel tanımlanacağı hesap üzerinden sistemi kullanabilmelidir. Bu hesap, mevcuttaki kayıtlardan çekilip tek seferlik şifre sonrası kendi şifrelerini oluşturarak kullanılmalıdır.
* İşin kooperatif tarafında excel, pdf vs okunabilmesinin yolu açılmalıdır. Bu sayede geçmiş veriler sisteme yüklenebilmeli ve hesap oluşturulmasında kolaylık sağlanmalıdır.
* SMS üzerinden bildirim yollanabilmelidir. Yapılan rezervasyonların onay-reddi buradan gönderilmelidir. Günlük süt miktarı veya fiyat değişimleri uygulama üzerinden yollanacak bildirimle yeterli olacaktır.

---

## Projedeki Roller
* Kooperatif yönetim kurulu
* Muhasebe girdisini yapacak kişi (sözleşme ve fiyat verileri)
* Çiftçi
* Çalışan (hizmet taleplerini onaylayan/günlük süt verisini giren) (çiftçi adına işlem yapma yetkisi olan)
* Admin (sistemde yaşanan bir arızada erişimi olup düzeltme yapabilecek kişi — yalnızca teknik; mali veriye erişimi yoktur)
* Kasiyer (alışveriş merkezinde veresiye satışları giren kişi) *(2026-12-03'te eklendi)*

> **Not:** Rol tanımı izin tabanlı da olmalıdır. Rollerin ayrıntılı izin matrisi ve kuralları: [`docs/roller-ve-izinler.md`](docs/roller-ve-izinler.md). Yetkiyle ilgili kod bu belgeye göre yazılır.

---

## Verilen Hizmetlerdeki Tanımlamalar
* **Yem** => çuval adedi
* **Gübre** => çuval adedi
* **İlaç** => adet üzerinden
* **Su** => sulama saati
* **Borç** => tutar
* **Makina** => kira saati
* **Alınan süt** => kg

---

## Teknoloji Paketi

> **Revizyon (2026-12-03):** Teknoloji paketi gözden geçirildi. Değişen ya da eklenen her madde **(Değişti)** veya **(Yeni)** olarak işaretlenmiş ve sebebi yanına yazılmıştır. İşaretsiz maddeler ilk karardan aynen devam etmektedir.

### Backend
* ASP.NET Core Web API — **.NET 10 (LTS)** *(Değişti — sürüm netleştirildi)*
  * **Neden:** LTS (uzun süreli destek) sürümü yıllarca güvenlik güncellemesi alır. Kooperatif gibi sık güncelleme yapılmayacak bir sistem için en güvenli seçimdir.
* EF Core (ORM)
* ~~MediatR~~ → **Kendi CQRS handler yapımız** *(Değişti)*
  * Her işlem kendi klasöründe (dikey dilim / vertical slice) komut ve sorgu olarak ayrı handler sınıflarıyla yazılır. CQRS düzeni korunur.
  * **Neden:** MediatR 2025'te ticari lisansa geçti. Küçük kurumlar için ücretsiz sürümü olsa da lisans koşulları ileride değişebilir. Ayrıca bu ölçekteki bir projede MediatR'ın getirdiği ek katman gereksizdir. Aynı düzen Scrutor + FluentValidation ile lisans riski olmadan kurulabilir.
* FluentValidation (giriş doğrulama)
* Scrutor (dependency injection decorator/assembly scanning — handler'ların otomatik kaydı ve doğrulama/loglama decorator'ları da bununla yapılır)
* ASP.NET Core Identity (kimlik doğrulama altyapısı — TC no + telefon + OTP akışının üzerine oturacak)
* **JWT + refresh token** *(Yeni)*
  * **Neden:** Mobil uygulama çerez (cookie) tabanlı oturumla iyi çalışmaz. Çiftçinin her seferinde şifre girmemesi için kısa ömürlü erişim token'ı ve uzun ömürlü yenileme token'ı gerekir.
* Hangfire (arka plan işleri — Excel/PDF import, raporlar, ağır hesaplamalar) — **Hangfire.PostgreSql ile** *(Değişti — depolama netleştirildi)*
  * **Neden:** Hangfire işlerini mevcut PostgreSQL üzerinde tutabilir. Bu sayede ayrıca Redis kurmaya gerek kalmaz.
* Serilog (loglama)
* ClosedXML (Excel okuma/yazma) — **verilerin içe aktarılmasında ana yol Excel'dir**
* **PdfPig** (PDF okuma) *(Yeni)*
  * **Neden:** ClosedXML yalnızca Excel ile çalışır, PDF okuyamaz. PdfPig ücretsiz (Apache lisansı) bir kütüphanedir. Yalnızca **metin tabanlı** PDF'ler desteklenir. Taranmış (fotoğraf) PDF'ler için OCR gerekir ve sonuç güvenilir olmadığından kapsam dışıdır.
* **QuestPDF** (PDF rapor üretme) *(Yeni)*
  * **Neden:** Aylık hakediş dökümü ve kooperatif raporlarının PDF olarak üretilmesi gerekir; PDF okumak ile üretmek ayrı işlerdir. QuestPDF küçük kurumlar için ücretsizdir ve kodla rahat şablon hazırlanır.
* **OpenAPI tanımı (Microsoft.AspNetCore.OpenApi)** *(Yeni)*
  * **Neden:** Web ve mobilin kullanacağı tipler ve Zod şemaları bu tanımdan otomatik üretilir (bkz. Orval). API sözleşmesinin tek kaynağı backend olur.
* xUnit (test; Testcontainers ileriye bırakıldı)
  * **Not:** EF Core InMemory sağlayıcısı test için **kullanılmaz** — PostgreSQL'den farklı davrandığı için yanıltıcı sonuç verir. Hakediş gibi kritik hesaplar veritabanından bağımsız saf sınıflarda yazılıp doğrudan test edilir.

### Veritabanı
* PostgreSQL

### Web Frontend (kooperatif paneli)
* React + TypeScript
* Vite (build tool)
* Ant Design (UI kütüphanesi)
* TanStack Query (veri/cache yönetimi)
* **Ant Design Charts** (fiyat grafikleri ve raporlar) *(Yeni)*
  * **Neden:** Zamana bağlı fiyat grafiği projenin temel ihtiyaçlarından biri ama listede grafik kütüphanesi yoktu. Ant Design ile aynı ekibin kütüphanesi olduğu için görünüm uyumludur.
* react-i18next (çoklu dil altyapısı — şimdilik kullanılmayabilir, ileride gerekirse)

### Mobil (çiftçi + çalışan uygulaması)
* React Native + Expo
* React Native Paper (UI — Material Design/Android uyumlu)
* React Navigation
* TanStack Query (web ile aynı kütüphane, tutarlı cache/retry mantığı)
* React Hook Form + Zod (form + validasyon) — **Zod şemaları Orval ile backend'in OpenAPI tanımından üretilir** *(Değişti)*
  * **Neden:** Backend C# ile yazıldığı için Zod şemaları backend ile doğrudan paylaşılamaz. Elle yazılırsa zamanla backend'den kopar. Otomatik üretim tutarlılığı garanti eder.
* ~~expo-sqlite veya AsyncStorage~~ → **expo-sqlite** (offline/yerel depolama) *(Değişti)*
  * **Neden:** Köyde sinyal zayıf olabilir ve çalışan süt verisini offline girebilir. Bu yapısal veriler ve sonradan sunucuyla eşitlenmesi için gerçek bir veritabanı gerekir. AsyncStorage yalnızca basit anahtar-değer saklar; küçük ayarlar dışında kullanılmaz.
* **expo-notifications** (push bildirim) *(Yeni)*
  * **Neden:** Günlük süt miktarı ve fiyat değişimi bildirimlerinin telefona ulaşması için bir push altyapısı gerekir; listede yoktu.
* **react-native-gifted-charts** (fiyat grafiği) *(Yeni)*
  * **Neden:** Çiftçinin fiyat dalgalanmalarını görmesi projenin çiftçi tarafındaki asıl amacıdır; mobilde de bir grafik kütüphanesi gerekir.

### Web + Mobil Ortak
* **Orval** (OpenAPI'den kod üretimi) *(Yeni)*
  * Backend'in OpenAPI tanımından TypeScript tiplerini, Zod şemalarını ve TanStack Query hook'larını otomatik üretir.
  * **Neden:** Web ve mobil aynı API'yi kullanıyor. Tipler ve doğrulama kuralları üç yerde elle tutulursa birbirinden kopar. Tek kaynaktan üretim bunu önler ve reviewer-agent'ın kontrol ettiği API sözleşmesi tutarlılığını büyük ölçüde kendiliğinden sağlar.

### Altyapı / Hosting
* Docker + Docker Compose (API + PostgreSQL, tek sunucuda) — ~~gerekirse Redis~~ *(Değişti)*
  * **Neden:** Başlangıçta Redis'e ihtiyaç yok; Hangfire PostgreSQL üzerinde çalışıyor. Gereksiz servis bakım yükü getirir. Performans ihtiyacı doğarsa sonradan eklenir.
* **Caddy** (reverse proxy + HTTPS) *(Yeni)*
  * **Neden:** API'nin internete HTTPS ile açılması gerekir. Caddy SSL sertifikasını otomatik alır ve yeniler; kurulumu Nginx'ten basittir.
* **Günlük yedekleme: `pg_dump` + sunucu dışına kopyalama** *(Yeni)*
  * **Neden:** Tek sunucu kullanıldığı için sunucu arızasında tüm veri (süt kayıtları, borçlar, hakediş geçmişi) kaybolabilir. Yedek mutlaka VPS dışında da tutulmalıdır. Bu, altyapıdaki en kritik maddedir.
* Hostinger KVM VPS, Türkiye lokasyonu (geliştirme ve ilk yayın); kalite netleşirse Natro/Turhost gibi yerli kurumsal sağlayıcıya geçiş değerlendirilecek

### Bildirim
* **SMS:** bir aggregator (Netgsm, İletiMerkezi vb.) üzerinden, BTK onaylı başlık (sender ID)
* **Uygulama içi bildirim:** günlük süt miktarı, fiyat değişimi gibi sık tekrarlanan bilgilendirmeler için (expo-notifications ile)

### Kimlik Doğrulama
* Üyelik kayıtları Excel'den import edilip TC no + telefon no eşleşmesiyle ilk giriş; tek seferlik OTP (SMS) sonrası kullanıcı kendi şifresini belirler; sonraki girişlerde şifre + "şifremi unuttum" durumunda tekrar OTP
* Giriş sonrası oturum JWT + refresh token ile sürdürülür.
* **Giriş tanımlayıcısı TC kimlik no'dur** (personel dahil herkes). Telefon yalnızca OTP'nin gideceği yerdir; bir ailede tek çiftçi hesabı olduğu için her telefon tek bir üyeye aittir. *(2026-12-03)*
* **Şifre = 6 haneli, yalnızca rakam (PIN)**, tüm kullanıcılar için. *(2026-12-03, kullanıcı kararı)*
  * Kolay PIN'ler reddedilir: aynı haneler, ardışık/tekrarlı desenler, doğum yılı biçimi (19xx/20xx ile başlayan), kişinin TC'si veya telefonunun parçası.
  * **Kilit TC + IP birlikte sayılır** *(2026-12-03, kullanıcı kararı)*: aynı TC'ye aynı IP'den 5 yanlış denemede o IP için 15 dk kilit. Başka yerden gelen saldırgan gerçek kullanıcıyı kilitleyemez.
  * **TC başına geniş sınır (IP'den bağımsız):** 1 saatte 30 yanlış denemede TC 1 saat kilitlenir (farklı IP'lerden PIN tahminini sınırlar). Bu geniş sınır, arada başarılı giriş olmadan **3 kez art arda dolarsa PIN geçersiz olur** ve yalnızca OTP ile yeni PIN belirlenerek girilebilir. Tek bir IP bu sınıra ulaşamaz.
  * **SMS (OTP) telefon kotası yalnızca gerçekten SMS gönderilen istekleri sayar** *(2026-12-03, kullanıcı kararı)*; kota dolunca yanıt değişmez, SMS sessizce gönderilmez (kayıtlı TC anlaşılmasın diye).
  * **Neden:** Köydeki kullanıcılar için kolay kullanım. 6 haneli PIN'in güvenliği deneme sınırlarına dayandığı için kilit kuralları sıkı tutulur.

---

## Temel Teknik Kurallar *(Yeni)*
Bu kurallar kod yazılırken her ajan tarafından uyulması gereken kurallardır.

* **Para tutarları:** Her zaman `decimal` (C#) / `numeric` (PostgreSQL) kullanılır, **asla** `float`/`double` kullanılmaz.
  * **Neden:** Kayan noktalı sayılar kuruş hatası üretir; hakediş hesabında çiftçiye eksik/fazla ödeme yapılmasına yol açar.
* **Fiyat geçmişi:** Fiyatlar asla üzerine yazılmaz. Her fiyat kaydı "geçerlilik başlangıç tarihi" ile yeni bir satır olarak eklenir.
  * **Neden:** Fiyat grafiği ve geçmiş aylar için yapılan hakediş hesabı, o tarihte geçerli olan fiyata ihtiyaç duyar.
  * **Hesaplamada kullanılacak fiyat:** Her süt/hizmet kaydı, **kendi tarihinde geçerli olan fiyatla** hesaplanır. Ay ortasında fiyat değişirse ayın iki parçası farklı fiyatlarla hesaplanır.
* **KVKK — TC kimlik no:** Veritabanında şifreli saklanır. Aramalar için ayrıca hash'i tutulur. Loglara TC no yazılmaz.
  * **Neden:** TC kimlik no kişisel veridir ve KVKK kapsamında korunması zorunludur. Sunucunun Türkiye'de olması bu açıdan da doğru bir seçimdir.
* **Offline eşitleme:** Mobilde offline girilen veriler (özellikle süt kayıtları) sunucuya gönderilirken çift kayıt ve çakışma oluşmamalıdır. Her kayıt istemcide üretilen benzersiz bir kimlik taşır; eşitleme akışı baştan tasarlanır.
  * **Neden:** Köyde bağlantı kesintili olabilir. Aynı kaydın iki kez gönderilmesi çiftçinin süt miktarını yanlış gösterir.
