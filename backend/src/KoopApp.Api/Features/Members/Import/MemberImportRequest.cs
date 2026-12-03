using System.Globalization;
using FluentValidation;

namespace KoopApp.Api.Features.Members.Import;

/// <summary>Önizleme ve içe aktarma isteklerinin ortak alanları.</summary>
public interface IMemberImportRequest
{
    /// <summary>Yüklenen dosyanın akışı. Sahipliği endpoint'tedir (orada kapatılır).</summary>
    Stream Content { get; }

    string FileName { get; }

    long Length { get; }

    /// <summary>yyyy-MM, ör. 2026-11.</summary>
    string OpeningBalancePeriod { get; }
}

internal static class MemberImportPeriod
{
    public static bool TryParse(string? text, out DateOnly firstDayOfMonth)
    {
        firstDayOfMonth = default;
        if (string.IsNullOrWhiteSpace(text) || !DateTime.TryParseExact(text.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        if (parsed.Year is < 2000 or > 2100)
        {
            return false;
        }

        firstDayOfMonth = new DateOnly(parsed.Year, parsed.Month, 1);
        return true;
    }
}

/// <summary>Dosya ve dönem kuralları (satır içi kontroller analizde yapılır).</summary>
public abstract class MemberImportRequestValidator<T> : AbstractValidator<T> where T : IMemberImportRequest
{
    protected MemberImportRequestValidator()
    {
        RuleFor(x => x.FileName)
            .Must(name => name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Yalnızca .xlsx dosyaları kabul edilir.");

        RuleFor(x => x.Length)
            .GreaterThan(0).WithMessage("Dosya boş.")
            .LessThanOrEqualTo(MemberImportOptions.MaxFileBytes).WithMessage("Dosya en fazla 5 MB olabilir.");

        RuleFor(x => x.OpeningBalancePeriod)
            .Must(p => MemberImportPeriod.TryParse(p, out _))
            .WithMessage("Dönem yyyy-MM biçiminde olmalı (ör. 2026-11).");
    }
}
