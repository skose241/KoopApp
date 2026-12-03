using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Infrastructure.Security;

namespace KoopApp.Api.Features.Auth;

public sealed record StartOtpRequest(string NationalId, string PhoneNumber);

public sealed record VerifyOtpRequest(string NationalId, string PhoneNumber, string Code);

public sealed record SetPasswordRequest(string PasswordSetupToken, string NewPassword);

public sealed record LoginRequest(string NationalId, string Password);

public sealed record RefreshRequest(string RefreshToken);

public sealed record LogoutRequest(string RefreshToken);

/// <summary>Aktivasyon/sıfırlama başlatma yanıtı. Hesap eşleşse de eşleşmese de AYNI metin döner.</summary>
public sealed record OtpRequestAccepted(string Message);

public static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";

    private const string AcceptedMessage = "Bilgiler doğruysa telefonunuza doğrulama kodu SMS ile gönderildi.";

    // Uç noktaları ayrı yollar olarak tutmak (activation/* ve password-reset/*) kasıtlı: istemci niyeti açıkça söyler, OTP amacı
    // (aktivasyon mu sıfırlama mı) istemci girdisine değil yola bağlıdır ve OpenAPI'de iki akış ayrı okunur.
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        // Hepsi anonimdir (henüz kimlik yok) ve IP başına hız sınırına tabidir.
        var group = app.MapGroup("/api/auth").WithTags("Auth").AllowAnonymous().RequireRateLimiting(RateLimitPolicy);

        group.MapPost("/activation/start", (StartOtpRequest r, ICommandHandler<StartOtpCommand, AuthResult<bool>> h, CancellationToken ct)
                => StartAsync(OtpPurpose.Activation, r, h, ct))
            .WithName("StartActivation").WithSummary("İlk giriş: TC + telefon ile SMS kodu iste.")
            .Produces<OtpRequestAccepted>(StatusCodes.Status202Accepted)
            .Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status429TooManyRequests);

        group.MapPost("/activation/verify", (VerifyOtpRequest r, ICommandHandler<VerifyOtpCommand, AuthResult<PasswordSetupTokenResponse>> h, CancellationToken ct)
                => VerifyAsync(OtpPurpose.Activation, r, h, ct))
            .WithName("VerifyActivation").WithSummary("SMS kodunu doğrula; şifre belirleme jetonu al.")
            .Produces<PasswordSetupTokenResponse>().Produces(StatusCodes.Status400BadRequest);

        group.MapPost("/password-reset/start", (StartOtpRequest r, ICommandHandler<StartOtpCommand, AuthResult<bool>> h, CancellationToken ct)
                => StartAsync(OtpPurpose.PasswordReset, r, h, ct))
            .WithName("StartPasswordReset").WithSummary("Şifremi unuttum: TC + telefon ile SMS kodu iste.")
            .Produces<OtpRequestAccepted>(StatusCodes.Status202Accepted)
            .Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status429TooManyRequests);

        group.MapPost("/password-reset/verify", (VerifyOtpRequest r, ICommandHandler<VerifyOtpCommand, AuthResult<PasswordSetupTokenResponse>> h, CancellationToken ct)
                => VerifyAsync(OtpPurpose.PasswordReset, r, h, ct))
            .WithName("VerifyPasswordReset").WithSummary("SMS kodunu doğrula; şifre belirleme jetonu al.")
            .Produces<PasswordSetupTokenResponse>().Produces(StatusCodes.Status400BadRequest);

        // Hem aktivasyon hem sıfırlama için: hangisi olduğu jetonun kendisinden bellidir.
        group.MapPost("/password/set", async (SetPasswordRequest r, ICommandHandler<SetPasswordCommand, AuthResult<AuthSessionResponse>> h, CancellationToken ct) =>
                ToSession(await h.HandleAsync(new SetPasswordCommand(r.PasswordSetupToken, r.NewPassword), ct)))
            .WithName("SetPassword").WithSummary("Şifre belirleme jetonu ile yeni 6 haneli şifreyi kaydet; oturum açılır.")
            .Produces<AuthSessionResponse>().Produces(StatusCodes.Status400BadRequest);

        group.MapPost("/login", async (LoginRequest r, HttpContext http, IClientIpResolver ip,
                ICommandHandler<LoginCommand, AuthResult<AuthSessionResponse>> h, CancellationToken ct) =>
                ToSession(await h.HandleAsync(new LoginCommand(r.NationalId, r.Password, ip.Resolve(http)), ct)))
            .WithName("Login").WithSummary("TC + şifre ile giriş.")
            .Produces<AuthSessionResponse>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden).Produces(StatusCodes.Status429TooManyRequests);

        group.MapPost("/refresh", async (RefreshRequest r, ICommandHandler<RefreshCommand, AuthResult<AuthSessionResponse>> h, CancellationToken ct) =>
                ToSession(await h.HandleAsync(new RefreshCommand(r.RefreshToken), ct)))
            .WithName("RefreshToken").WithSummary("Refresh token ile yeni access + refresh token al (eskisi geçersiz olur).")
            .Produces<AuthSessionResponse>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status401Unauthorized);

        group.MapPost("/logout", async (LogoutRequest r, ICommandHandler<LogoutCommand, bool> h, CancellationToken ct) =>
            {
                await h.HandleAsync(new LogoutCommand(r.RefreshToken), ct);
                return Results.NoContent();
            })
            .WithName("Logout").WithSummary("Oturumu kapat (refresh token iptal).")
            .Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status400BadRequest);

        return app;
    }

    private static async Task<IResult> StartAsync(
        OtpPurpose purpose, StartOtpRequest r, ICommandHandler<StartOtpCommand, AuthResult<bool>> handler, CancellationToken ct)
    {
        var result = await handler.HandleAsync(new StartOtpCommand(purpose, r.NationalId, r.PhoneNumber), ct);
        return result.Failure switch
        {
            AuthFailure.OtpCooldown => RateLimited(result.RetryAfter, ApiErrorCodes.OtpCooldown, "Yeni kod için lütfen biraz bekleyin."),
            AuthFailure.RateLimited => RateLimited(result.RetryAfter, ApiErrorCodes.RateLimited, "Çok fazla kod istediniz. Lütfen biraz bekleyip tekrar deneyin."),
            _ => Results.Accepted(value: new OtpRequestAccepted(AcceptedMessage)),
        };
    }

    private static async Task<IResult> VerifyAsync(
        OtpPurpose purpose, VerifyOtpRequest r, ICommandHandler<VerifyOtpCommand, AuthResult<PasswordSetupTokenResponse>> handler, CancellationToken ct)
    {
        var result = await handler.HandleAsync(new VerifyOtpCommand(purpose, r.NationalId, r.PhoneNumber, r.Code), ct);
        return result.Succeeded
            ? Results.Ok(result.Value)
            : InvalidCode();
    }

    private static IResult InvalidCode() => ApiProblem.Result(StatusCodes.Status400BadRequest, "Doğrulama başarısız",
        "Doğrulama kodu hatalı ya da süresi dolmuş. Yeni bir kod isteyebilirsiniz.", ApiErrorCodes.InvalidCode);

    private static IResult ToSession(AuthResult<AuthSessionResponse> result) => result.Failure switch
    {
        AuthFailure.None => Results.Ok(result.Value),
        AuthFailure.InvalidCode => InvalidCode(),
        AuthFailure.PasswordRejected => ApiProblem.Result(StatusCodes.Status400BadRequest, "Şifre kabul edilmedi",
            string.Join(" ", result.Errors ?? []), ApiErrorCodes.WeakPassword),
        // Kilit mesajı var olan ve olmayan TC için BİREBİR aynıdır (numaralandırma yok).
        AuthFailure.LockedOut => ApiProblem.Result(StatusCodes.Status429TooManyRequests, "Hesap kilitli",
            "Çok fazla hatalı deneme yapıldı. Bir süre sonra tekrar deneyin ya da 'PIN'imi unuttum'u kullanın.", ApiErrorCodes.AccountLocked,
            (int)Math.Ceiling((result.RetryAfter ?? AuthPolicy.LockoutDuration).TotalSeconds)),
        // Neden tek mesaj: TC yok / PIN yanlış / hesap pasif / aktive edilmemiş / PIN'i geçersiz ayırt edilmez (kullanıcı numaralandırma).
        _ => ApiProblem.Result(StatusCodes.Status401Unauthorized, "Giriş başarısız",
            "TC kimlik no ya da PIN hatalı. PIN'inizi hatırlamıyorsanız ya da hesabınız kilitlendiyse 'PIN'imi unuttum'u kullanın.",
            ApiErrorCodes.InvalidCredentials),
    };

    private static IResult RateLimited(TimeSpan? retryAfter, string code, string detail)
    {
        var seconds = (int)Math.Ceiling((retryAfter ?? TimeSpan.FromSeconds(60)).TotalSeconds);
        return ApiProblem.Result(StatusCodes.Status429TooManyRequests, "Çok sık istek", detail, code, seconds);
    }
}
