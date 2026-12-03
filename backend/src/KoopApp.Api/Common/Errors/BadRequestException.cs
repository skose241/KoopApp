namespace KoopApp.Api.Common.Errors;

/// <summary>
/// İstemcinin düzeltebileceği, kullanıcıya gösterilebilir Türkçe mesajlı hata (400). Mesaj kişisel veri (TC vb.) içermemelidir.
/// </summary>
// Neden ayrı tip: FluentValidation alan bazlı girdi hatalarına yarar; "dosya okunamadı", "başlık yok" gibi içerik
// hataları ise handler içinde ortaya çıkar. Beklenen durum olduğu için 500 değil 400 döner ve log'a hata olarak yazılmaz.
public sealed class BadRequestException(string message) : Exception(message);
