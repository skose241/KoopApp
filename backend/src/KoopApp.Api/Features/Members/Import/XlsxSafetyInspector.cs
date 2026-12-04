using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Text.RegularExpressions;
using KoopApp.Api.Common.Errors;

namespace KoopApp.Api.Features.Members.Import;

/// <summary>
/// Dosya ClosedXML'e verilmeden ÖNCE zip yapısını denetler: zip bomb (küçük dosya, açılınca devasa) ve çok büyük sayfa bildirimi
/// ClosedXML'in belleği/CPU'yu tüketmesine yol açar (PoC: 287 KB dosya -> 20 sn CPU, +570 MB RAM).
/// </summary>
// Neden ayrı denetim: dosya boyutu sınırı (5 MB) SIKIŞTIRILMIŞ boyutu sınırlar; açılmış boyut için ek sınır gerekir.
// Dört kademe: (1) başlıkta bildirilen boyut/girdi sayısı (ucuz), (2) sayfanın <dimension> bildirimi (yalnızca ilk baytlar okunur),
// (3) gerçekten açılan bayt sayısı üst sınırı (başlık yalan söylese bile devasa açılımı keser),
// (4) sayfa XML'inin akışla sayılan gerçek <row> sayısı (dimension olmayan/yalan söyleyen dosyayı ClosedXML'e vermeden reddeder).
// Açılmış boyut sınırı 20 MB: 5.000 satırlık meşru üye listesi açılınca birkaç MB tutar; 20 MB bol pay bırakır, ClosedXML yükü ~2,5 kat azalır.
internal static partial class XlsxSafetyInspector
{
    public const int MaxEntries = 100;
    public const long MaxUncompressedBytes = 20L * 1024 * 1024;

    // Başlık satırı ilk 30 satırda aranabilir; veri satırı sınırının üstüne bu pay tanınır.
    public const int HeaderAllowance = 30;
    public const int MaxDimensionRows = MemberImportOptions.MaxRows + HeaderAllowance;

    private const int DimensionProbeBytes = 16 * 1024;

    [GeneratedRegex("""<dimension\s+ref="[A-Za-z]*\d*(?::[A-Za-z]*(?<row>\d+))?"\s*/?>""", RegexOptions.CultureInvariant)]
    private static partial Regex DimensionPattern();

    /// <param name="maxDataRows">İçe aktarmanın izin verdiği en fazla veri satırı (üye listesi 5.000; süt kayıtları daha çok olabilir).</param>
    public static void Inspect(Stream content, int maxDataRows = MemberImportOptions.MaxRows)
    {
        if (content.CanSeek)
        {
            content.Position = 0;
        }

        ZipArchive zip;
        try
        {
            zip = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException or ArgumentOutOfRangeException)
        {
            throw Unreadable();
        }

        using (zip)
        {
            try
            {
                InspectArchive(zip, maxDataRows);
            }
            catch (InvalidDataException)
            {
                throw Unreadable();
            }
        }

        if (content.CanSeek)
        {
            content.Position = 0;
        }
    }

    private static void InspectArchive(ZipArchive zip, int maxDataRows)
    {
        var maxDimensionRows = maxDataRows + HeaderAllowance;
        // (1) Bildirilen değerler.
        if (zip.Entries.Count > MaxEntries)
        {
            throw new BadRequestException("Dosya geçersiz: çok fazla bileşen içeriyor.");
        }

        long declared = 0;
        foreach (var entry in zip.Entries)
        {
            declared += entry.Length;
            if (entry.Length > MaxUncompressedBytes || declared > MaxUncompressedBytes)
            {
                throw TooLarge();
            }
        }

        // (2) Sayfa boyutu bildirimi: yalnızca baştaki birkaç KB okunur, sayfa açılmaz.
        // Sayfa yolları sabit "xl/worksheets/" varsayımıyla değil, paketin ilişki dosyalarından çözülür (OOXML'de sayfa herhangi bir yolda olabilir).
        var sheets = ResolveSheetEntries(zip);
        foreach (var entry in sheets)
        {
            using var stream = entry.Open();
            var buffer = new byte[DimensionProbeBytes];
            var read = ReadUpTo(stream, buffer);
            var match = DimensionPattern().Match(Encoding.UTF8.GetString(buffer, 0, read));
            if (match.Success && match.Groups["row"].Success
                && long.TryParse(match.Groups["row"].Value, out var lastRow) && lastRow > maxDimensionRows)
            {
                throw new BadRequestException(
                    $"Sayfa çok büyük: en fazla {maxDataRows} satır olabilir (dosyada {lastRow} satıra kadar alan bildirilmiş).");
            }
        }

        // (3) Gerçek açılım üst sınırı: başlıklar yalan söylese de bu sayaç devasa açılımı keser.
        long actual = 0;
        var scratch = new byte[81920];
        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();
            int n;
            while ((n = stream.Read(scratch, 0, scratch.Length)) > 0)
            {
                actual += n;
                if (actual > MaxUncompressedBytes)
                {
                    throw TooLarge();
                }
            }
        }

        // (4) Gerçek <row> sayısı: <dimension> yoksa ya da yalan söylüyorsa tek güvenilir sayı sayfanın kendisidir. Sayfa XML'i
        // AKIŞ olarak (XmlReader) okunur, hiçbir şey belleğe yüklenmez; sınır aşılır aşılmaz okuma kesilir. Tüm sayfalarda TOPLAM sayılır
        // (ClosedXML hepsini yükler).
        // Ek önlem: çözümlenen sayfalara ek olarak xl/ altındaki .xml uzantılı diğer parçalarda da <row> sayılır (çözümleme atlatılsa bile bütçe geçerli kalır).
        // İSTİSNA: xl/externalLinks/ altındaki parçalar bu ek sayıma GİRMEZ. Excel, başka bir çalışma kitabına formül bağlantısı olan dosyalarda
        // bağlantılı dosyanın önbelleğini bu parçalara <sheetData><row>... olarak yazar; bunlar sayfa değildir ve ClosedXML bunları sayfa olarak
        // yüklemez (sayfalar yalnızca workbook.xml'deki <sheet> girdilerinden gelir). Sayılsalardı meşru dosya yanlışlıkla reddedilirdi.
        // Atlatma yok: saldırgan gerçek bir sayfayı xl/externalLinks/ altına koysa bile o parça workbook.xml.rels üzerinden çözülmüş sayfa
        // listesinde (sheets) yer alır ve aşağıda Concat ile mutlaka sayılır. Boyut sınırı (3. kademe) tüm parçalar için geçerlidir.
        // Aynı dosya iki kez sayılmaz.
        long rowCount = 0;
        var toCount = zip.Entries
            .Where(e => e.FullName.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)
                        && !e.FullName.StartsWith("xl/externalLinks/", StringComparison.OrdinalIgnoreCase)
                        && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .Concat(sheets)
            .DistinctBy(e => e.FullName, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in toCount)
        {
            using var stream = entry.Open();
            using var xml = CreateReader(stream);

            try
            {
                while (xml.Read())
                {
                    if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "row" && ++rowCount > maxDimensionRows)
                    {
                        throw new BadRequestException(
                            $"Sayfa çok büyük: en fazla {maxDataRows} satır olabilir (dosyada {maxDimensionRows} satırdan fazla satır var).");
                    }
                }
            }
            catch (XmlException)
            {
                throw Unreadable();
            }
        }
    }

    private const string OfficeDocumentRelType = "/officeDocument";

    /// <summary>
    /// Çalışma kitabındaki her sayfanın zip girdisini çözer: _rels/.rels -> çalışma kitabı parçası -> onun .rels dosyası -> sayfa hedefi.
    /// Beklenmedik her durumda (eksik/bozuk ilişki, zipte olmayan hedef, kökün dışına çıkan ".." yolu, harici hedef) güvenli tarafta kalınır: dosya reddedilir.
    /// </summary>
    private static List<ZipArchiveEntry> ResolveSheetEntries(ZipArchive zip)
    {
        var rootRels = ReadRelationships(zip, "_rels/.rels");
        var workbookRel = rootRels.FirstOrDefault(r => r.Type.EndsWith(OfficeDocumentRelType, StringComparison.OrdinalIgnoreCase));
        if (workbookRel is null)
        {
            throw Unreadable();
        }

        var workbookPath = ResolveTarget("", workbookRel);
        var workbookEntry = FindEntry(zip, workbookPath);
        var rels = ReadRelationships(zip, RelsPathOf(workbookPath)).ToDictionary(r => r.Id, StringComparer.Ordinal);

        var sheetRelIds = new List<string>();
        using (var stream = workbookEntry.Open())
        using (var xml = CreateReader(stream))
        {
            try
            {
                while (xml.Read())
                {
                    if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "sheet")
                    {
                        // r:id özniteliği (ad alanı ilişkiler şeması; strict/transitional ikisi de kabul).
                        var id = xml.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships")
                                 ?? xml.GetAttribute("id", "http://purl.oclc.org/ooxml/officeDocument/relationships");
                        sheetRelIds.Add(id ?? throw Unreadable());
                    }
                }
            }
            catch (XmlException)
            {
                throw Unreadable();
            }
        }

        if (sheetRelIds.Count == 0)
        {
            throw Unreadable();
        }

        var result = new List<ZipArchiveEntry>();
        foreach (var id in sheetRelIds)
        {
            if (!rels.TryGetValue(id, out var rel))
            {
                throw Unreadable();
            }

            result.Add(FindEntry(zip, ResolveTarget(Dir(workbookPath), rel)));
        }

        return result;
    }

    private sealed record Relationship(string Id, string Type, string Target, bool External);

    private static List<Relationship> ReadRelationships(ZipArchive zip, string relsPath)
    {
        var entry = FindEntry(zip, relsPath);
        var list = new List<Relationship>();
        using var stream = entry.Open();
        using var xml = CreateReader(stream);
        try
        {
            while (xml.Read())
            {
                if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "Relationship")
                {
                    var id = xml.GetAttribute("Id");
                    var target = xml.GetAttribute("Target");
                    if (id is null || target is null)
                    {
                        throw Unreadable();
                    }

                    list.Add(new Relationship(id, xml.GetAttribute("Type") ?? string.Empty, target,
                        string.Equals(xml.GetAttribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase)));
                }
            }
        }
        catch (XmlException)
        {
            throw Unreadable();
        }

        return list;
    }

    private static ZipArchiveEntry FindEntry(ZipArchive zip, string path)
        => zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, path, StringComparison.OrdinalIgnoreCase)) ?? throw Unreadable();

    private static string Dir(string path)
    {
        var i = path.LastIndexOf('/');
        return i < 0 ? string.Empty : path[..i];
    }

    private static string RelsPathOf(string partPath)
    {
        var dir = Dir(partPath);
        var name = partPath[(dir.Length == 0 ? 0 : dir.Length + 1)..];
        return (dir.Length == 0 ? string.Empty : dir + "/") + "_rels/" + name + ".rels";
    }

    /// <summary>İlişki hedefini paket köküne göre normalleştirir; kökün dışına çıkan ya da harici hedefi reddeder.</summary>
    private static string ResolveTarget(string baseDir, Relationship rel)
    {
        if (rel.External || rel.Target.Contains('\\') || rel.Target.Contains(':'))
        {
            throw Unreadable();
        }

        string target;
        try
        {
            target = Uri.UnescapeDataString(rel.Target);
        }
        catch (UriFormatException)
        {
            throw Unreadable();
        }

        var combined = target.StartsWith('/') ? target[1..] : (baseDir.Length == 0 ? target : baseDir + "/" + target);
        var parts = new List<string>();
        foreach (var segment in combined.Split('/'))
        {
            if (segment is "" or ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (parts.Count == 0)
                {
                    throw Unreadable(); // kökün dışına çıkıyor
                }

                parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(segment);
        }

        if (parts.Count == 0)
        {
            throw Unreadable();
        }

        return string.Join('/', parts);
    }

    private static XmlReader CreateReader(Stream stream)
        => XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = true,
            IgnoreComments = true,
        });

    private static int ReadUpTo(Stream stream, byte[] buffer)
    {
        var total = 0;
        int n;
        while (total < buffer.Length && (n = stream.Read(buffer, total, buffer.Length - total)) > 0)
        {
            total += n;
        }

        return total;
    }

    private static BadRequestException Unreadable()
        => new("Dosya okunamadı. Geçerli bir Excel (.xlsx) dosyası yüklediğinizden emin olun.");

    private static BadRequestException TooLarge()
        => new("Dosya açıldığında çok büyük (en fazla 20 MB). Daha küçük bir dosya yükleyin.");
}

/// <summary>
/// Uygulama genelinde eşzamanlı içe aktarma/önizleme sınırı. Excel ayrıştırma bellek/CPU yoğundur; birkaç yetkili kullanıcı
/// aynı anda yükleme yapsa bile sunucu (ve diğer kullanıcıların istekleri) boğulmasın.
/// </summary>
public sealed class ImportGate
{
    public const int MaxConcurrent = 2;

    private readonly SemaphoreSlim _semaphore = new(MaxConcurrent, MaxConcurrent);

    /// <summary>Yer varsa kuyruğa girmeden hemen alır; yoksa <see cref="ImportBusyException"/> (429 + import_busy).</summary>
    public IDisposable Enter()
    {
        if (!_semaphore.Wait(0))
        {
            throw new ImportBusyException();
        }

        return new Lease(_semaphore);
    }

    private sealed class Lease(SemaphoreSlim semaphore) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                semaphore.Release();
            }
        }
    }
}
