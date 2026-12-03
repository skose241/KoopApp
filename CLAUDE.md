# Tarım Kooperatifi Projesi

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
* Tarım için ayrıca kendi makinaları vardır ve çiftçinin kullanımı için hazırda beklemektedir. Talep+onay usulü çalışır.
* Aynı zamanda kooperatife bağlı bir alışveriş merkezi vardır ve burada; aldığı malzemeler için sözleşmeli olduğu firmalar, malzemeyi kendisi indirir.
* Alışveriş merkezinde veresiye ve borç olarak nakit yardımı seçeneği de mevcuttur. Bu yardımlar, çiftçinin ileriki ayından kesilir. Eksi bakiye de gene ileriki döneme aktarılır.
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
* Admin (sistemde yaşanan bir arızada erişimi olup düzeltme yapabilecek kişi)

> **Not:** Rol tanımı izin tabanlı da olmalıdır.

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

### Backend
* ASP.NET Core Web API (.NET)
* EF Core (ORM)
* MediatR (CQRS/mediator pattern)
* FluentValidation (giriş doğrulama)
* Scrutor (dependency injection decorator/assembly scanning)
* ASP.NET Core Identity (kimlik doğrulama altyapısı — TC no + telefon + OTP akışının üzerine oturacak)
* Hangfire (arka plan işleri — Excel/PDF import, raporlar, ağır hesaplamalar)
* Serilog (loglama)
* ClosedXML (Excel okuma/yazma)
* xUnit (test; Testcontainers ileriye bırakıldı)

### Veritabanı
* PostgreSQL

### Web Frontend (kooperatif paneli)
* React + TypeScript
* Vite (build tool)
* Ant Design (UI kütüphanesi)
* TanStack Query (veri/cache yönetimi)
* react-i18next (çoklu dil altyapısı, ileride gerekirse)

### Mobil (çiftçi + çalışan uygulaması)
* React Native + Expo
* React Native Paper (UI — Material Design/Android uyumlu)
* React Navigation
* TanStack Query (web ile aynı kütüphane, tutarlı cache/retry mantığı)
* React Hook Form + Zod (form + validasyon, backend DTO'larıyla şema paylaşımı)
* expo-sqlite veya AsyncStorage (offline/yerel depolama)

### Altyapı / Hosting
* Docker + Docker Compose (API + PostgreSQL + gerekirse Redis, tek sunucuda)
* Hostinger KVM VPS, Türkiye lokasyonu (geliştirme ve ilk yayın); kalite netleşirse Natro/Turhost gibi yerli kurumsal sağlayıcıya geçiş değerlendirilecek

### Bildirim
* **SMS:** bir aggregator (Netgsm, İletiMerkezi vb.) üzerinden, BTK onaylı başlık (sender ID)
* **Uygulama içi bildirim:** günlük süt miktarı, fiyat değişimi gibi sık tekrarlanan bilgilendirmeler için

### Kimlik Doğrulama
* Üyelik kayıtları Excel'den import edilip TC no + telefon no eşleşmesiyle ilk giriş; tek seferlik OTP (SMS) sonrası kullanıcı kendi şifresini belirler; sonraki girişlerde şifre + "şifremi unuttum" durumunda tekrar OTP