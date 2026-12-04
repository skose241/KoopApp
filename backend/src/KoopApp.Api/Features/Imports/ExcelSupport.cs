using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using FluentValidation;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Features.Members.Import;

namespace KoopApp.Api.Features.Imports;

/// <summary>Excel yükleme isteklerinin ortak alanları (fiyat ve süt içe aktarma; üye içe aktarmanın dönem alanı yoktur burada).</summary>
public interface IXlsxUpload
{
    /// <summary>Yüklenen dosyanın akışı. Sahipliği endpoint'tedir (orada kapatılır).</summary>
    Stream Content { get; }

    string FileName { get; }

    long Length { get; }
}

/// <summary>Dosya türü ve boyutu: üye içe aktarmayla AYNI sınırlar (yalnızca .xlsx, en fazla 5 MB).</summary>
public abstract class XlsxUploadValidator<T> : AbstractValidator<T> where T : IXlsxUpload
{
    protected XlsxUploadValidator()
    {
        RuleFor(x => x.FileName).Must(name => name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Yalnızca .xlsx dosyaları kabul edilir.");
        RuleFor(x => x.Length)
            .GreaterThan(0).WithMessage("Dosya boş.")
            .LessThanOrEqualTo(MemberImportOptions.MaxFileBytes).WithMessage("Dosya en fazla 5 MB olabilir.");
    }
}

internal static class ExcelSupport
{
    /// <summary>
    /// Dosyayı açar. Zip bomb / aşırı büyük sayfa denetimi (XlsxSafetyInspector) ClosedXML'den ÖNCE ve üye içe aktarmayla aynı kodla yapılır.
    /// </summary>
    public static XLWorkbook Open(Stream content, int maxDataRows)
    {
        XlsxSafetyInspector.Inspect(content, maxDataRows);
        try
        {
            return new XLWorkbook(content);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Ham istisna kullanıcıya verilmez.
            throw new BadRequestException("Dosya okunamadı. Geçerli bir Excel (.xlsx) dosyası yüklediğinizden emin olun.");
        }
    }

    /// <summary>
    /// Hücreyi kırpılmış metin olarak okur. Tarih hücreleri "yyyy-MM-dd", sayı hücreleri bilimsel gösterimsiz invariant metin olur;
    /// böylece doğrulama tek biçimde (metin) yapılır.
    /// </summary>
    public static string Text(IXLCell cell)
    {
        var value = cell.Value;
        if (value.IsBlank)
        {
            return string.Empty;
        }

        if (value.IsDateTime)
        {
            return DateOnly.FromDateTime(value.GetDateTime()).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        if (value.IsNumber)
        {
            var number = value.GetNumber();
            try
            {
                return ((decimal)number).ToString(CultureInfo.InvariantCulture);
            }
            catch (OverflowException)
            {
                return number.ToString("R", CultureInfo.InvariantCulture);
            }
        }

        return value.ToString(CultureInfo.InvariantCulture).Trim();
    }

    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "d/M/yyyy"];

    public static bool TryParseDate(string? text, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text)
            || !DateOnly.TryParseExact(text.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            return false;
        }

        return date.Year is >= 2000 and <= 2100;
    }

    /// <summary>
    /// Sayı metni: yalnızca rakam ve en fazla bir ondalık ayırıcı (',' ya da '.'); binlik ayırıcı KABUL EDİLMEZ
    /// ("1.234" bin iki yüz mü, bir virgül iki üç dört mü belirsizdir: tahmin etmek yerine hata). Üye içe aktarmayla aynı ilke.
    /// </summary>
    public static bool TryParseAmount(string? text, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var t = text.Trim();
        if (!Regex.IsMatch(t, @"^\d+([.,]\d+)?$"))
        {
            return false;
        }

        return decimal.TryParse(t.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Türkçe harfleri ASCII'ye indirip küçültür; harf/rakam dışını boşluğa çevirir ("Çiğ Süt" -> "cig sut").</summary>
    public static string Fold(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            var mapped = c switch
            {
                'İ' or 'I' or 'ı' or 'i' => 'i',
                'Ş' or 'ş' => 's',
                'Ğ' or 'ğ' => 'g',
                'Ü' or 'ü' => 'u',
                'Ö' or 'ö' => 'o',
                'Ç' or 'ç' => 'c',
                _ => char.ToLowerInvariant(c),
            };
            sb.Append(char.IsLetterOrDigit(mapped) ? mapped : ' ');
        }

        return sb.ToString();
    }

    /// <summary>Karşılaştırma anahtarı: katlanmış metnin harf/rakamları, boşluksuz.</summary>
    public static string Key(string value) => Fold(value).Replace(" ", string.Empty, StringComparison.Ordinal);

    public static string[] Words(string value) => Fold(value).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    public static bool IsBlankRow(IXLWorksheet sheet, int row, int lastColumn)
    {
        for (var col = 1; col <= lastColumn; col++)
        {
            if (Text(sheet.Cell(row, col)).Length > 0)
            {
                return false;
            }
        }

        return true;
    }
}
