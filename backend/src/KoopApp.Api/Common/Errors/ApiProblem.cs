using Microsoft.AspNetCore.Mvc;

namespace KoopApp.Api.Common.Errors;

/// <summary>Makine okunur hata kodları (ProblemDetails "code" uzantısı). İstemci metne değil bu koda göre davranır.</summary>
public static class ApiErrorCodes
{
    public const string InvalidCredentials = "invalid_credentials";
    public const string AccountLocked = "account_locked";
    public const string OtpCooldown = "otp_cooldown";
    public const string RateLimited = "rate_limited";
    public const string InvalidCode = "invalid_code";
    public const string WeakPassword = "weak_password";
    public const string ImportBusy = "import_busy";
    public const string ImportConflict = "import_conflict";
    public const string ValidationError = "validation_error";
    public const string BadRequest = "bad_request";

    // Kullanıcı/rol yönetimi
    public const string NotFound = "not_found";
    public const string NationalIdInUse = "national_id_in_use";
    public const string PhoneInUse = "phone_in_use";
    public const string PhoneUnchanged = "phone_unchanged";
    public const string AdminFinancialConflict = "admin_financial_conflict";
    public const string LastAdmin = "last_admin";
    public const string RoleAlreadyAssigned = "role_already_assigned";
    public const string RoleNotAssigned = "role_not_assigned";
    public const string ProposalExists = "proposal_exists";
    public const string ProposalNotPending = "proposal_not_pending";
    public const string RoleUnassignable = "role_unassignable";
    public const string NoNationalId = "no_national_id";
    public const string SmsUnavailable = "sms_unavailable";

    // Ürün, fiyat, sözleşme (Faz 2)
    public const string ProductCodeInUse = "product_code_in_use";
    public const string MilkProductFixed = "milk_product_fixed";
    public const string PriceExists = "price_exists";
    public const string PriceAlreadyCancelled = "price_already_cancelled";
    public const string SupplierInUse = "supplier_in_use";
    public const string SupplierNameInUse = "supplier_name_in_use";

    // Süt kayıtları (Faz 2). Toplu kayıtta satır bazında da bu kodlar döner.
    public const string MilkRecordNotFound = "milk_record_not_found";
    public const string MilkEditNotOwner = "milk_edit_not_owner";
    public const string MilkEditDayPassed = "milk_edit_day_passed";
    public const string PeriodLocked = "period_locked";
    public const string MilkMemberNotFound = "member_not_found";
}

/// <summary>
/// Tek biçimli hata gövdesi: <c>title</c> kısa sabit metin, kullanıcıya gösterilecek açıklama <c>detail</c>'de, ayırt edici <c>code</c> uzantısı.
/// </summary>
public static class ApiProblem
{
    public static ProblemDetails Create(int status, string title, string detail, string? code = null, int? retryAfterSeconds = null)
    {
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail };
        if (code is not null)
        {
            problem.Extensions["code"] = code;
        }

        if (retryAfterSeconds is not null)
        {
            problem.Extensions["retryAfterSeconds"] = retryAfterSeconds;
        }

        return problem;
    }

    public static IResult Result(int status, string title, string detail, string? code = null, int? retryAfterSeconds = null)
        => new ProblemResult(Create(status, title, detail, code, retryAfterSeconds), retryAfterSeconds);

    private sealed class ProblemResult(ProblemDetails problem, int? retryAfterSeconds) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            if (retryAfterSeconds is { } seconds)
            {
                httpContext.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
            return httpContext.Response.WriteAsJsonAsync(problem, problem.GetType(), options: null, contentType: "application/problem+json");
        }
    }
}

/// <summary>Başka bir içe aktarma/önizleme işleniyor (eşzamanlılık sınırı dolu). 429 + import_busy.</summary>
public sealed class ImportBusyException() : Exception("Şu anda başka bir içe aktarma işleniyor, biraz sonra tekrar deneyin.");

/// <summary>Eşzamanlı içe aktarma benzersiz indeks çakışması yarattı. 409 + import_conflict.</summary>
public sealed class ImportConflictException() : Exception("Aynı anda yapılan başka bir içe aktarma ile çakıştı. Önizlemeyi yenileyip tekrar deneyin.");
