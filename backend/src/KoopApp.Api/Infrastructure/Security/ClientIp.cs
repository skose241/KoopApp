using System.Net;
using System.Net.Sockets;

namespace KoopApp.Api.Infrastructure.Security;

/// <summary>
/// İstemci IP'sinin okunduğu TEK yer. Giriş kilidi gibi IP'ye bağlı kurallar buradan okur; proxy arkasında doğru IP'nin
/// alınması (ForwardedHeaders, Faz 7) yalnızca bu sınıf değiştirilerek yapılır.
/// </summary>
public interface IClientIpResolver
{
    /// <summary>Kilit anahtarı olarak kullanılacak normalleştirilmiş IP; bilinmiyorsa "unknown".</summary>
    string Resolve(HttpContext context);
}

public sealed class RemoteAddressClientIpResolver : IClientIpResolver
{
    public string Resolve(HttpContext context) => Normalize(context.Connection.RemoteIpAddress);

    /// <summary>IPv4-eşlemeli IPv6 adresi IPv4'e indirilir; IPv6 /64 önekine indirilir (tek aboneye verilen blokta IP döndürerek sınır aşılmasın).</summary>
    public static string Normalize(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            Array.Clear(bytes, 8, 8);
            return new IPAddress(bytes).ToString() + "/64";
        }

        return address.ToString();
    }
}
