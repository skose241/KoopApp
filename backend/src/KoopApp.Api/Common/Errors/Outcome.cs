namespace KoopApp.Api.Common.Errors;

/// <summary>Beklenen iş kuralı ihlali: HTTP durumu + makine kodu + kullanıcıya gösterilecek Türkçe mesaj (kişisel veri içermez).</summary>
public sealed record ApiFailure(int Status, string Title, string Detail, string Code)
{
    public static ApiFailure NotFound(string detail) => new(StatusCodes.Status404NotFound, "Bulunamadı", detail, ApiErrorCodes.NotFound);
    public static ApiFailure NotFound(string detail, string code) => new(StatusCodes.Status404NotFound, "Bulunamadı", detail, code);

    public static ApiFailure Conflict(string detail, string code) => new(StatusCodes.Status409Conflict, "Çakışma", detail, code);

    public static ApiFailure Forbidden(string detail, string code) => new(StatusCodes.Status403Forbidden, "Bu işlem için yetkiniz yok", detail, code);

    public static ApiFailure BadRequest(string detail, string code) => new(StatusCodes.Status400BadRequest, "Geçersiz istek", detail, code);
}

/// <summary>
/// İş kuralı sonucu (istisna değil): kural ihlali beklenen bir durumdur, 4xx'e çevrilir ve log'a hata olarak yazılmaz.
/// </summary>
public sealed record Outcome<T>(T? Value, ApiFailure? Failure = null)
{
    public bool Succeeded => Failure is null;

    public static Outcome<T> Ok(T value) => new(value);

    public static Outcome<T> Fail(ApiFailure failure) => new(default, failure);

    public IResult ToHttp(Func<T, IResult> onSuccess)
        => Failure is { } f ? ApiProblem.Result(f.Status, f.Title, f.Detail, f.Code) : onSuccess(Value!);
}
