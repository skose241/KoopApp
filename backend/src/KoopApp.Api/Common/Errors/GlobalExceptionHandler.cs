using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace KoopApp.Api.Common.Errors;

/// <summary>
/// Tüm yakalanmamış hataları tek biçimde (RFC 7807 ProblemDetails) döndürür.
/// İstemci (web/mobil) her hatayı aynı şekilde işleyebilsin diye.
/// </summary>
public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    // RFC 7807 gereği hata gövdesi application/problem+json olarak işaretlenir.
    private const string ProblemJsonContentType = "application/problem+json";

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is ValidationException validationException)
        {
            // Doğrulama hatası beklenen bir durumdur: kullanıcıya alan bazlı mesaj, 400.
            var errors = validationException.Errors
                .GroupBy(e => e.PropertyName)
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            await httpContext.Response.WriteAsJsonAsync(
                new HttpValidationProblemDetails(errors)
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Doğrulama hatası",
                },
                options: null,
                contentType: ProblemJsonContentType,
                cancellationToken: cancellationToken);
            return true;
        }

        if (exception is BadRequestException badRequest)
        {
            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            await httpContext.Response.WriteAsJsonAsync(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Geçersiz istek",
                    Detail = badRequest.Message,
                },
                options: null,
                contentType: ProblemJsonContentType,
                cancellationToken: cancellationToken);
            return true;
        }

        // Beklenmeyen hata: ayrıntı yalnızca log'a yazılır, istemciye iç bilgi sızdırılmaz.
        logger.LogError(exception, "Yakalanmamış hata: {Path}", httpContext.Request.Path);

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsJsonAsync(
            new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "Beklenmeyen bir hata oluştu.",
            },
            options: null,
            contentType: ProblemJsonContentType,
            cancellationToken: cancellationToken);
        return true;
    }
}
