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
    public const int MaxDimensionRows = MemberImportOptions.MaxRows + 30;

    private const int DimensionProbeBytes = 16 * 1024;

    [GeneratedRegex("""<dimension\s+ref="[A-Za-z]*\d*(?::[A-Za-z]*(?<row>\d+))?"\s*/?>""", RegexOptions.CultureInvariant)]
    private static partial Regex DimensionPattern();

    public static void Inspect(Stream content)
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
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException)
        {
            throw Unreadable();
        }

        using (zip)
        {
            try
            {
                InspectArchive(zip);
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

    private static void InspectArchive(ZipArchive zip)
    {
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
        foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/", StringComparison.OrdinalIgnoreCase)
                                                    && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            using var stream = entry.Open();
            var buffer = new byte[DimensionProbeBytes];
            var read = ReadUpTo(stream, buffer);
            var match = DimensionPattern().Match(Encoding.UTF8.GetString(buffer, 0, read));
            if (match.Success && match.Groups["row"].Success
                && long.TryParse(match.Groups["row"].Value, out var lastRow) && lastRow > MaxDimensionRows)
            {
                throw new BadRequestException(
                    $"Sayfa çok büyük: en fazla {MemberImportOptions.MaxRows} satır olabilir (dosyada {lastRow} satıra kadar alan bildirilmiş).");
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
        long rowCount = 0;
        foreach (var entry in SheetEntries(zip))
        {
            using var stream = entry.Open();
            using var xml = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreWhitespace = true,
                IgnoreComments = true,
            });

            try
            {
                while (xml.Read())
                {
                    if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "row" && ++rowCount > MaxDimensionRows)
                    {
                        throw new BadRequestException(
                            $"Sayfa çok büyük: en fazla {MemberImportOptions.MaxRows} satır olabilir (dosyada {MaxDimensionRows} satırdan fazla satır var).");
                    }
                }
            }
            catch (XmlException)
            {
                throw Unreadable();
            }
        }
    }

    private static IEnumerable<ZipArchiveEntry> SheetEntries(ZipArchive zip)
        => zip.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/", StringComparison.OrdinalIgnoreCase)
                                  && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));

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
