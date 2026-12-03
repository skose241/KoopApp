using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;

namespace KoopApp.Api.Infrastructure.Security;

public sealed class DataProtectionCertificateOptions
{
    public const string SectionName = "DataProtection";

    /// <summary>Anahtar halkasını şifreleyen sertifikanın (.pfx) yolu.</summary>
    public string CertificatePath { get; set; } = string.Empty;

    /// <summary>.pfx parolası. Yalnızca ortam değişkeniyle verilir (DataProtection__CertificatePassword); dosyaya yazılmaz.</summary>
    public string CertificatePassword { get; set; } = string.Empty;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(CertificatePath);
}

public static class DataProtectionSetup
{
    /// <summary>
    /// Sertifika verilmişse anahtar halkasını bu sertifikayla ŞİFRELER (rest'te şifreli anahtarlar). Verilmemişse anahtarlar
    /// veritabanında şifresiz durur (yalnızca Development/Testing'de kabul edilir; SecurityStartupCheck diğer ortamlarda açılışı durdurur).
    /// </summary>
    // Neden: anahtarlar veritabanında açık durursa veritabanı sızdığında şifreli TC'ler de çözülür; sertifika anahtarı veritabanı
    // dışında (dosya sistemi/gizli yönetimi) tutulur. UnprotectKeysWithAnyCertificate: eski şifresiz anahtarlar okunabilir kalır,
    // yeni üretilenler şifreli yazılır (mevcut TC'ler bozulmaz).
    public static IDataProtectionBuilder ApplyCertificateProtection(this IDataProtectionBuilder builder, DataProtectionCertificateOptions options)
    {
        if (!options.IsConfigured)
        {
            return builder;
        }

        var certificate = X509CertificateLoader.LoadPkcs12FromFile(options.CertificatePath, options.CertificatePassword);
        return builder.ProtectKeysWithCertificate(certificate).UnprotectKeysWithAnyCertificate(certificate);
    }
}
