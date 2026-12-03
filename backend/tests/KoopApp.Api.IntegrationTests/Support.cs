using System.Collections.Concurrent;
using KoopApp.Api.Infrastructure.Sms;

namespace KoopApp.Api.IntegrationTests;

/// <summary>Gönderilen SMS'leri yakalar; gerçek SMS gitmez. Testler OTP'yi buradan okur.</summary>
public sealed class CapturingSmsSender : ISmsSender
{
    private readonly ConcurrentQueue<(string Phone, string Message)> _sent = new();

    public Task SendAsync(string phoneNumberE164, string message, CancellationToken cancellationToken)
    {
        _sent.Enqueue((phoneNumberE164, message));
        return Task.CompletedTask;
    }

    public IReadOnlyList<string> MessagesTo(string phoneE164) => _sent.Where(m => m.Phone == phoneE164).Select(m => m.Message).ToList();

    /// <summary>Telefona giden SON mesajdaki 6 haneli kod.</summary>
    public string LastCodeTo(string phoneE164)
    {
        var message = MessagesTo(phoneE164).Last();
        return System.Text.RegularExpressions.Regex.Match(message, @"\d{6}").Value;
    }
}

/// <summary>Elle ilerletilen saat: zamana bağlı kurallar gerçek bekleme olmadan sınanır.</summary>
public sealed class MutableTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
