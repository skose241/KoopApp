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

        using var ok = Zip(z => { using var s = z.CreateEntry("xl/worksheets/sheet1.xml").Open(); s.Write(Sheet(XlsxSafetyInspector.MaxDimensionRows)); });
        XlsxSafetyInspector.Inspect(ok);

        using var bad = Zip(z => { using var s = z.CreateEntry("xl/worksheets/sheet1.xml").Open(); s.Write(Sheet(XlsxSafetyInspector.MaxDimensionRows + 1)); });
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
