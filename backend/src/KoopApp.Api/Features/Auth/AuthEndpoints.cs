using KoopApp.Api.Common.Cqrs;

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

        group.MapPost("/login", async (LoginRequest r, ICommandHandler<LoginCommand, AuthResult<AuthSessionResponse>> h, CancellationToken ct) =>
                ToSession(await h.HandleAsync(new LoginCommand(r.NationalId, r.Password), ct)))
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
        return result.Failure == AuthFailure.RateLimited
            ? RateLimited(result.RetryAfter)
            : Results.Accepted(value: new OtpRequestAccepted(AcceptedMessage));
    }

    private static async Task<IResult> VerifyAsync(
        OtpPurpose purpose, VerifyOtpRequest r, ICommandHandler<VerifyOtpCommand, AuthResult<PasswordSetupTokenResponse>> handler, CancellationToken ct)
    {
        var result = await handler.HandleAsync(new VerifyOtpCommand(purpose, r.NationalId, r.PhoneNumber, r.Code), ct);
        return result.Succeeded
            ? Results.Ok(result.Value)
            : Problem(StatusCodes.Status400BadRequest, "Doğrulama kodu hatalı ya da süresi dolmuş.");
    }

    private static IResult ToSession(AuthResult<AuthSessionResponse> result) => result.Failure switch
    {
        AuthFailure.None => Results.Ok(result.Value),
        AuthFailure.InvalidCode => Problem(StatusCodes.Status400BadRequest, "Doğrulama kodu ya da jeton hatalı ya da süresi dolmuş."),
        AuthFailure.PasswordRejected => Problem(StatusCodes.Status400BadRequest, string.Join(" ", result.Errors ?? [])),
        AuthFailure.LockedOut => Problem(StatusCodes.Status429TooManyRequests, "Çok fazla hatalı şifre girildi. 15 dakika sonra tekrar deneyin."),
        AuthFailure.PinResetRequired => Problem(StatusCodes.Status403Forbidden,
            "Şifreniz güvenlik nedeniyle geçersiz kılındı. 'Şifremi unuttum' ile SMS kodu alarak yeni şifre belirleyin."),
        // Neden tek mesaj: TC yok / şifre yanlış / hesap pasif / aktive edilmemiş ayırt edilmez (kullanıcı numaralandırma).
        _ => Problem(StatusCodes.Status401Unauthorized, "TC kimlik no ya da şifre hatalı."),
    };

    private static IResult RateLimited(TimeSpan? retryAfter)
    {
        var seconds = (int)Math.Ceiling((retryAfter ?? TimeSpan.FromSeconds(60)).TotalSeconds);
        return Results.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Çok sık istek",
            detail: "Çok sık kod istediniz. Lütfen biraz bekleyip tekrar deneyin.",
            extensions: new Dictionary<string, object?> { ["retryAfterSeconds"] = seconds },
            instance: null).WithRetryAfter(seconds);
    }

    private static IResult Problem(int status, string detail) => Results.Problem(statusCode: status, title: detail);

    private static IResult WithRetryAfter(this IResult inner, int seconds) => new RetryAfterResult(inner, seconds);

    private sealed class RetryAfterResult(IResult inner, int seconds) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.Headers.RetryAfter = seconds.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
            return inner.ExecuteAsync(httpContext);
        }
    }
}
