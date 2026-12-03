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
4. Testleri çalıştırın (veritabanı gerektirmez):
   ```bash
   cd backend && dotnet test
   ```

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
      Infrastructure/Persistence/   KoopAppDbContext
  tests/
    KoopApp.Domain.Tests/
    KoopApp.Api.Tests/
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
