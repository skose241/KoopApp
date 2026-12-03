using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Features.Access;
using KoopApp.Api.Features.Me;
using KoopApp.Api.Features.System;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Serilog: seviye/çıktı ayarları appsettings'ten okunur, kodda değiştirmeye gerek kalmaz.
builder.Services.AddSerilog((services, loggerConfiguration) => loggerConfiguration
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services));

// Interceptor'lar DbContext ile aynı kapsamda (scope) oluşur: audit, isteğin kullanıcısını/"kimin adına" bilgisini görebilsin.
builder.Services.AddScoped<AuditSaveChangesInterceptor>();
builder.Services.AddScoped<PermissionCacheInvalidationInterceptor>();

// Bağlantı dizesi çağrı anında (lazy) okunur; böylece testler yapılandırmayı geçersiz kılabilir.
builder.Services.AddDbContext<KoopAppDbContext>((services, options) => options
    .UseNpgsql(services.GetRequiredService<IConfiguration>().GetConnectionString("Default"))
    .AddInterceptors(
        services.GetRequiredService<AuditSaveChangesInterceptor>(),
        services.GetRequiredService<PermissionCacheInvalidationInterceptor>()));

// Identity: yalnızca depolama ve yöneticiler (UserManager/RoleManager). Giriş akışı (TC+telefon+OTP, JWT) sonraki işte gelecek.
builder.Services.AddIdentityCore<ApplicationUser>()
    .AddRoles<ApplicationRole>()
    .AddEntityFrameworkStores<KoopAppDbContext>();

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
builder.Services.AddAuthorization();

// TODO(JWT işi): Aşağıdaki geçici şema JwtBearer (+ refresh token akışı) ile değiştirilecek.
// Şimdilik hiçbir istek kimlik doğrulanmış sayılmaz: korumalı uçlar 401 döner.
builder.Services.AddAuthentication(PlaceholderAuthenticationHandler.SchemeName)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, PlaceholderAuthenticationHandler>(
        PlaceholderAuthenticationHandler.SchemeName, _ => { });

builder.Services.AddHostedService<DatabaseInitializer>();

builder.Services.AddCqrs(typeof(Program).Assembly);

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddOpenApi();

// CORS: yalnızca geliştirmede Vite dev sunucusuna izin. Canlı için ayrıca yapılandırılacak.
const string DevCorsPolicy = "DevCors";
builder.Services.AddCors(options => options.AddPolicy(DevCorsPolicy, policy => policy
    .WithOrigins("http://localhost:5173")
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseSerilogRequestLogging();

if (app.Environment.IsDevelopment())
{
    app.UseCors(DevCorsPolicy);
    app.MapOpenApi();            // /openapi/v1.json
    app.MapScalarApiReference(); // /scalar/v1
}

app.UseAuthentication();
app.UseAuthorization();

app.MapSystemEndpoints();
app.MapAccessEndpoints();
app.MapMeEndpoints();

app.Run();

// WebApplicationFactory tabanlı testlerin Program tipine erişebilmesi için.
public partial class Program;
