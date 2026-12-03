using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Features.Members.Import;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace KoopApp.Api.Tests;

public class ImportGateTests
{
    [Fact]
    public void AllowsTwoConcurrent_RejectsThird_AndReleases()
    {
        var gate = new ImportGate();
        var first = gate.Enter();
        using var second = gate.Enter();

        Assert.Throws<ImportBusyException>(() => gate.Enter());

        first.Dispose();
        first.Dispose(); // çift Dispose ikinci yer açmaz
        using var again = gate.Enter();
        Assert.Throws<ImportBusyException>(() => gate.Enter());
    }
}

internal static class XlsxTestPackage
{
    /// <summary>Asgari geçerli OOXML iskeleti (kök ilişki, çalışma kitabı, çalışma kitabı ilişkisi) + verilen yolda tek sayfa yazar.</summary>
    public static void Write(System.IO.Compression.ZipArchive zip, string sheetPath, Action<Stream> writeSheet, string? workbookTarget = null)
    {
        void Text(string name, string content)
        {
            using var w = new StreamWriter(zip.CreateEntry(name).Open(), new System.Text.UTF8Encoding(false));
            w.Write(content);
        }

        Text("_rels/.rels", """<?xml version="1.0"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
        Text("xl/workbook.xml", """<?xml version="1.0"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="S" sheetId="1" r:id="rId1"/></sheets></workbook>""");
        var target = workbookTarget ?? sheetPath["xl/".Length..];
        Text("xl/_rels/workbook.xml.rels", $"""<?xml version="1.0"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="{target}"/></Relationships>""");
        using var s = zip.CreateEntry(sheetPath, System.IO.Compression.CompressionLevel.SmallestSize).Open();
        writeSheet(s);
    }
}

public class XlsxSafetyInspectorTests
{
    private static MemoryStream Zip(Action<System.IO.Compression.ZipArchive> fill)
    {
        var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            fill(zip);
        }

        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void NotAZip_IsUnreadable()
        => Assert.Throws<BadRequestException>(() => XlsxSafetyInspector.Inspect(new MemoryStream("bu zip degil"u8.ToArray())));

    [Fact]
    public void NormalWorkbook_Passes_AndStreamIsRewound()
    {
        using var stream = new MemoryStream(new TestSupport.MemberWorkbookBuilder().AddMember("AAA-001", "10000000146", "Ad", "05550000001").Build());
        XlsxSafetyInspector.Inspect(stream);
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public void DimensionAtLimit_Passes_AboveLimit_Rejected()
    {
        byte[] Sheet(int rows) => System.Text.Encoding.UTF8.GetBytes($"""<worksheet><dimension ref="A1:G{rows}"/></worksheet>""");

        using var ok = Zip(z => XlsxTestPackage.Write(z, "xl/worksheets/sheet1.xml", s => s.Write(Sheet(XlsxSafetyInspector.MaxDimensionRows))));
        XlsxSafetyInspector.Inspect(ok);

        using var bad = Zip(z => XlsxTestPackage.Write(z, "xl/worksheets/sheet1.xml", s => s.Write(Sheet(XlsxSafetyInspector.MaxDimensionRows + 1))));
        Assert.Throws<BadRequestException>(() => XlsxSafetyInspector.Inspect(bad));
    }

    [Fact]
    public void ExpandedSizeAboveLimit_Rejected_WithoutDecompressingEverything()
    {
        using var stream = Zip(z =>
        {
            using var s = z.CreateEntry("xl/sharedStrings.xml", System.IO.Compression.CompressionLevel.SmallestSize).Open();
            var chunk = new byte[1024 * 1024];
            for (var i = 0; i < 55; i++)
            {
                s.Write(chunk);
            }
        });

        Assert.Throws<BadRequestException>(() => XlsxSafetyInspector.Inspect(stream));
    }
}

public class DataProtectionCertificateTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "koopapp-dp-" + Guid.NewGuid().ToString("N"));

    public DataProtectionCertificateTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string CreatePfx(string password)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=koopapp-test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        var path = Path.Combine(_directory, "dp.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, password));
        return path;
    }

    [Fact]
    public void Keys_AreEncryptedAtRest_WhenCertificateIsConfigured_AndStillUsable()
    {
        var keys = Path.Combine(_directory, "keys");
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName("KoopApp-test").PersistKeysToFileSystem(new DirectoryInfo(keys))
            .ApplyCertificateProtection(new DataProtectionCertificateOptions { CertificatePath = CreatePfx("gizli"), CertificatePassword = "gizli" });
        using var provider = services.BuildServiceProvider();

        var protector = provider.GetRequiredService<IDataProtectionProvider>().CreateProtector("deneme");
        Assert.Equal("metin", protector.Unprotect(protector.Protect("metin")));

        var xml = File.ReadAllText(Directory.GetFiles(keys, "key-*.xml").Single());
        Assert.Contains("EncryptedData", xml); // XML şifreleme (EncryptedXml) sarmalayıcısı
        Assert.DoesNotContain("masterKey", xml);   // açık anahtar malzemesi yok
    }

    [Fact]
    public void Keys_AreUnencrypted_WithoutCertificate()
    {
        var keys = Path.Combine(_directory, "plain");
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName("KoopApp-test").PersistKeysToFileSystem(new DirectoryInfo(keys))
            .ApplyCertificateProtection(new DataProtectionCertificateOptions());
        using var provider = services.BuildServiceProvider();
        _ = provider.GetRequiredService<IDataProtectionProvider>().CreateProtector("x").Protect("y");

        Assert.Contains("masterKey", File.ReadAllText(Directory.GetFiles(keys, "key-*.xml").Single()));
    }

    private static WebApplicationFactory<Program> ProductionFactory(IEnumerable<KeyValuePair<string, string?>> config)
        => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(
            [
                new("NationalId:HashKey", "birim-test-icin-anahtar-0123456789abcdef-0123"),
                new("Jwt:SigningKey", "birim-test-icin-jwt-anahtari-0123456789abcdef-01"),
                .. config,
            ]));
            builder.ConfigureServices(services => services.Remove(services.Single(d => d.ImplementationType == typeof(DatabaseInitializer))));
        });

    [Fact]
    public void Production_DoesNotStart_WithoutDataProtectionCertificate()
    {
        using var factory = ProductionFactory([]);
        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Data Protection", Flatten(ex));
    }

    [Fact]
    public void Production_WithCertificate_PassesTheCertificateCheck()
    {
        // Sertifika tamam; bu kez SMS göndericisi yokluğu (yayın engeli) açılışı durdurur: Data Protection hatası DEĞİL.
        using var factory = ProductionFactory(
        [
            new("DataProtection:CertificatePath", CreatePfx("gizli")),
            new("DataProtection:CertificatePassword", "gizli"),
        ]);
        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.DoesNotContain("Data Protection anahtar", Flatten(ex));
        Assert.Contains("ISmsSender", Flatten(ex));
    }

    private static string Flatten(Exception ex)
    {
        var text = new List<string>();
        for (var e = ex; e is not null; e = e.InnerException!)
        {
            text.Add(e.Message);
            if (e.InnerException is null)
            {
                break;
            }
        }

        return string.Join(" | ", text);
    }
}

public class XlsxRowCountInspectionTests
{
    private static MemoryStream SheetZip(Action<Stream> writeSheet, string sheetPath = "xl/worksheets/sheet1.xml", string? workbookTarget = null)
    {
        var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            XlsxTestPackage.Write(zip, sheetPath, writeSheet, workbookTarget);
        }

        stream.Position = 0;
        return stream;
    }

    private static void WriteRows(Stream s, int rows, string? dimension)
    {
        using var w = new StreamWriter(s, new System.Text.UTF8Encoding(false), leaveOpen: true);
        w.Write("""<?xml version="1.0"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        if (dimension is not null)
        {
            w.Write($"""<dimension ref="{dimension}"/>""");
        }

        w.Write("<sheetData>");
        for (var r = 1; r <= rows; r++)
        {
            w.Write($"""<row r="{r}"><c r="A{r}"><v>1</v></c></row>""");
        }

        w.Write("</sheetData></worksheet>");
    }

    [Fact]
    public void LargeSheetWithoutDimension_IsRejected_BeforeClosedXml()
    {
        // ClosedXML'e hiç verilmez: yalnızca Inspect çağrılır ve BadRequest fırlatır (okuyucu Inspect'ten sonra ClosedXML açar).
        using var stream = SheetZip(s => WriteRows(s, 200_000, dimension: null));

        var ex = Assert.Throws<KoopApp.Api.Common.Errors.BadRequestException>(() => XlsxSafetyInspector.Inspect(stream));
        Assert.Contains("5000", ex.Message);
    }

    [Fact]
    public void SheetWithLyingSmallDimension_IsRejected()
    {
        using var stream = SheetZip(s => WriteRows(s, XlsxSafetyInspector.MaxDimensionRows + 1, dimension: "A1:G10"));

        Assert.Throws<KoopApp.Api.Common.Errors.BadRequestException>(() => XlsxSafetyInspector.Inspect(stream));
    }

    [Fact]
    public void RowCountAtTheLimit_Passes()
    {
        using var stream = SheetZip(s => WriteRows(s, XlsxSafetyInspector.MaxDimensionRows, dimension: null));

        XlsxSafetyInspector.Inspect(stream);
    }

    [Fact]
    public void MaliciousHugeSheet_IsRejectedFast_WithoutLoadingItAll()
    {
        // ~1 milyon satır (~35 MB açılmış) sınırı aşar; sınır aşılır aşılmaz (ilk ~5 bin satırda) okuma kesilmelidir.
        using var stream = SheetZip(s => WriteRows(s, 1_000_000, dimension: null));
        var started = DateTime.UtcNow;

        Assert.Throws<KoopApp.Api.Common.Errors.BadRequestException>(() => XlsxSafetyInspector.Inspect(stream));
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void LegitimateFullMemberList_FitsTheLimits()
    {
        // En büyük meşru dosya: sınırdaki 5.000 üye (uydurma veri). Hem satır sınırına hem 20 MB açılmış boyut sınırına takılmamalı.
        var builder = new TestSupport.MemberWorkbookBuilder();
        for (var i = 0; i < KoopApp.Api.Features.Members.Import.MemberImportOptions.MaxRows; i++)
        {
            builder.AddMember($"UYE-{i:D5}", TestSupport.FakeNationalId.Create(), $"Deneme Kişi {i}", TestSupport.FakeNationalId.CreatePhone(), "Merkez Mahallesi", "1250.50");
        }

        var bytes = builder.Build();
        using var stream = new MemoryStream(bytes);
        XlsxSafetyInspector.Inspect(stream);

        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
        var expanded = zip.Entries.Sum(e => e.Length);
        Assert.True(expanded < XlsxSafetyInspector.MaxUncompressedBytes / 2, $"açılmış boyut {expanded} bayt; sınırın yarısını geçmemeli");
    }

    // ---- sayfa yolu çözümleme (xl/worksheets/ varsayımına bağlı değil) ----

    [Fact]
    public void OversizedSheetUnderCustomPath_IsRejected()
    {
        using var stream = SheetZip(s => WriteRows(s, XlsxSafetyInspector.MaxDimensionRows + 1, dimension: null), "xl/custom/s1.xml");

        Assert.Throws<KoopApp.Api.Common.Errors.BadRequestException>(() => XlsxSafetyInspector.Inspect(stream));
    }

    [Fact]
    public void OversizedSheetUnderCustomPath_WithLyingDimension_IsRejected()
    {
        using var stream = SheetZip(s => WriteRows(s, 1000, dimension: "A1:G9999999"), "xl/custom/s1.xml");

        Assert.Throws<KoopApp.Api.Common.Errors.BadRequestException>(() => XlsxSafetyInspector.Inspect(stream));
    }

    [Fact]
    public void ExternalLinkCacheRows_AreNotCounted_AndFileStaysReadable()
    {
        // Excel, harici çalışma kitabı bağlantısının önbelleğini xl/externalLinks/ altına <sheetData><row> olarak yazar; bunlar sayfa değildir.
        var builder = new TestSupport.MemberWorkbookBuilder();
        builder.AddMember("UYE-00001", TestSupport.FakeNationalId.Create(), "Deneme Kişi", TestSupport.FakeNationalId.CreatePhone(), "Merkez Mahallesi", "1250.50");
        var source = builder.Build();

        var stream = new MemoryStream();
        stream.Write(source);
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Update, leaveOpen: true))
        {
            using var w = new StreamWriter(zip.CreateEntry("xl/externalLinks/externalLink1.xml").Open(), new System.Text.UTF8Encoding(false));
            w.Write("""<?xml version="1.0"?><externalLink xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><externalBook><sheetDataSet><sheetData sheetId="0">""");
            for (var r = 1; r <= XlsxSafetyInspector.MaxDimensionRows * 2; r++)
            {
                w.Write($"""<row r="{r}"><cell r="A{r}"><v>1</v></cell></row>""");
            }

            w.Write("</sheetData></sheetDataSet></externalBook></externalLink>");
        }

        stream.Position = 0;
        XlsxSafetyInspector.Inspect(stream);

        stream.Position = 0;
        using var workbook = new ClosedXML.Excel.XLWorkbook(stream);
        Assert.True(workbook.Worksheets.Count >= 1);
    }

    [Fact]
    public void OversizedSheetResolvedUnderExternalLinksPath_IsStillRejected()
    {
        // Atlatma denemesi: gerçek sayfa xl/externalLinks/ altına konmuş; workbook.xml.rels üzerinden çözüldüğü için sayılır.
        using var stream = SheetZip(s => WriteRows(s, XlsxSafetyInspector.MaxDimensionRows + 1, dimension: null),
            "xl/externalLinks/externalLink1.xml", workbookTarget: "externalLinks/externalLink1.xml");

        Assert.Throws<KoopApp.Api.Common.Errors.BadRequestException>(() => XlsxSafetyInspector.Inspect(stream));
    }

    [Fact]
    public void OversizedRowsInUnreferencedXmlUnderXl_AreRejected()
    {
        // Ek önlem: çözümlemede yer almayan xl/ altındaki .xml dosyası da <row> bütçesine sayılır.
        var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            XlsxTestPackage.Write(zip, "xl/worksheets/sheet1.xml", s => WriteRows(s, 5, dimension: null));
            using var extra = zip.CreateEntry("xl/other/hidden.xml").Open();
            WriteRows(extra, XlsxSafetyInspector.MaxDimensionRows + 1, dimension: null);
        }

        stream.Position = 0;
        Assert.Throws<KoopApp.Api.Common.Errors.BadRequestException>(() => XlsxSafetyInspector.Inspect(stream));
    }

    [Fact]
    public void LegitimateWorkbookWithSheetUnderCustomPath_IsAccepted_AndClosedXmlCanReadIt()
    {
        var original = new TestSupport.MemberWorkbookBuilder().AddMember("AAA-001", "10000000146", "Ad", "05550000001").Build();
        var moved = MoveSheet(original, "xl/custom/s1.xml");

        using (var stream = new MemoryStream(moved))
        {
            XlsxSafetyInspector.Inspect(stream);
        }

        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(moved));
        var ws = wb.Worksheets.Last(); // üye listesi sayfası (taşınan)
        Assert.True(ws.LastRowUsed()!.RowNumber() >= 2); // gerçekten okundu: başlık + üye satırı
        Assert.Contains(ws.CellsUsed(), c => c.GetString() == "AAA-001");
    }

    [Fact]
    public void MissingWorkbookRels_IsRejected()
    {
        var bytes = MutateZip(new TestSupport.MemberWorkbookBuilder().AddMember("AAA-001", "10000000146", "Ad", "05550000001").Build(),
            (name, _) => name == "xl/_rels/workbook.xml.rels" ? null : Array.Empty<byte>());

        Assert.Throws<KoopApp.Api.Common.Errors.BadRequestException>(() => XlsxSafetyInspector.Inspect(new MemoryStream(bytes)));
    }

    [Fact]
    public void BrokenWorkbookRels_IsRejected()
    {
        var bytes = MutateZip(new TestSupport.MemberWorkbookBuilder().AddMember("AAA-001", "10000000146", "Ad", "05550000001").Build(),
            (name, _) => name == "xl/_rels/workbook.xml.rels" ? "<Relationships><Relationship Id=\"rId1\""u8.ToArray() : Array.Empty<byte>());

        Assert.Throws<KoopApp.Api.Common.Errors.BadRequestException>(() => XlsxSafetyInspector.Inspect(new MemoryStream(bytes)));
    }

    [Fact]
    public void RelationshipTargetMissingFromZip_IsRejected()
    {
        using var stream = SheetZip(s => WriteRows(s, 3, dimension: null), "xl/worksheets/sheet1.xml", workbookTarget: "worksheets/yok.xml");

        Assert.Throws<KoopApp.Api.Common.Errors.BadRequestException>(() => XlsxSafetyInspector.Inspect(stream));
    }

    [Theory]
    [InlineData("../../etc/s1.xml")]
    [InlineData("../../../s1.xml")]
    [InlineData("C:/s1.xml")]
    [InlineData("..\\s1.xml")]
    public void RelationshipTargetEscapingThePackage_IsRejected(string target)
    {
        using var stream = SheetZip(s => WriteRows(s, 3, dimension: null), "xl/worksheets/sheet1.xml", workbookTarget: target);

        Assert.Throws<KoopApp.Api.Common.Errors.BadRequestException>(() => XlsxSafetyInspector.Inspect(stream));
    }

    [Fact]
    public void SheetRelationshipIdNotInRels_IsRejected()
    {
        var bytes = MutateZip(new TestSupport.MemberWorkbookBuilder().AddMember("AAA-001", "10000000146", "Ad", "05550000001").Build(),
            (name, content) => name == "xl/workbook.xml"
                ? System.Text.Encoding.UTF8.GetBytes(System.Text.RegularExpressions.Regex.Replace(System.Text.Encoding.UTF8.GetString(content), "(<(?:[A-Za-z]+:)?sheet [^>]*?:id=\")[^\"]*\"", "$1rId999\""))
                : content);

        Assert.Throws<KoopApp.Api.Common.Errors.BadRequestException>(() => XlsxSafetyInspector.Inspect(new MemoryStream(bytes)));
    }

    private static byte[] MutateZip(byte[] source, Func<string, byte[], byte[]?> mutate, string? renameFrom = null, string? renameTo = null)
    {
        using var input = new System.IO.Compression.ZipArchive(new MemoryStream(source));
        var output = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(output, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in input.Entries)
            {
                using var ms = new MemoryStream();
                using (var es = entry.Open())
                {
                    es.CopyTo(ms);
                }

                var content = ms.ToArray();
                // Geri çağrı: boş dizi = "değiştirme"; null = girdiyi sil; diğer = yeni içerik. Orijinal içerik ikinci parametredir.
                var changed = mutate(entry.FullName, content);
                if (changed is null)
                {
                    continue;
                }

                using var w = zip.CreateEntry(entry.FullName == renameFrom ? renameTo! : entry.FullName).Open();
                w.Write(changed.Length == 0 ? content : changed);
            }
        }

        return output.ToArray();
    }

    /// <summary>Gerçek bir çalışma kitabının tek sayfasını başka yola taşır; çalışma kitabı ilişkisini ve içerik türünü günceller.</summary>
    private static byte[] MoveSheet(byte[] source, string newPath)
    {
        string? oldPath = null;
        using (var probe = new System.IO.Compression.ZipArchive(new MemoryStream(source)))
        {
            oldPath = probe.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal)).OrderBy(e => e.FullName).Last().FullName; // son sayfa = üye listesi
        }

        string Replace(byte[] c, string from, string to) => System.Text.Encoding.UTF8.GetString(c).Replace(from, to);
        return MutateZip(source, (name, content) =>
        {
            if (name == oldPath)
            {
                return content; // içerik değişmez; aşağıda ad değişimi için ayrıca ele alınır
            }

            return name switch
            {
                "xl/_rels/workbook.xml.rels" => System.Text.Encoding.UTF8.GetBytes(Replace(content, oldPath!["xl/".Length..], newPath["xl/".Length..])),
                "[Content_Types].xml" => System.Text.Encoding.UTF8.GetBytes(Replace(content, "/" + oldPath, "/" + newPath)),
                _ => Array.Empty<byte>(),
            };
        }, renameFrom: oldPath, renameTo: newPath);
    }
}
