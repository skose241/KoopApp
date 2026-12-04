# KoopApp Backend

ASP.NET Core Web API (.NET 10) + EF Core + PostgreSQL. MediatR kullanılmaz; kendi minimal CQRS altyapımız vardır.

## Ön koşullar

* .NET 10 SDK (`dotnet --version` 10.x göstermeli)
* Docker Desktop **açık ve çalışır durumda** olmalı (veritabanı konteyneri için)
* Node: yalnızca web paneli için gerekir; sürüm bilgisi `web/README.md` içindedir

## Çalıştırma

1. Ortam dosyasını oluşturun (yalnızca ilk seferde; `docker/.env` git'e girmez):
   ```bash
   cp docker/.env.example docker/.env
   ```
2. Veritabanını başlatın (PostgreSQL -> localhost:5433):
   ```bash
   cd docker && docker compose up -d
   ```
3. API'yi çalıştırın (http://localhost:5080):
   ```bash
   cd backend/src/KoopApp.Api && dotnet run --launch-profile http
   ```
4. Testleri çalıştırın (birim testler veritabanı gerektirmez; entegrasyon testleri için bkz. "Testler"):
   ```bash
   cd backend && dotnet test tests/KoopApp.Api.Tests
   ```

Development'ta API açılırken migration'lar otomatik uygulanır ve roller/izinler seed edilir (`Database:MigrateOnStartup`).
Production'da bu **kapalıdır** (varsayılan): şema değişikliği yedek alındıktan sonra bilinçli uygulanır
(`dotnet ef database update` ya da `dotnet ef migrations bundle`); birden fazla kopya aynı anda şemayı değiştirmesin diye.
Rol/izin seed'i (idempotent) her açılışta çalışır.

* Durum kontrolü: `GET http://localhost:5080/api/system/status`
* Development'ta OpenAPI: `/openapi/v1.json`, arayüz: `/scalar/v1`
* Host portu 5433'tür (makinede 5432 başka bir PostgreSQL tarafından kullanılıyordu); değiştirmek için `docker/.env` içindeki `POSTGRES_HOST_PORT` ve `appsettings.Development.json` içindeki bağlantı dizesini birlikte güncelleyin.
  Veritabanı portu yalnızca `127.0.0.1`e bağlanır (`docker/docker-compose.yml`); ağdaki diğer makineler erişemez. Değişikliğin etkili olması için `docker compose up -d` ile konteyner yeniden oluşturulmalıdır.

## OpenAPI dosyası

`dotnet build` her çalıştığında `backend/openapi/koopapp.json` yeniden üretilir. Bu dosya **commit edilmelidir**:
web tarafı Orval ile buradan tip üretir. CI, dosya commit edilmiş hâlinden farklıysa başarısız olur.
Endpoint'lere `.WithName("...")` verin (operationId); Orval istemci fonksiyon adlarını bundan üretir.

## Klasör yapısı

```
backend/
  KoopApp.slnx
  Directory.Build.props      ortak ayarlar (Nullable, TreatWarningsAsErrors)
  Directory.Packages.props   paket sürümleri (yalnızca burada)
  openapi/koopapp.json       üretilen OpenAPI tanımı (commit edilir)
  src/
    KoopApp.Domain/          saf alan mantığı (hakediş vb.), altyapı bağımlılığı YOK
    KoopApp.Api/
      Common/Cqrs/           handler arayüzleri, doğrulama decorator'ı, Scrutor kaydı
      Common/Errors/         global hata yönetimi (ProblemDetails)
      Features/Members/      üye varlığı, Excel içe aktarma, üye uç noktaları
      Features/Auth/         giriş: OTP, PIN, JWT + refresh token, SMS soyutlaması
      Features/<Özellik>/    dikey dilimler: sorgu/komut + handler + validator + endpoint
      Authorization/         izin kataloğu, roller, yetkilendirme altyapısı, ICurrentUser
      Identity/              ApplicationUser, ApplicationRole
      Infrastructure/Persistence/   KoopAppDbContext, migration'lar, seed, açılış hazırlığı
      Infrastructure/Auditing/      AuditLog ve SaveChanges interceptor'ları
  tests/
    KoopApp.Domain.Tests/
    KoopApp.Api.Tests/               birim testler, veritabanı gerektirmez
    KoopApp.Api.IntegrationTests/    gerçek PostgreSQL ister (koopapp_test)
```

## CQRS düzeni: yeni özellik eklemek

Örnek: `Features/System/GetSystemStatus`.

1. `Features/<Özellik>/<Eylem>/` klasörü aç.
2. Girdiyi bir `record` olarak yaz (`GetXQuery` ya da `CreateXCommand`) ve yanıt `record`'unu yaz.
3. Handler'ı yaz: okuma için `IQueryHandler<TQuery, TResult>`, durum değiştirme için `ICommandHandler<TCommand, TResult>`.
   Bağımlılıkları (ör. `KoopAppDbContext`) constructor'dan al.
4. Doğrulama gerekiyorsa aynı klasöre `AbstractValidator<TQuery/TCommand>` sınıfı ekle.
5. `Features/<Özellik>/<Özellik>Endpoints.cs` içindeki `Map...Endpoints` metoduna Minimal API endpoint'ini ekle
   (yeni özellikse metodu `Program.cs`'te bir kez çağır). Endpoint handler arayüzünü parametre olarak alır.

Kayıt için ek kod gerekmez: handler ve validator'lar Scrutor ile assembly taramasıyla otomatik bulunur,
doğrulama decorator'ı handler'dan önce çalışır. Geçersiz girdi handler'a ulaşmadan `400` (ProblemDetails) döner.
Yapılandırılmamış hatalar `500` ProblemDetails olur.

## İzin sistemi

Kurallar ve matris: `docs/roller-ve-izinler.md`. Yetki kontrolü **her zaman izin üzerinden** yapılır;
**rol adıyla kontrol yapılmaz** (`RequireRole`, `IsInRole`, `User.IsInRole` kullanılmaz). Rol yalnızca bir izin paketidir;
böylece kooperatif bir rolün yetkisini değiştirmek istediğinde kod değişmez.

* İzinler `Authorization/Permissions.cs` (sabitler) ve `Authorization/PermissionCatalog.cs` (açıklama, grup, varsayılan roller) içindedir.
  Adlandırma: `Modül.Kaynak.Eylem[.Kapsam]`; kapsam son ekleri `Own` (yalnızca kendi kaydı) / `All` (tümü).
* Roller veritabanında Identity rolleri olarak, izinleri rolün `permission` claim'leri olarak saklanır.
* Kullanıcının izinleri = rollerinin izinlerinin birleşimi (`IPermissionService`, 1 dakikalık bellek önbelleği;
  rol izni/atama/kullanıcı değişince önbellek otomatik temizlenir). Pasif (`IsActive=false`) kullanıcının izni yoktur.
  İzinler JWT'ye gömülmez; JWT yalnızca kullanıcı kimliğini (`sub`) taşır, izinler her istekte buradan çözülür.

### Endpoint'i izinle korumak

```csharp
group.MapPost("/", handler).RequirePermission(Permissions.MilkRecordsCreate);
```

Kimlik yoksa `401`, kimlik var ama izin yoksa `403` döner. Katalogda olmayan bir izin adı uygulama açılırken hata verir.
Yalnızca giriş yapmış olmak yetiyorsa `.RequireAuthorization()` kullanılır (ör. `GET /api/me/permissions`).
Handler içinde kontrol gerekirse (ör. "kendi kaydı mı yoksa tümü mü"): `ICurrentUser.HasPermissionAsync(Permissions.XxxViewAll, ct)`.

### Yeni izin eklemek

1. `Permissions.cs` içine sabit ekleyin.
2. `PermissionCatalog.All` içine tanım ekleyin (Türkçe açıklama, grup, mali mi?, varsayılan roller).
   Mali veriye erişen izin `IsFinancial = true` olmalıdır; Admin'e hiçbir mali izin verilmez (test korur).
3. **Önce `docs/roller-ve-izinler.md` matrisini güncelleyin**, ardından `PermissionCatalogTests.DocumentMatrix` listesini.
4. Dikkat: seed var olan rollere dokunmaz (Admin'in yaptığı değişiklikleri ezmemek için). Yeni izin, mevcut rollere
   **kendiliğinden verilmez**; Admin ekranından atanır ya da bilinçli bir veri migration'ı yazılır. Kataloğdan kaldırılan
   izinlerin rol kayıtları da otomatik silinmez (zararsızdır; temizlik ayrı bir bakım işidir).

### "Kimin adına" işlem

Çalışan bir çiftçi adına işlem yapıyorsa handler `IActingOnBehalfOf.SetOnBehalfOf(farmerUserId)` çağırır (önce
`Requests.Records.Create.OnBehalf` gibi iznin varlığını kendisi denetler). Audit bu bilgiyi `OnBehalfOfUserId` olarak yazar.

## İşlem kaydı (audit)

* `IAuditable` taşıyan varlıkların ekleme/güncelleme/silme işlemleri, `AuditSaveChangesInterceptor` ile **aynı transaction'da**
  `AuditLogs` tablosuna yazılır: kim (`ActorUserId`, null = sistem), kimin adına, ne zaman, eski/yeni değerler (`jsonb`; güncellemede
  yalnızca değişen alanlar). Varlık kendi kategorisini (`Technical` / `Financial`) `AuditCategory` özelliğiyle belirtir.
* Identity'nin rol izin (role claim) ve kullanıcı-rol kayıtları da Technical olarak yazılır.
* Hassas alanlar yazılmaz: `PasswordHash`, `SecurityStamp`, `ConcurrencyStamp` otomatik hariçtir; kendi alanlarınız için
  `[AuditIgnore]` kullanın (TC no alanları böyle işaretlidir).
* Denetlenen varlığın birincil anahtarı istemcide üretilen `Guid` olmalıdır (kayıt, SaveChanges'ten önce anahtarı bilmek ister).
* **Değiştirilemez:** `AuditLogs` üzerinde UPDATE/DELETE/TRUNCATE bir PostgreSQL tetikleyicisiyle reddedilir (migration'da).
  Kodda audit'i güncelleyen/silen bir yol yoktur ve eklenmemelidir. Not: tablo sahibi tetikleyiciyi kaldırabilir; production'da
  uygulama kullanıcısını tablo sahibi yapmayın (ayrı migration kullanıcısı kullanın).

## Üyeler ve TC kimlik no (KVKK)

* `Member` (üye = çiftçi) kaydı `Features/Members` altındadır; giriş hesabı (`ApplicationUser`) ile 1:1 bağlıdır.
  Hesabın `AccountStatus` değeri (`PendingActivation` / `Active`) **`IsActive`'den ayrıdır**: `IsActive` kooperatifin hesabı
  pasifleştirmesi, `AccountStatus` kişinin ilk girişte OTP ile şifresini belirleyip belirlemediğidir.
* **TC kimlik no kullanıcı (`ApplicationUser`) seviyesinde tutulur** (tek doğruluk kaynağı; `Member`'da tekrarı yoktur): personel de TC ile giriş yapar ve üye olmayabilir.
  `Users.NationalIdHash` üzerinde benzersiz indeks vardır (TC'siz teknik hesaplar için alan null olabilir).
* **TC kimlik no veritabanında açık metin olarak tutulmaz.** İki alan vardır: `NationalIdEncrypted` (ASP.NET Core Data Protection
  ile şifreli) ve `NationalIdHash` (arama/benzersizlik için **HMAC-SHA256** + gizli anahtar; düz SHA değil, çünkü TC uzayı küçüktür ve
  tuzsuz hash kaba kuvvetle çözülür). İkisi de audit'e yazılmaz (`[AuditIgnore]`). API yanıtlarında yalnızca maskeli hali
  gelir (`104******12`); loglara ve hata mesajlarına açık TC yazılmaz. Kod: `Infrastructure/Security/INationalIdProtector`.
* **ANAHTAR YÖNETİMİ — DİKKAT:**
  * **DATA PROTECTION ANAHTARLARI KAYBOLURSA ŞİFRELİ TC'LER BİR DAHA ÇÖZÜLEMEZ.** Anahtarlar `DataProtectionKeys` tablosunda
    saklanır; veritabanı yedeği bu tabloyu **mutlaka** içermeli ve yedek, geri yükleme açısından düzenli denenmelidir.
    `SetApplicationName("KoopApp")` ve `NationalIdProtector` içindeki amaç dizgesi (`KoopApp.Member.NationalId.v1`) **değiştirilmemelidir**.
  * Anahtarlar tabloda şifrelenmeden durur (yani veritabanı sızarsa TC'ler çözülebilir). Production öncesi anahtar halkasının bir
    sertifikayla korunması (`ProtectKeysWithCertificate`) ve anahtarların veritabanı yedeğinden ayrı da yedeklenmesi değerlendirilmelidir.
  * **`NationalId:HashKey`** (en az 32 karakter) kaybolur ya da değişirse mevcut TC'lerin arama hash'leri eşleşmez (üye bulunamaz,
    yinelenen TC kontrolü çalışmaz); kaybolursa hash'ler şifreli TC'den yeniden hesaplanabilir ama bu bir bakım işidir.
    Production'da **ortam değişkeniyle** verilir: `NationalId__HashKey=...`. Boş ya da kısaysa **uygulama açılmaz**.
    `appsettings.Development.json`'daki değer yalnızca geliştirmeye aittir.

### Excel'den üye içe aktarma

İki adım, aynı girdi (`multipart/form-data`: `file` = .xlsx, `openingBalancePeriod` = `yyyy-MM`, ör. `2026-11`):

| Uç | Ne yapar | İzin |
| --- | --- | --- |
| `POST /api/members/import/preview` | Hiçbir şey yazmaz; satır satır `Create` / `Update` / `Unchanged` / `Error` + Türkçe hata/uyarı + özet sayılar döner | `Members.Records.Import` |
| `POST /api/members/import` | Aynı analizi yapar; **tek satırda bile hata varsa hiçbir şey yazılmaz** (hepsi ya da hiçbiri, tek transaction), aynı rapor `applied: false` ile döner | `Members.Records.Import` |

* **Sayfa:** adı `Ciftci_Uye_Listesi` olan sayfa; yoksa zorunlu başlıkların hepsini içeren ilk sayfa. **Başlık satırı içerikten bulunur**
  (ilk 30 satırda; üstte başlık/not satırları olabilir). Sütunlar **başlık metnine** göre eşlenir (sıra önemsiz; büyük/küçük harf,
  boşluk ve Türkçe karakter farkı yok sayılır):

  | Başlık | Zorunlu | Kural |
  | --- | --- | --- |
  | Üye Kodu | evet | `AAA-123` biçimi (2-6 harf, tire, 1-6 rakam); eşleştirme anahtarı |
  | TC Kimlik No | evet | 11 hane, rakam, ilk hane 0 değil, 10./11. hane kontrol algoritması |
  | Adı Soyadı | evet | boş olamaz |
  | Cep Telefonu | evet | Türkiye cep numarası (`05xx…`, `5xx…`, `+905xx…`); `+905xxxxxxxxx`'e çevrilir |
  | Önceki Dönem Devir Borcu (₺) | evet | sayı ve ≥ 0, en fazla 2 ondalık, boş = 0; metin ise binlik ayırıcı kabul edilmez (yanlış okumak yerine hata) |
  | Mahalle / Mevki | hayır | |
  | Hesap Durumu | — | **yok sayılır** (her üye `PendingActivation` başlar) |

* Dosya içinde tekrar eden üye kodu / TC / telefon hatadır; tamamen boş satırlar atlanır.
* **Tekrar yükleme güvenlidir (idempotent):** üye kodu eşleştirme anahtarıdır. Ad/telefon/mahalle farklıysa `Update`, aynıysa `Unchanged`.
  Var olan üyenin TC'si dosyada farklıysa **hata** (kimlik sessizce değişmez). Başka üye koduna ait TC veya telefon hatadır.
  **Açılış bakiyesi yalnızca üye ilk oluşturulurken yazılır**; sonraki yüklemelerde farklıysa değişmez, uyarı verilir.
  `openingBalancePeriod`, bu bakiyenin düşüleceği ilk hakediş ayıdır; Faz 3 hakedişi bunu "önceki aydan devir" olarak kullanır.
* Her yeni üye için şifresiz bir kullanıcı (kullanıcı adı = üye kodu, `AccountStatus = PendingActivation`) ve `Farmer` rolü oluşturulur.
  Hesap TC'si de kullanıcı kaydına yazılır. İçe aktarılan TC, üye olmayan bir kullanıcıya (personel) aitse satır hata olur.
* Sınırlar: yalnızca `.xlsx`, en fazla 5 MB, en fazla 5.000 satır. Dosya düzeyindeki sorunlar (okunamayan dosya, eksik başlık, çok satır) `400`.
* **Senkron çalışır** (üye listesi küçüktür). Hangfire, büyük geçmiş veri aktarımı (süt kayıtları vb.) için sonraya bırakıldı.
* Audit: **kişisel alanlar (ad, telefon, mahalle, kullanıcı adı, e-posta) için değer yazılmaz**, yalnızca işaret (`<değişti>` / `<kişisel veri>`; `[AuditMasked]`) — KVKK silme/anonimleştirme
  talepleri silinemez audit kaydına takılmasın. Mali alanlar tam yazılır. Üyeler/kullanıcılar/açılış bakiyeleri normal audit kaydı alır (kim yaptı dahil; açılış bakiyesi **Financial**); ayrıca özet
  için özel olay `MembersImported` (yalnızca sayılar) yazılır. Özel olay yazmak için `IAuditEvents.Record(...)` kullanılır.
* **Geliştirme bayrağı** `MemberImport:ValidateNationalIdChecksum`: `appsettings.json`'da `true`; `appsettings.Development.json`'da `false`,
  çünkü örnek veri algoritmaya uymayan sahte TC içerir. `false` iken kontrol hanesi hatası **uyarı** olur ve satır alınır; 11 hane/rakam
  hataları her zaman hatadır. **Production'da `false` ise uygulama açılmaz.**

* **Hesap ele geçirmeye karşı:** `Active` ya da `PasswordResetRequired` hesabı olan üyenin telefonu Excel ile değiştirilirse satır **hata** olur
  ("Aktif hesabı olan üyenin telefonu Excel ile değiştirilemez."). `PendingActivation` hesaplarda düzeltme serbesttir (ilk yüklemedeki yanlış numaralar düzeltilebilsin; henüz kimse OTP almadı).
  Açılış bakiyesi uyarısı tutar içermez. İzin `Members.Records.Import` yalnızca **Muhasebe**'dedir (Admin'de yok: mali veriye dolaylı yol).
* **Zararlı dosya koruması:** ClosedXML'den önce zip yapısı denetlenir (en çok 100 girdi, açılmış toplam 50 MB, sayfa `dimension` bildirimi 5.030 satırı aşarsa açmadan 400).
  İçe aktarma/önizleme uygulama genelinde en çok **2 eşzamanlı** işlem; doluysa `429 import_busy`. Eşzamanlı içe aktarmanın benzersiz indeks çakışması `409 import_conflict` olur.
* Rapor satırlarında `fullName` vardır (önizleme tablosu için); TC ve telefon yoktur.

### Üye uç noktaları

* `GET /api/members?search=&page=&pageSize=` ve `GET /api/members/{id}`: `Members.Records.View.All` varsa tam görünüm (TC maskeli, telefon,
  mahalle, hesap durumu, aktiflik); yalnızca `Members.Records.View.Basic` varsa sadece `id`, `memberCode`, `fullName` (kasiyer TC/telefon görmez);
  ikisi de yoksa `403`. Diğer alanlar basit görünümde JSON'a hiç yazılmaz.
* `GET /api/members/me` (`Members.Records.View.Own`): kendi üye kaydı; üye kaydı yoksa `404`.

## Kullanıcı ve rol yönetimi (belge: ilke 8, 9, 10)

Kural kaynağı `docs/roller-ve-izinler.md`. Kod `Features/Users/` altındadır (dikey dilim).

* **Mali rol** = izin İÇERİĞİNE göre en az bir `IsFinancial` izin taşıyan rol (`RoleClassification`; rol adına bakılmaz). **Admin rolü** = `Users.Roles.Manage`
  izni olan rol. Katalogda `IsFinancial` "başkalarının mali verisi" demektir; yalnızca `.Own` kapsamlı izinler ve fiyat görme mali değildir.
* **Admin'e mali izin eklenemez** (sunucu kuralı): kural `AdminFinancialGuard`'da tek yerdedir; `IdentitySeeder` onu çağırır, `DatabaseInitializer`
  açılışta `RoleInvariantVerifier` ile veritabanındaki gerçek durumu doğrular. İhlalde uygulama AÇILMAZ (geliştirmede de). Rol izni düzenleme ucu yazılırsa
  aynı guard'ı çağırmalıdır. Yeni izni mevcut rollere eklemek için seed yetmez: veri migration'ı gerekir (örnek: `UserManagement`).
* **Rol atama:** mali olmayan rol doğrudan atanır; mali rol için yalnızca `RoleAssignmentProposals` tablosuna öneri yazılır, `Users.Roles.ApproveFinancial`
  (Yönetim Kurulu) onaylayınca uygulanır. Admin–mali birleşimi öneri ve onay anında denetlenir. Rol kaldırma/pasifleştirme onay beklemez ve refresh token'ları iptal eder.
  Bu işlemler `pg_advisory_xact_lock` ile sıralanır (iki Admin aynı anda birbirinin rolünü kaldıramaz; "son aktif Admin" korunur).
* **İzin gecikmesi yok:** JWT yalnızca kullanıcı kimliğini taşır; izinler her istekte veritabanından çözülür (1 dk önbellek, rol/atama/aktiflik değişince hemen temizlenir).
* **Telefon değişikliği:** yalnızca `POST /api/users/{id}/phone-change/start|verify` (`Members.Phone.Change`). OTP amacı `PhoneChange`; aktif hesapta eski telefona
  bilgilendirme gider ve `Auth:PhoneChange:PasswordResetHoldHours` (varsayılan 72) saat "PIN'imi unuttum" kodu gönderilmez (yanıt değişmez, SMS gitmez).

## Kimlik doğrulama (giriş)

TC + telefon + tek seferlik SMS kodu (OTP) ile ilk giriş; sonrasında TC + **şifre**. Şifre herkes için **tam 6 haneli rakamdır (PIN)** (kooperatifin kararı).
Oturum JWT (access) + refresh token iledir; cookie yoktur. Kod: `Features/Auth`.

### Akışlar

| # | Uç nokta | Ne yapar |
| --- | --- | --- |
| 1 | `POST /api/auth/activation/start` `{nationalId, phoneNumber}` | `PendingActivation` hesap için SMS kodu gönderir. **Her zaman `202`** + aynı mesaj (hesap eşleşse de eşleşmese de) |
| 2 | `POST /api/auth/activation/verify` `{nationalId, phoneNumber, code}` | Kod doğruysa 10 dk geçerli, tek kullanımlık `passwordSetupToken` döner; yanlışsa her nedenle aynı `400` |
| 3 | `POST /api/auth/password/set` `{passwordSetupToken, newPassword}` | PIN'i belirler, hesap `Active` olur, oturum açılmış döner (access + refresh) |
| - | `POST /api/auth/password-reset/start` / `verify` | Şifremi unuttum: aynı OTP akışı (`Active` ya da PIN'i geçersizleşmiş hesap); sonunda yine `password/set`. Sıfırlamada o kullanıcının **tüm refresh token'ları iptal** edilir, kilit açılır |
| 4 | `POST /api/auth/login` `{nationalId, password}` | TC + PIN ile giriş |
| 5 | `POST /api/auth/refresh` `{refreshToken}` | Yeni access + refresh token (rotation) |
| 6 | `POST /api/auth/logout` `{refreshToken}` | Oturumu (refresh token ailesini) iptal eder; bilinmeyen token da `204` |

Yollar `activation/*` ve `password-reset/*` diye ayrıdır: OTP amacı (aktivasyon/sıfırlama) istemci girdisine değil yola bağlıdır. `password/set` ikisi için ortaktır;
hangisi olduğu jetondan bellidir. Tüm uçlar anonimdir ve IP başına hız sınırına tabidir. Giriş tanımlayıcısı **TC**'dir; telefon tanımlayıcı değil, eşleşme doğrulamasıdır
(şu an üye telefonları benzersizdir: `Members.PhoneNumber` benzersiz indeksi kalıyor).

### Geliştirmede nasıl giriş yapılır (bootstrap admin)

`appsettings.Development.json` içinde **sahte** bir admin tanımlıdır (`Bootstrap:Admin`: TC `10000000078`, telefon `05550000001`). API açılırken admin yoksa
**şifresiz, `PendingActivation`** olarak oluşturulur (config'e şifre yazılmaz):

```bash
# 1) kod iste (SMS gitmez; kod API konsoluna "[GELİŞTİRME SMS] ..." satırı olarak yazılır)
curl -X POST localhost:5080/api/auth/activation/start -H 'Content-Type: application/json' -d '{"nationalId":"10000000078","phoneNumber":"05550000001"}'
# 2) konsoldaki 6 haneli kodla doğrula -> passwordSetupToken
curl -X POST localhost:5080/api/auth/activation/verify -H 'Content-Type: application/json' -d '{"nationalId":"10000000078","phoneNumber":"05550000001","code":"<KOD>"}'
# 3) PIN belirle (kolay PIN'ler reddedilir; ör. 739518) -> accessToken + refreshToken
curl -X POST localhost:5080/api/auth/password/set -H 'Content-Type: application/json' -d '{"passwordSetupToken":"<JETON>","newPassword":"739518"}'
# 4) izinleri gör
curl localhost:5080/api/me/permissions -H 'Authorization: Bearer <accessToken>'
```

Sonraki girişlerde `POST /api/auth/login` kullanılır. Scalar arayüzünde (`/scalar/v1`) "Bearer" şeması tanımlıdır.
Production'da aynı ilk admin için `Bootstrap__Admin__NationalId`, `__PhoneNumber`, `__FullName` ortam değişkenleri verilir (gerçek bilgiler; yalnızca ilk kurulumda gerekir, admin varsa yok sayılır).

### İlk Yönetim Kurulu üyesi (`Bootstrap:Board`)

Mali rol ataması "Admin önerir, Kurul onaylar"dır (belge, ilke 9); yeni kurulumda hiç Kurul üyesi olmadığı için onay verecek kimse bulunmaz. Bu kilitlenmeyi
kırmak için **ilk** Kurul üyesi kurulum yapılandırmasından, öneri/onay olmadan oluşturulur (`Bootstrap__Board__NationalId`, `__PhoneNumber`, `__FullName`; tüm ortamlar).

* Yalnızca sistemde **aktif Kurul üyesi yokken** çalışır; varsa uyarı loglanır ve hiçbir şey yapılmaz. Yapılandırma boşsa da hiçbir şey yapılmaz.
* Hesap şifresiz ve aktivasyon bekler (ilk girişte OTP + PIN), tıpkı bootstrap admin gibi.
* Admin ile aynı TC/telefon kullanılamaz (Admin mali veriye erişemez): yapılandırmada çakışma ya da veritabanında bu TC/telefon bir Admin hesabına aitse **uygulama açılmaz**.
  TC/telefon başka (Admin olmayan) bir hesapta zaten varsa sessizce Kurul yapılmaz; uyarı loglanır.
* Audit'e `RoleAssignedByBootstrap` ("Kurulum yapılandırmasıyla atandı") yazılır. TC loglanmaz/audit'e girmez.

### Demo verisi (yalnızca geliştirme)

`DemoData:Enabled=true` (`appsettings.Development.json`'da açık) iken API açılırken **uydurma** bir kooperatif verisi yüklenir: personel hesapları, 5 çiftçi, ürünler/firmalar,
6 aylık fiyat geçmişi ve süt kayıtları. **Production'da `DemoData:Enabled` açıksa uygulama açılmaz.** İdempotenttir: `DEMO-` ile başlayan bir üye kodu varsa tekrar yüklenmez;
demo TC/telefon/kullanıcı adından biri başka bir hesapta varsa hiçbir şey yazılmaz (uyarı loglanır). Var olan veriye dokunulmaz.

**Aşağıdaki TC ve telefonların hepsi SAHTEDİR** (kontrol hanesi algoritmaya uyar ama hiçbir gerçek kişiye ait değildir). PIN hiçbir yere yazılmaz; tüm hesaplar aktivasyon bekler.

| Rol | Kullanıcı adı | Sahte TC | Sahte telefon |
| --- | --- | --- | --- |
| Admin (`Bootstrap:Admin`) | `admin` | 10000000078 | 05550000001 |
| Yönetim Kurulu (`Bootstrap:Board`) | `kurul` | 10000001136 | 05550000002 |
| Muhasebe | `demo-muhasebe` | 10000002294 | 05550000003 |
| Çalışan | `demo-calisan` | 10000003352 | 05550000004 |
| Kasiyer | `demo-kasiyer` | 10000004410 | 05550000005 |
| Çiftçi `DEMO-001` | `DEMO-001` | 10000010114 | 05550000006 |
| Çiftçi `DEMO-002` | `DEMO-002` | 10000010282 | 05550000007 |
| Çiftçi `DEMO-003` | `DEMO-003` | 10000010350 | 05550000008 |
| Çiftçi `DEMO-004` | `DEMO-004` | 10000010428 | 05550000009 |
| Çiftçi `DEMO-005` | `DEMO-005` | 10000010596 | 05550000010 |

**Giriş:** web/mobilde "İlk giriş" -> TC + telefon -> OTP kodu **backend konsolunda** ("[GELİŞTİRME SMS] ...") -> kendi 6 haneli PIN'inizi belirleyin (yukarıdaki "Geliştirmede nasıl giriş yapılır" bölümündeki curl akışı aynıdır).

**İçerik:** Süt (mevcut sabit ürün) + 2 yem (süt yemi, buzağı yemi), gübre, ilaç, sulama saati, makine saati; 2 demo firma. Fiyat geçmişi son 6 ay; süt için son tamamlanan ayın 16'sında
fiyat değişimi (o ay iki dönemli hesaplanır), gelecek ayın 1'i için ileri tarihli fiyat ve iptal edilmiş bir fiyat örneği vardır. Süt kayıtları: en az son 45 gün (son tamamlanan ay eksiksiz
kapsanır), sabah + akşam, 5 üye için sabit tohumlu (deterministik) 15-60 kg; **bugüne kayıt eklenmez** (vardiya tablosu boş gelir, deneyebilirsiniz). Tarihler çalıştırma gününe göre hesaplanır.

**Demo verisini sıfırlamak** (geliştirme veritabanını silip yeniden başlatmak; tüm geliştirme verisi gider):

```bash
cd backend/src/KoopApp.Api && dotnet ef database drop --force   # ya da: docker exec koopapp-db psql -U koopapp -d postgres -c "DROP DATABASE koopapp" -c "CREATE DATABASE koopapp"
dotnet run --launch-profile http                                  # açılışta migration + seed + demo verisi yeniden yüklenir
```

Demo verisini hiç istemiyorsanız `DemoData:Enabled=false` verin (ör. `DemoData__Enabled=false` ortam değişkeni).

### Güvenlik kuralları

* **Kullanıcı numaralandırma yok:** başlatma uçları TC/telefon eşleşsin eşleşmesin `202` ve aynı gövdeyi döner; hız sınırları eşleşmeyen isteklerde de aynı işler
  (eşleşmeyen istekler de `OtpChallenges`'a özet olarak yazılır, SMS gitmez). **Giriş:** kayıtsız TC, yanlış PIN, pasif hesap, aktive edilmemiş hesap ve PIN'i
  geçersizleşmiş hesap **birebir aynı `401`**'i alır. Hatalı deneme sayacı ve kilit TC özetine bağlı `LoginThrottles` tablosundadır (hesap var olsun olmasın aynı
  sayaç): 5. hatalı denemede **hem var olan hem olmayan TC** aynı `429 account_locked` yanıtını alır. Kilit (15 dk) süresince doğru PIN bile denenmez.
* **OTP:** 6 hane, kriptografik rastgele, 5 dk geçerli, veritabanında **HMAC özeti** (kod saklanmaz), 5 yanlış denemeden sonra geçersiz, tek kullanım.
  Yeniden gönderme için 60 sn bekleme ve saatte en fazla 5 istek **(TC, telefon) çifti başına** sayılır (TC başına değil: aksi halde kurbanın TC'sini bilen biri
  yanlış telefonlarla istek yağdırıp kurbanın OTP hakkını bitirebilirdi); ayrıca telefon başına saatte 5 ve IP başına sınır vardır (`429` + `Retry-After`).
  Yanlış deneme sayacı, kodun tüketilmesi ve şifre belirleme jetonunun kullanılması tek SQL ile **atomiktir** (paralel isteklerde sayaç kaybı/500 yok).
* **Şifre (PIN):** tam 6 rakam. Reddedilenler: tüm haneleri aynı (`111111`), ardışık artan/azalan (`123456`, `654321`, `012345`), tekrar desenleri (`121212`, `123123`, `112233`),
  doğum yılı biçimi (ilk 4 hane 1900-2099), TC'nin ya da telefonun herhangi 6 ardışık hanesi. 6 haneli PIN'in uzayı küçüktür; güvenlik **deneme sınırlarına** dayanır:
* **Kilitleme:** 5 yanlış PIN -> 15 dk kilit (`LoginThrottles`, tek atomik UPSERT; Identity'nin kendi lockout alanları kullanılmaz). **3 ardışık kilitlemeden sonra** PIN geçersiz sayılır (hesap `PasswordResetRequired`, hash silinir, refresh token'lar iptal);
  kişi yalnızca "şifremi unuttum" (OTP) ile yeni PIN belirleyerek girebilir. Başarılı girişte ardışık kilit sayacı sıfırlanır. Denetim kaydı: `AccountLocked`, `PinInvalidated`.
* **Hız sınırı:** `/api/auth/*` için IP başına `RateLimiting:Auth:PermitLimit` / `WindowSeconds` (varsayılan 20 istek/60 sn). Ters vekil (Caddy) arkasında gerçek IP için
  `ForwardedHeaders` yapılandırması gerekir (Faz 7); aksi halde tüm istekler vekilin IP'sinden gelmiş görünür.
* **Pasif kullanıcı** (`IsActive=false`) giriş yapamaz, refresh edemez; elindeki access token'ın izinleri de anında boşalır (izinler DB'den çözülür). Token en fazla 15 dk daha
  `GET /api/me/permissions` gibi yalnızca-kimlik uçlarını açabilir.
* **JWT:** access token 15 dk, yalnızca `sub` + `jti` taşır; **izinler token'a gömülmez** (izin/rol/pasifleştirme değişikliği hemen etkili olsun). HMAC-SHA256, algoritma kısıtlı.
* **Refresh token:** 30 gün, 256 bit rastgele, veritabanında SHA-256 özeti, **her kullanımda yenilenir**; oturum ailesinin **mutlak ömrü 90 gün** (`Jwt:RefreshFamilyMaxDays`),
  sürekli yenilense bile sonunda yeniden giriş gerekir. Kullanılmış/iptal edilmiş bir token tekrar gelirse o oturum ailesinin
  **tamamı iptal edilir** (`RefreshTokenReuseDetected`). Token yanıt gövdesindedir (cookie değil). **Web için saklama kararı (bellek / cookie vb.) web işinde verilecek.**
  Dikkat: mobilde yanıtın ağda kaybolup aynı refresh token'ın tekrar gönderilmesi aile iptaline yol açar (kullanıcı yeniden giriş yapar); gerekirse kısa bir "ikinci kullanım toleransı" eklenebilir.
* **Loglama/audit:** TC, OTP, PIN, token hiçbir loga/audit'e yazılmaz. **Tek istisna** geliştirme SMS göndericisidir (kodu konsola yazar; yalnızca Development/Testing).
* **Audit olayları (Technical):** `ActivationCompleted`, `LoginSucceeded`, `LoginFailed`, `AccountLocked`, `PinInvalidated`, `PasswordReset`, `RefreshTokenReuseDetected`, `Logout`.
* **SMS:** `ISmsSender` soyutlaması. Şimdilik yalnızca `DevelopmentConsoleSmsSender` (Development/Testing). Başka ortamda kayıtlı sender yoksa uygulama **açılmaz**; gerçek sağlayıcı Faz 5.
  SMS gönderme hatası istemciye yansıtılmaz (aksi halde hesabın varlığı sızar). Gerçek sağlayıcıda gönderim arka plana (Hangfire) alınmalı ki yanıt süresi eşleşen/eşleşmeyen için benzer kalsın.
* **Hata gövdesi (ProblemDetails):** `title` kısa sabit metin, kullanıcıya gösterilecek açıklama `detail`'de, makine okunur `code` uzantısı:
  `invalid_credentials`, `account_locked`, `otp_cooldown`, `rate_limited`, `invalid_code`, `weak_password`, `import_busy`, `import_conflict`, `validation_error`, `bad_request`.
* Süresi geçen/kullanılmış `OtpChallenges`, `LoginThrottles` ve `RefreshTokens` satırlarının temizliği (Hangfire periyodik iş) henüz yok; tablolar yavaş büyür.

### Bilinen ve kabul edilen riskler

* **Hesap kilitleme saldırısı:** bilinen bir TC'ye art arda yanlış PIN göndererek hesabı 15 dk kilitlemek (ve 3 kez tekrarlayarak PIN'ini geçersiz kılmak) mümkündür.
  CLAUDE.md kuralı gereği kabul edilen takas (PIN'in güvenliği deneme sınırına dayanır). Kurtarma yolu açıktır: OTP bekleme/saatlik sınırı artık (TC, telefon)
  çiftine bağlı olduğundan saldırgan kurbanın "PIN'imi unuttum" hakkını tüketemez; kurban kendi telefonuyla PIN'ini sıfırlayabilir.
* Telefon başına saatlik OTP sınırı (5): kurbanın telefon numarasını bilen biri aynı telefonla farklı TC'ler deneyerek o telefonun saatlik hakkını doldurabilir (en çok 1 saatlik gecikme).
* **PIN sıfırlamadan sonra eski access token 15 dk geçerli kalır** (JWT durumsuzdur). Refresh token'lar anında iptal edilir; pasif kullanıcının izinleri ise anında boşalır.
* Ters vekil (Caddy) arkasında gerçek istemci IP'si için `ForwardedHeaders` yapılandırması gerekir (Faz 7); aksi halde IP başına hız sınırı vekilin IP'sine uygulanır.
* Production CORS politikası, HSTS ve güvenlik başlıkları henüz yapılandırılmadı (Faz 7).
* **Rol yönetimi uç noktaları yazılırken (sonraki PR):** sunucu, Admin rolüne `IsFinancial` bir izin eklenmesini **reddetmelidir** (docs/roller-ve-izinler.md ilke 8). Şu an yalnızca katalog/varsayılan roller ve test bunu korur.

### Yapılandırma (production'da zorunlu olanlar)

| Anahtar | Zorunlu | Not |
| --- | --- | --- |
| `DataProtection__CertificatePath` + `DataProtection__CertificatePassword` | **evet** (Development/Testing dışında) | Anahtar halkasını şifreleyen `.pfx`; yoksa/dosya yoksa uygulama açılmaz. Parola yalnızca ortam değişkeniyle. Sertifika sonradan eklenirse eski şifresiz anahtarlar okunur kalır, yeni anahtarlar şifreli yazılır; eski anahtarı iptal edip TC'leri yeniden şifrelemek Faz 7 işidir |
| `Jwt__SigningKey` | **evet** (>= 32 karakter) | Boş/kısaysa uygulama açılmaz. Değişirse tüm access token'lar geçersiz olur (refresh token'lar etkilenmez) |
| `NationalId__HashKey` | **evet** (>= 32 karakter) | TC arama özeti + OTP/telefon özetleri için de kullanılır; değişirse OTP bekleyenler ve TC aramaları bozulur |
| ISmsSender kaydı | **evet** | Gerçek sağlayıcı yazılana dek production açılmaz (Faz 5) |
| `Bootstrap__Admin__*` | yalnızca ilk kurulumda | Admin yoksa oluşturulur (şifresiz) |
| `Bootstrap__Board__*` | yalnızca ilk kurulumda | Aktif Kurul üyesi yoksa oluşturulur (şifresiz, öneri/onaysız); Admin ile aynı TC/telefon olamaz |
| `DemoData__Enabled` | hayır | Production'da `true` olamaz (uygulama açılmaz); varsayılan `false` |
| `Auth__PhoneChange__PasswordResetHoldHours` | hayır | Telefon değişikliği sonrası "PIN'imi unuttum" bekleme süresi (saat); varsayılan 72 |
| `Jwt__Issuer/Audience`, `RateLimiting__Auth__*` | hayır | Varsayılanlar `appsettings.json`'dadır |

## Veritabanı ve migration

Yeni migration (backend klasöründen):

```bash
dotnet ef migrations add <Ad> --project src/KoopApp.Api --output-dir Infrastructure/Persistence/Migrations
```

`dotnet-ef` yüklü değilse: `dotnet tool install -g dotnet-ef`. Para alanları `decimal`'dir ve varsayılan olarak `numeric(18,2)` eşlenir.

## Testler

* **Birim testleri** (`tests/KoopApp.Api.Tests`, `KoopApp.Domain.Tests`): veritabanı gerektirmez.
* **Entegrasyon testleri** (`tests/KoopApp.Api.IntegrationTests`): gerçek PostgreSQL ister. Testcontainers'a henüz geçilmedi; ayrı bir
  test veritabanı kullanılır. Ortam değişkeni **zorunludur**; yoksa testler atlanmaz, **başarısız olur**.
  Veritabanı adı `_test` ile bitmelidir: testler başında veritabanını **siler** ve baştan migrate eder.

  ```bash
  # docker veritabanı çalışırken (cd docker && docker compose up -d). Veritabanını testler kendisi oluşturur;
  # elle oluşturmak isterseniz:
  docker exec koopapp-db psql -U koopapp -d koopapp -c "CREATE DATABASE koopapp_test"

  export KOOPAPP_TEST_DB="Host=localhost;Port=5433;Database=koopapp_test;Username=koopapp;Password=koopapp_dev"
  cd backend && dotnet test            # birim + entegrasyon
  ```

  PowerShell: `$env:KOOPAPP_TEST_DB = "Host=localhost;Port=5433;Database=koopapp_test;Username=koopapp;Password=koopapp_dev"`.
  Entegrasyon testleri **gerçek JWT** kullanır (`fixture.CreateClient(userId)` kullanıcı için gerçek token üretir); SMS `CapturingSmsSender` ile
  yakalanır, zamana bağlı kurallar `MutableTimeProvider` ile (gerçek bekleme yok) sınanır. Birim test projesindeki yetkilendirme testleri
  ise DB'siz olduğundan `X-Test-User` başlıklı `TestAuthHandler` kullanır.
