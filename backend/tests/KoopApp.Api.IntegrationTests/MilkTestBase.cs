using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Milk;
using KoopApp.Api.Features.Milk.Entry;
using KoopApp.Api.Features.Pricing;
using KoopApp.Domain.Milk;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KoopApp.Api.IntegrationTests;

/// <summary>Süt ve fiyat entegrasyon testlerinin ortak yardımcıları (gerçek PostgreSQL, gerçek JWT, gerçek roller).</summary>
public abstract class MilkTestBase(DatabaseFixture fixture) : UserManagementTestBase(fixture)
{
    protected sealed record MemberInfo(Guid MemberId, string Code, Guid UserId);

    protected static DateOnly Today => TurkeyTime.Today(TimeProvider.System);

    protected static string RandomToken() => Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    /// <summary>Yeni üye (kullanıcı + üye kaydı). Kod büyük harflidir (Excel eşleştirmesi büyük harfe çevirir).</summary>
    protected async Task<MemberInfo> NewMemberAsync(bool active = true)
    {
        var person = await CreatePersonAsync([Roles.Farmer], member: true);
        var code = "M" + RandomToken();
        var memberId = await WithDbAsync(async db =>
        {
            var member = await db.Members.SingleAsync(m => m.UserId == person.UserId);
            member.MemberCode = code;
            member.IsActive = active;
            await db.SaveChangesAsync();
            return member.Id;
        });
        return new MemberInfo(memberId, code, person.UserId);
    }

    protected async Task<HttpClient> ClientAsync(string role) => ClientOf(await CreatePersonAsync([role]));

    /// <summary>Doğrudan veritabanına süt kaydı yazar (kurulum için; audit/kurallar atlanır).</summary>
    protected async Task<Guid> InsertRecordAsync(
        Guid memberId, DateOnly date, MilkShift shift, decimal kg, Guid? enteredBy = null, DateTime? createdAtUtc = null, MilkSource source = MilkSource.Employee)
    {
        var record = new MilkRecord
        {
            ClientRecordId = Guid.NewGuid(),
            MemberId = memberId,
            Date = date,
            Shift = shift,
            QuantityKg = kg,
            Source = source,
            EnteredByUserId = enteredBy,
            CreatedAtUtc = createdAtUtc ?? DateTime.UtcNow,
        };
        await WithDbAsync(async db =>
        {
            db.MilkRecords.Add(record);
            await db.SaveChangesAsync();
            return 0;
        });
        return record.Id;
    }

    /// <summary>
    /// Süt fiyat geçmişini sıfırlar. Süt tek ürün olduğu için fiyatları tüm testlerce paylaşılır; fiyata bağlı testler temiz başlar
    /// (testler aynı koleksiyonda SIRAYLA çalışır). Fiyat tablosunu başka tablo referans etmediği için doğrudan silinebilir.
    /// </summary>
    protected async Task ResetMilkPricesAsync()
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand("""DELETE FROM "Prices" WHERE "ProductId" = @id""", connection);
        cmd.Parameters.AddWithValue("id", WellKnownProducts.MilkId);
        await cmd.ExecuteNonQueryAsync();
    }

    protected async Task AddMilkPriceAsync(DateOnly from, decimal price, bool cancelled = false)
    {
        await WithDbAsync(async db =>
        {
            db.Prices.Add(new Price
            {
                ProductId = WellKnownProducts.MilkId,
                EffectiveFrom = from,
                UnitPrice = price,
                CancelledAtUtc = cancelled ? DateTime.UtcNow : null,
                CancelledByUserId = cancelled ? Guid.NewGuid() : null,
                CancelReason = cancelled ? "test" : null,
            });
            await db.SaveChangesAsync();
            return 0;
        });
    }

    protected static MilkEntryInput Entry(Guid memberId, DateOnly date, MilkShift shift, decimal kg, Guid? clientId = null, string? note = null)
        => new(clientId ?? Guid.NewGuid(), memberId, date, shift, kg, note);

    protected static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"Beklenen {expected}, gelen {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Web))!;
    }

    protected static async Task<SaveMilkBatchResult> PostBatchAsync(HttpClient client, params MilkEntryInput[] entries)
        => await ReadAsync<SaveMilkBatchResult>(await client.PostAsJsonAsync("/api/milk/records/batch", new SaveMilkBatchRequest(entries), Web));

    protected static Task<HttpResponseMessage> PostMultipartAsync(HttpClient client, string path, byte[] bytes, string fileName = "dosya.xlsx")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(file, "file", fileName);
        return client.PostAsync(path, form);
    }

    protected Task<int> CountRecordsAsync(Guid memberId) => WithDbAsync(db => db.MilkRecords.CountAsync(r => r.MemberId == memberId));

    protected static string IsoDate(DateOnly d) => d.ToString("yyyy-MM-dd");

    protected static JsonDocument Json(string text) => JsonDocument.Parse(text);
}
