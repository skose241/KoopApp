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
  İzinler JWT'ye gömülmez; JWT yalnızca kullanıcı kimliğini (`NameIdentifier`/`sub`) taşıyacak, izinler her istekte buradan çözülecek.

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
  Giriş/OTP akışı sonraki işte gelecek.
* Sınırlar: yalnızca `.xlsx`, en fazla 5 MB, en fazla 5.000 satır. Dosya düzeyindeki sorunlar (okunamayan dosya, eksik başlık, çok satır) `400`.
* **Senkron çalışır** (üye listesi küçüktür). Hangfire, büyük geçmiş veri aktarımı (süt kayıtları vb.) için sonraya bırakıldı.
* Audit: üyeler/kullanıcılar/açılış bakiyeleri normal audit kaydı alır (kim yaptı dahil; açılış bakiyesi **Financial**); ayrıca özet
  için özel olay `MembersImported` (yalnızca sayılar) yazılır. Özel olay yazmak için `IAuditEvents.Record(...)` kullanılır.
* **Geliştirme bayrağı** `MemberImport:ValidateNationalIdChecksum`: `appsettings.json`'da `true`; `appsettings.Development.json`'da `false`,
  çünkü örnek veri algoritmaya uymayan sahte TC içerir. `false` iken kontrol hanesi hatası **uyarı** olur ve satır alınır; 11 hane/rakam
  hataları her zaman hatadır. **Production'da `false` ise uygulama açılmaz.**

### Üye uç noktaları

* `GET /api/members?search=&page=&pageSize=` ve `GET /api/members/{id}`: `Members.Records.View.All` varsa tam görünüm (TC maskeli, telefon,
  mahalle, hesap durumu, aktiflik); yalnızca `Members.Records.View.Basic` varsa sadece `id`, `memberCode`, `fullName` (kasiyer TC/telefon görmez);
  ikisi de yoksa `403`. Diğer alanlar basit görünümde JSON'a hiç yazılmaz.
* `GET /api/members/me` (`Members.Records.View.Own`): kendi üye kaydı; üye kaydı yoksa `404`.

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
  Testlerde kimlik doğrulama `X-Test-User` başlığıyla simüle edilir (`TestAuthHandler`); gerçek JWT şeması sonraki işte gelecek.
