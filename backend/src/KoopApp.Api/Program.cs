using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using System.Threading.RateLimiting;
using KoopApp.Api.Features.Access;
using KoopApp.Api.Features.Auth;
using KoopApp.Api.Infrastructure.OpenApi;
using KoopApp.Api.Infrastructure.Sms;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using KoopApp.Api.Features.Me;
using KoopApp.Api.Features.Members;
using KoopApp.Api.Features.Milk;
using KoopApp.Api.Features.Pricing;
using KoopApp.Api.Features.Users;
using KoopApp.Api.Features.Members.Import;
using KoopApp.Api.Features.System;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Serilog: seviye/çıktı ayarları appsettings'ten okunur, kodda değiştirmeye gerek kalmaz.
builder.Services.AddSerilog((services, loggerConfiguration) => loggerConfiguration
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services));

// Hosted service'ler kayıt sırasıyla başlar; bu iki kayıt dosyanın EN BAŞINDA durmalı:
//  * SecurityStartupCheck eksik yapılandırmada (ör. TC hash anahtarı) uygulamanın açılmasını engeller.
//  * DatabaseInitializer (migration), Data Protection'ın anahtar okuma servisinden ÖNCE çalışmalı; Identity de Data Protection'ı
//    kendiliğinden eklediği için sıra değişirse boş veritabanında DataProtectionKeys tablosu henüz yokken okuma hatası loglanır.
builder.Services.AddHostedService<SecurityStartupCheck>();
builder.Services.AddHostedService<DatabaseInitializer>();

// Interceptor'lar DbContext ile aynı kapsamda (scope) oluşur: audit, isteğin kullanıcısını/"kimin adına" bilgisini görebilsin.
builder.Services.AddScoped<AuditSaveChangesInterceptor>();
builder.Services.AddScoped<PermissionCacheInvalidationInterceptor>();

// Bağlantı dizesi çağrı anında (lazy) okunur; böylece testler yapılandırmayı geçersiz kılabilir.
builder.Services.AddDbContext<KoopAppDbContext>((services, options) => options
    .UseNpgsql(services.GetRequiredService<IConfiguration>().GetConnectionString("Default"))
    .AddInterceptors(
        services.GetRequiredService<AuditSaveChangesInterceptor>(),
        services.GetRequiredService<PermissionCacheInvalidationInterceptor>()));

// Identity: depolama, yöneticiler (UserManager/RoleManager), şifre özetleme ve kilitleme. Oturum JWT ile (aşağıda), cookie yok.
builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        // Şifre = tam 6 haneli rakam (PIN); asıl kurallar PasswordPolicyValidator'da. Karmaşıklık şartları kapalı: PIN zaten yalnızca rakamdır.
        options.Password.RequiredLength = AuthPolicy.PinLength;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequiredUniqueChars = 1;

        // 5 yanlış şifre -> 15 dk kilit (3 ardışık kilitten sonraki PIN geçersizleştirme Login handler'ında).
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = AuthPolicy.MaxFailedPasswordAttempts;
        options.Lockout.DefaultLockoutTimeSpan = AuthPolicy.LockoutDuration;
    })
    .AddRoles<ApplicationRole>()
    .AddEntityFrameworkStores<KoopAppDbContext>()
    .AddPasswordValidator<PasswordPolicyValidator>();

// Yetkilendirme: izin tabanlı. Rol adıyla kontrol YOK; endpoint'ler .RequirePermission(...) kullanır.
builder.Services.AddMemoryCache();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<PermissionCache>();
builder.Services.AddScoped<IPermissionService, PermissionService>();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<IActingOnBehalfOf, ActingOnBehalfOf>();
builder.Services.AddScoped<IdentitySeeder>();
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
builder.Services.AddScoped<IAuthorizationHandler, AnyPermissionAuthorizationHandler>();
builder.Services.AddAuthorization();

// Kimlik doğrulama: JWT Bearer (kısa ömürlü access token) + veritabanında özetlenmiş refresh token (Features/Auth).
builder.Services.AddOptions<JwtOptions>().BindConfiguration(JwtOptions.SectionName);
builder.Services.AddOptions<AuthRateLimitOptions>().BindConfiguration(AuthRateLimitOptions.SectionName);
builder.Services.AddSingleton(TimeProvider.System); // testler zamana bağlı kuralları (OTP süresi, bekleme) sahte saatle sınasın
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
// Ayarlar tembel okunur (yapılandırma testlerde geçersiz kılınabilsin; anahtar yoksa açılışta SecurityStartupCheck durdurur).
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>, TimeProvider>((options, jwt, time) => JwtBearerSetup.Configure(options, jwt.Value, time));
builder.Services.AddSingleton<IAccessTokenService, AccessTokenService>();
builder.Services.AddScoped<IAuthSessionIssuer, AuthSessionIssuer>();
builder.Services.AddScoped<ILoginThrottle, LoginThrottleService>();
builder.Services.AddSingleton<IClientIpResolver, RemoteAddressClientIpResolver>();
builder.Services.AddSingleton<IKeyedHasher, KeyedHasher>();
builder.Services.AddScoped<BootstrapAdminSeeder>();
builder.Services.AddOptions<BootstrapAdminOptions>().BindConfiguration(BootstrapAdminOptions.SectionName);
builder.Services.AddScoped<BootstrapBoardSeeder>();
builder.Services.AddOptions<BootstrapBoardOptions>().BindConfiguration(BootstrapBoardOptions.SectionName);
builder.Services.AddScoped<KoopApp.Api.Infrastructure.Persistence.Demo.DemoDataSeeder>();
builder.Services.AddOptions<KoopApp.Api.Infrastructure.Persistence.Demo.DemoDataOptions>().BindConfiguration(KoopApp.Api.Infrastructure.Persistence.Demo.DemoDataOptions.SectionName);

// SMS: gerçek sağlayıcı Faz 5'te. Şimdilik yalnızca geliştirme/test konsol göndericisi; diğer ortamlarda hiçbiri kayıtlı değilse
// uygulama AÇILMAZ (SecurityStartupCheck) — OTP'nin sessizce hiç gitmemesi daha kötüdür.
if (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddSingleton<ISmsSender, DevelopmentConsoleSmsSender>();
}

// Auth uç noktaları için IP başına sabit pencere sınırı (deneme/SMS kötüye kullanımını kısıtlar).
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(AuthEndpoints.RateLimitPolicy, httpContext =>
    {
        var limits = httpContext.RequestServices.GetRequiredService<IOptions<AuthRateLimitOptions>>().Value;
        // Not: ters vekil (Caddy) arkasında RemoteIpAddress vekilin adresi olur; ForwardedHeaders yapılandırması Faz 7'de (README).
        return RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limits.PermitLimit,
                Window = TimeSpan.FromSeconds(limits.WindowSeconds),
                QueueLimit = 0,
            });
    });
    options.OnRejected = async (context, cancellationToken) =>
    {
        var seconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? (int)retryAfter.TotalSeconds : 60;
        await ApiProblem.Result(StatusCodes.Status429TooManyRequests, "Çok sık istek",
                "Çok fazla istek gönderdiniz. Lütfen biraz bekleyip tekrar deneyin.", ApiErrorCodes.RateLimited, seconds)
            .ExecuteAsync(context.HttpContext);
    };
});

// KVKK: TC şifreleme (Data Protection; anahtar halkası veritabanında kalıcı) ve arama hash'i.
// DİKKAT: Data Protection anahtarları (tablo DataProtectionKeys) kaybolursa şifreli TC'ler ÇÖZÜLEMEZ; yedekleri bkz. backend/README.md.
var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("KoopApp"); // anahtar halkası uygulama adına bağlı; değişirse mevcut şifreli veri okunamaz
// Derleme sırasında OpenAPI üretilirken (GetDocument.Insider) veritabanı yoktur/kullanılmaz; anahtar okuma hatası loglarını önlemek için atlanır.
if (System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name != "GetDocument.Insider")
{
    dataProtection.PersistKeysToDbContext<KoopAppDbContext>();
    // Anahtar halkası sertifikayla şifrelenir (yapılandırıldıysa). Development/Testing dışında zorunlu: bkz. SecurityStartupCheck.
    var certificateOptions = new DataProtectionCertificateOptions();
    builder.Configuration.GetSection(DataProtectionCertificateOptions.SectionName).Bind(certificateOptions);
    dataProtection.ApplyCertificateProtection(certificateOptions);
}
builder.Services.AddOptions<PhoneChangeOptions>().BindConfiguration(PhoneChangeOptions.SectionName);
builder.Services.AddOptions<NationalIdOptions>().BindConfiguration(NationalIdOptions.SectionName);
builder.Services.AddOptions<MemberImportOptions>().BindConfiguration(MemberImportOptions.SectionName);
builder.Services.AddSingleton<INationalIdProtector, NationalIdProtector>();
builder.Services.AddScoped<IAuditEvents, AuditEvents>();
builder.Services.AddScoped<IMilkPeriodLock, NoMilkPeriodLock>(); // Faz 3'te hakediş kilidiyle değişir
builder.Services.AddScoped<ICurrentMember, CurrentMember>();
builder.Services.AddScoped<MemberImportAnalyzer>();
builder.Services.AddScoped<KoopApp.Api.Features.Pricing.Import.PriceImportAnalyzer>();
builder.Services.AddScoped<KoopApp.Api.Features.Milk.Import.MilkImportAnalyzer>();
builder.Services.AddSingleton<ImportGate>(); // uygulama genelinde eşzamanlı içe aktarma sınırı

builder.Services.AddCqrs(typeof(Program).Assembly);

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

// Sayılar yalnızca JSON sayısı olarak kabul/üretilir. Varsayılan (web) ayarı "12" gibi metin sayılarını da okur ve OpenAPI'de
// tamsayıları "integer | string" gösterir; bu, Orval'in ürettiği istemci/zod tiplerini bozar.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict);

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
    options.AddOperationTransformer<BearerSecuritySchemeTransformer>();
});

// CORS: yalnızca geliştirmede Vite dev sunucusuna izin. Canlı için ayrıca yapılandırılacak.
const string DevCorsPolicy = "DevCors";
builder.Services.AddCors(options => options.AddPolicy(DevCorsPolicy, policy => policy
    .WithOrigins("http://localhost:5173")
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

// SIRA ÖNEMLİ: istek günlüğü DIŞTA, hata yöneticisi İÇTE. Beklenen hatalar (doğrulama 400 vb.) hata yöneticisince yanıta çevrilir ve günlükçüye
// istisna olarak ulaşmaz; böylece 4xx istekler ERR + stack trace değil, Information olarak yazılır. Beklenmeyen hatanın stack trace'i
// GlobalExceptionHandler'da bir kez loglanır.
app.UseSerilogRequestLogging();
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseCors(DevCorsPolicy);
    app.MapOpenApi();            // /openapi/v1.json
    app.MapScalarApiReference(); // /scalar/v1
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapSystemEndpoints();
app.MapAccessEndpoints();
app.MapMeEndpoints();
app.MapMembersEndpoints();
app.MapUsersEndpoints();
app.MapPricingEndpoints();
app.MapMilkEndpoints();

app.Run();

// WebApplicationFactory tabanlı testlerin Program tipine erişebilmesi için.
public partial class Program;
