namespace KoopApp.Api.Infrastructure.Auditing;

public enum AuditCategory
{
    /// <summary>Giriş, rol/izin değişikliği vb. Admin de görebilir (Audit.View.Technical).</summary>
    Technical = 0,

    /// <summary>Mali kayıtların değişimi (süt, borç, hakediş...). Yalnızca Audit.View.All ile görülür; Admin göremez.</summary>
    Financial = 1,
}

/// <summary>
/// Bu arayüzü taşıyan varlıkların ekleme/güncelleme/silme işlemleri otomatik olarak AuditLog'a yazılır.
/// KURAL: Denetlenen varlıkların birincil anahtarı istemcide üretilen Guid olmalıdır (veritabanı sayacı olmamalı);
/// çünkü kayıt, SaveChanges'ten önce anahtarı bilmek zorundadır.
/// </summary>
public interface IAuditable
{
    /// <summary>Varlığın kendi kategorisi: mali varlık Financial, diğerleri Technical döner.</summary>
    AuditCategory AuditCategory { get; }
}

/// <summary>
/// Kişisel veri (ad, telefon, e-posta, kullanıcı adı...) alanı: audit'e eski/yeni DEĞER yazılmaz, yalnızca "değişti" işareti yazılır.
/// Neden: audit kaydı silinemez/düzenlenemez; içine kişisel veri yazılırsa KVKK silme/anonimleştirme talebi yerine getirilemez
/// (docs/roller-ve-izinler.md ilke 5). Mali alanlar maskelenmez, tam yazılır.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AuditMaskedAttribute : Attribute;

/// <summary>Hassas alanları (TC no, parola hash'i...) audit kaydından hariç tutar.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AuditIgnoreAttribute : Attribute;
