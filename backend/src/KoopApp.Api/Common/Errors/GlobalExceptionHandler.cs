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

            var problem = new HttpValidationProblemDetails(errors)
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Doğrulama hatası",
                Detail = validationException.Errors.First().ErrorMessage,
            };
            problem.Extensions["code"] = ApiErrorCodes.ValidationError;
            return await WriteAsync(httpContext, problem, cancellationToken);
        }

        if (exception is BadRequestException badRequest)
        {
            return await WriteAsync(httpContext,
                ApiProblem.Create(StatusCodes.Status400BadRequest, "Geçersiz istek", badRequest.Message, ApiErrorCodes.BadRequest), cancellationToken);
        }

        if (exception is ImportBusyException busy)
        {
            httpContext.Response.Headers.RetryAfter = "30";
            return await WriteAsync(httpContext,
                ApiProblem.Create(StatusCodes.Status429TooManyRequests, "İçe aktarma meşgul", busy.Message, ApiErrorCodes.ImportBusy, 30), cancellationToken);
        }

        if (exception is ImportConflictException conflict)
        {
            return await WriteAsync(httpContext,
                ApiProblem.Create(StatusCodes.Status409Conflict, "İçe aktarma çakışması", conflict.Message, ApiErrorCodes.ImportConflict), cancellationToken);
        }

        // Beklenmeyen hata: ayrıntı yalnızca log'a yazılır, istemciye iç bilgi sızdırılmaz.
        logger.LogError(exception, "Yakalanmamış hata: {Path}", httpContext.Request.Path);

        return await WriteAsync(httpContext,
            ApiProblem.Create(StatusCodes.Status500InternalServerError, "Sunucu hatası", "Beklenmeyen bir hata oluştu.", "server_error"), cancellationToken);
    }

    private static async ValueTask<bool> WriteAsync(HttpContext httpContext, ProblemDetails problem, CancellationToken cancellationToken)
    {
        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsJsonAsync(problem, problem.GetType(), options: null, contentType: ProblemJsonContentType, cancellationToken: cancellationToken);
        return true;
    }
}
