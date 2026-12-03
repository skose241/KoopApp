using System.Globalization;
using ClosedXML.Excel;
using KoopApp.Api.Common.Errors;

namespace KoopApp.Api.Features.Members.Import;

/// <summary>
/// Üye listesi .xlsx dosyasını okur: sayfayı ve başlık satırını içerikten bulur, sütunları BAŞLIK METNİNE göre eşler.
/// </summary>
// Neden başlığa göre (sıraya göre değil): kooperatif sütun ekleyip/sıralayıp dosyayı değiştirebilir; üstte başlık/not satırları
// olabilir (örnekte başlık 4. satırda). Sıraya bağlı okuma bu durumda veriyi sessizce yanlış alana yazardı.
internal static class MemberImportSheetReader
{
    public const string PreferredSheetName = "Ciftci_Uye_Listesi";

    // Başlık satırı bu kadar satırın içinde aranır; daha aşağıdaki bir satırı başlık sanmak yanlış eşleşme riskidir.
    private const int HeaderSearchRows = 30;

    private sealed record HeaderCandidate(
        IXLWorksheet Sheet, int HeaderRow, Dictionary<MemberImportColumn, int> Columns, IReadOnlyList<string> Missing)
    {
        public int Recognized => Columns.Count;
    }

    public static IReadOnlyList<RawMemberRow> Read(Stream content)
    {
        // Zip bomb / aşırı büyük sayfa denetimi ClosedXML'den ÖNCE yapılır (bkz. XlsxSafetyInspector).
        XlsxSafetyInspector.Inspect(content);

        XLWorkbook workbook;
        try
        {
            workbook = new XLWorkbook(content);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Ayrıntı (ham istisna) kullanıcıya verilmez; yalnızca anlaşılır mesaj.
            throw new BadRequestException("Dosya okunamadı. Geçerli bir Excel (.xlsx) dosyası yüklediğinizden emin olun.");
        }

        using (workbook)
        {
            var candidate = FindSheet(workbook);
            return ReadRows(candidate);
        }
    }

    private static HeaderCandidate FindSheet(XLWorkbook workbook)
    {
        var candidates = workbook.Worksheets.Select(FindHeader).Where(c => c is not null).Select(c => c!).ToList();

        // Adı bilinen sayfa varsa yalnızca o kullanılır (yanlış sayfadan sessizce veri alınmaz).
        var preferredName = MemberImportHeaders.Normalize(PreferredSheetName);
        var namedSheetExists = workbook.Worksheets.Any(w => MemberImportHeaders.Normalize(w.Name) == preferredName);
        var named = candidates.FirstOrDefault(c => MemberImportHeaders.Normalize(c.Sheet.Name) == preferredName);
        if (named is not null)
        {
            return RequireComplete(named);
        }

        if (namedSheetExists)
        {
            throw new BadRequestException($"'{PreferredSheetName}' sayfasında başlık satırı bulunamadı. " +
                                          $"Beklenen başlıklar: {string.Join(", ", MemberImportHeaders.Required.Select(r => r.DisplayName))}.");
        }

        // Adlı sayfa yok: zorunlu başlıkların hepsini içeren ilk sayfa.
        var complete = candidates.FirstOrDefault(c => c.Missing.Count == 0);
        if (complete is not null)
        {
            return complete;
        }

        var best = candidates.OrderByDescending(c => c.Recognized).FirstOrDefault();
        if (best is null)
        {
            throw new BadRequestException("Dosyada başlık satırı bulunamadı. Beklenen başlıklar: " +
                                          $"{string.Join(", ", MemberImportHeaders.Required.Select(r => r.DisplayName))}.");
        }

        return RequireComplete(best);
    }

    private static HeaderCandidate RequireComplete(HeaderCandidate candidate)
    {
        if (candidate.Missing.Count > 0)
        {
            throw new BadRequestException(
                $"Zorunlu sütun başlıkları eksik: {string.Join(", ", candidate.Missing)}. (Sayfa: {candidate.Sheet.Name}, başlık satırı: {candidate.HeaderRow})");
        }

        return candidate;
    }

    private static HeaderCandidate? FindHeader(IXLWorksheet sheet)
    {
        var lastRow = sheet.LastRowUsed(XLCellsUsedOptions.Contents)?.RowNumber() ?? 0;
        var lastColumn = sheet.LastColumnUsed(XLCellsUsedOptions.Contents)?.ColumnNumber() ?? 0;
        HeaderCandidate? best = null;

        for (var row = 1; row <= Math.Min(lastRow, HeaderSearchRows); row++)
        {
            var columns = new Dictionary<MemberImportColumn, int>();
            for (var col = 1; col <= lastColumn; col++)
            {
                if (MemberImportHeaders.TryMatch(CellText(sheet.Cell(row, col)), out var column) && !columns.ContainsKey(column))
                {
                    columns[column] = col; // aynı başlık iki kez varsa ilki geçerli
                }
            }

            if (columns.Count == 0 || (best is not null && columns.Count <= best.Recognized))
            {
                continue;
            }

            var missing = MemberImportHeaders.Required.Where(r => !columns.ContainsKey(r.Column)).Select(r => r.DisplayName).ToList();
            best = new HeaderCandidate(sheet, row, columns, missing);
        }

        return best;
    }

    private static IReadOnlyList<RawMemberRow> ReadRows(HeaderCandidate header)
    {
        var sheet = header.Sheet;
        var lastRow = sheet.LastRowUsed(XLCellsUsedOptions.Contents)?.RowNumber() ?? header.HeaderRow;
        var rows = new List<RawMemberRow>();

        string Get(int row, MemberImportColumn column)
            => header.Columns.TryGetValue(column, out var col) ? CellText(sheet.Cell(row, col)) : string.Empty;

        for (var row = header.HeaderRow + 1; row <= lastRow; row++)
        {
            var raw = new RawMemberRow(
                row,
                Get(row, MemberImportColumn.Code),
                Get(row, MemberImportColumn.NationalId),
                Get(row, MemberImportColumn.FullName),
                Get(row, MemberImportColumn.Phone),
                Get(row, MemberImportColumn.Neighborhood),
                Get(row, MemberImportColumn.Balance));

            // Tamamen boş satırlar atlanır ("Hesap Durumu" gibi yok sayılan sütunlar bu kararı etkilemez).
            if (raw.Code.Length + raw.NationalId.Length + raw.FullName.Length + raw.Phone.Length + raw.Neighborhood.Length + raw.Balance.Length == 0)
            {
                continue;
            }

            if (rows.Count >= MemberImportOptions.MaxRows)
            {
                throw new BadRequestException($"Dosyada en fazla {MemberImportOptions.MaxRows} satır olabilir.");
            }

            rows.Add(raw);
        }

        return rows;
    }

    /// <summary>Hücreyi kırpılmış metin olarak okur. Sayısal hücreler (TC/telefon sayı olarak girilmiş olabilir) bilimsel gösterim olmadan yazılır.</summary>
    private static string CellText(IXLCell cell)
    {
        var value = cell.Value;
        if (value.IsBlank)
        {
            return string.Empty;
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
}
