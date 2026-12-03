namespace KoopApp.Domain;

// Bu katman SAF alan mantığı içindir: EF Core, ASP.NET, Hangfire vb. hiçbir altyapıya bağımlı olmaz.
// Neden: aylık hakediş hesabı (süt geliri - hizmetler - borç, eksi bakiye devri) buraya yazılacak;
// altyapıdan bağımsız olduğu için veritabanı/sunucu olmadan, hızlı ve yoğun şekilde test edilebilir.

/// <summary>Test projelerinin Domain assembly'sine referans verebilmesi için işaretçi tip.</summary>
public static class DomainAssemblyMarker;
