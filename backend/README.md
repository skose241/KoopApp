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
  `[AuditIgnore]` kullanın (ör. TC no eklendiğinde zorunlu).
* Denetlenen varlığın birincil anahtarı istemcide üretilen `Guid` olmalıdır (kayıt, SaveChanges'ten önce anahtarı bilmek ister).
* **Değiştirilemez:** `AuditLogs` üzerinde UPDATE/DELETE/TRUNCATE bir PostgreSQL tetikleyicisiyle reddedilir (migration'da).
  Kodda audit'i güncelleyen/silen bir yol yoktur ve eklenmemelidir. Not: tablo sahibi tetikleyiciyi kaldırabilir; production'da
  uygulama kullanıcısını tablo sahibi yapmayın (ayrı migration kullanıcısı kullanın).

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
