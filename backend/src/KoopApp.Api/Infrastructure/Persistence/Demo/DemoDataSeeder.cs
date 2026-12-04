using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Members;
using KoopApp.Api.Features.Milk;
using KoopApp.Api.Features.Pricing;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Security;
using KoopApp.Domain.Members;
using KoopApp.Domain.Milk;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Infrastructure.Persistence.Demo;

public sealed class DemoDataOptions
{
    public const string SectionName = "DemoData";

    /// <summary>YALNIZCA geliştirme. Production'da true ise uygulama açılmaz (SecurityStartupCheck).</summary>
    public bool Enabled { get; set; }
}

/// <summary>
/// Geliştirme için uydurma kooperatif verisi (personel, 5 çiftçi, ürün/fiyat, ~45 günlük süt). İdempotenttir.
/// </summary>
// KARAR: Demo hesapların rolleri doğrudan atanır (öneri/onay akışı atlanır; demo olduğu için). Bu yalnızca DemoData:Enabled iken
// ve Production dışında mümkündür. Tüm kimlikler SAHTE: TC'ler algoritmaya uyar ama gerçek kişilere ait değildir; PIN hiçbir yere yazılmaz,
// hesaplar aktivasyon bekler (ilk girişte OTP + PIN). Var olan veriye dokunulmaz: işaret kaydı varsa ya da kimlik çakışırsa hiçbir şey yazılmaz.
public sealed class DemoDataSeeder(
    KoopAppDbContext db,
    IOptions<DemoDataOptions> options,
    INationalIdProtector protector,
    ILookupNormalizer normalizer,
    IAuditEvents audit,
    TimeProvider time,
    ILogger<DemoDataSeeder> logger)
{
    /// <summary>İşaret: bu önekle başlayan üye kodu varsa demo verisi yüklenmiş sayılır.</summary>
    public const string MemberCodePrefix = "DEMO-";

    public sealed record DemoStaff(string UserName, string FullName, string NationalId, string Phone, string RoleName);

    public sealed record DemoFarmer(string Code, string FullName, string NationalId, string Phone, string Neighborhood, decimal OpeningBalance);

    // SAHTE kimlikler (kontrol hanesi algoritmaya uyar). README'deki tablo bu listeyle aynı olmalıdır.
    public static IReadOnlyList<DemoStaff> Staff { get; } =
    [
        new("demo-muhasebe", "Demo Muhasebe", "10000002294", "05550000003", Roles.Accounting),
        new("demo-calisan", "Demo Çalışan", "10000003352", "05550000004", Roles.Employee),
        new("demo-kasiyer", "Demo Kasiyer", "10000004410", "05550000005", Roles.Cashier),
    ];

    public static IReadOnlyList<DemoFarmer> Farmers { get; } =
    [
        new("DEMO-001", "Demo Çiftçi 1", "10000010114", "05550000006", "Demo Mahallesi", 0m),
        new("DEMO-002", "Demo Çiftçi 2", "10000010282", "05550000007", "Demo Mahallesi", 1250.00m),
        new("DEMO-003", "Demo Çiftçi 3", "10000010350", "05550000008", "Örnek Mahallesi", 0m),
        new("DEMO-004", "Demo Çiftçi 4", "10000010428", "05550000009", "Örnek Mahallesi", 300.50m),
        new("DEMO-005", "Demo Çiftçi 5", "10000010596", "05550000010", "Deneme Mahallesi", 0m),
    ];

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        if (await db.Members.AnyAsync(m => m.MemberCode.StartsWith(MemberCodePrefix), cancellationToken))
        {
            return; // zaten yüklendi
        }

        var today = TurkeyTime.Today(time);
        var nowUtc = time.GetUtcNow().UtcDateTime;

        // Kimlik çakışması: demo hesapları mevcut gerçek/geliştirme hesaplarının üstüne yazılmaz.
        var people = Staff.Select(s => (s.NationalId, s.Phone)).Concat(Farmers.Select(f => (f.NationalId, f.Phone))).ToList();
        var hashes = people.Select(p => protector.ComputeLookupHash(p.NationalId)).ToList();
        var phones = people.Select(p => { TurkishMobileNumber.TryNormalize(p.Phone, out var e164); return e164; }).ToList();
        var userNames = Staff.Select(s => normalizer.NormalizeName(s.UserName)).Concat(Farmers.Select(f => normalizer.NormalizeName(f.Code))).ToList();
        if (await db.Users.AnyAsync(u => (u.NationalIdHash != null && hashes.Contains(u.NationalIdHash))
                                         || (u.PhoneNumber != null && phones.Contains(u.PhoneNumber))
                                         || (u.NormalizedUserName != null && userNames.Contains(u.NormalizedUserName)), cancellationToken))
        {
            logger.LogWarning("Demo verisi yüklenmedi: demo kimliklerinden biri (TC/telefon/kullanıcı adı) mevcut bir hesapla çakışıyor.");
            return;
        }

        var roles = await db.Roles.AsNoTracking().ToDictionaryAsync(r => r.Name!, cancellationToken);
        foreach (var name in Staff.Select(s => s.RoleName).Append(Roles.Farmer))
        {
            if (!roles.ContainsKey(name))
            {
                throw new InvalidOperationException($"'{name}' rolü bulunamadı; rol seed'i çalışmamış.");
            }
        }

        // --- Hesaplar ---
        var staffUsers = new Dictionary<string, ApplicationUser>();
        foreach (var s in Staff)
        {
            var user = NewUser(s.UserName, s.FullName, s.NationalId, s.Phone);
            db.Users.Add(user);
            db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = roles[s.RoleName].Id });
            audit.Record(db, AuditActions.RoleAssigned, AuditEntityTypes.User, user.Id.ToString(), AuditCategory.Technical,
                new { RoleId = roles[s.RoleName].Id, RoleName = s.RoleName, Source = "DemoData" });
            staffUsers[s.RoleName] = user;
        }

        var members = new List<Member>();
        foreach (var f in Farmers)
        {
            var user = NewUser(f.Code, f.FullName, f.NationalId, f.Phone);
            TurkishMobileNumber.TryNormalize(f.Phone, out var e164);
            var member = new Member { MemberCode = f.Code, FullName = f.FullName, PhoneNumber = e164, Neighborhood = f.Neighborhood, UserId = user.Id };
            db.Users.Add(user);
            db.Members.Add(member);
            db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = roles[Roles.Farmer].Id });
            db.MemberOpeningBalances.Add(new MemberOpeningBalance
            {
                MemberId = member.Id,
                Amount = f.OpeningBalance,
                AsOfPeriod = new DateOnly(today.Year, today.Month, 1),
                Source = "DemoData",
            });
            members.Add(member);
        }

        // --- Firmalar, ürünler, fiyatlar ---
        var feedSupplier = new Supplier
        {
            Name = "Demo Yem ve Girdi A.Ş.",
            ContractStart = today.AddMonths(-8),
            ContractEnd = today.AddMonths(16),
            Note = "Uydurma demo firma.",
            CreatedAtUtc = nowUtc,
        };
        var milkSupplier = new Supplier
        {
            Name = "Demo Süt Ürünleri Ltd.",
            ContractStart = today.AddMonths(-8),
            Note = "Uydurma demo firma (süt alıcısı).",
            CreatedAtUtc = nowUtc,
        };
        db.Suppliers.AddRange(feedSupplier, milkSupplier);

        var products = new Dictionary<string, Product>();
        foreach (var p in DemoDataPlan.Products)
        {
            var product = new Product
            {
                Code = p.Code,
                Name = p.Name,
                Category = p.Category,
                Unit = ProductRules.UnitOf(p.Category),
                SupplierId = p.HasSupplier ? feedSupplier.Id : null,
                CreatedAtUtc = nowUtc,
            };
            db.Products.Add(product);
            products[p.Code] = product;
        }

        var accountant = staffUsers[Roles.Accounting];
        foreach (var p in DemoDataPlan.Prices(today))
        {
            var productId = p.ProductCode == WellKnownProducts.MilkCode ? WellKnownProducts.MilkId : products[p.ProductCode].Id;
            db.Prices.Add(new Price
            {
                ProductId = productId,
                EffectiveFrom = p.EffectiveFrom,
                UnitPrice = p.UnitPrice,
                Source = "Manual",
                CreatedByUserId = accountant.Id,
                CreatedAtUtc = nowUtc,
                CancelledAtUtc = p.Cancelled ? nowUtc : null,
                CancelledByUserId = p.Cancelled ? accountant.Id : null,
                CancelReason = p.Cancelled ? "Demo: yanlış girilmiş fiyat örneği" : null,
            });
        }

        // --- Süt kayıtları (kaynak: Çalışan; giren: demo Çalışan; bugün YOK) ---
        var employee = staffUsers[Roles.Employee];
        foreach (var e in DemoDataPlan.MilkEntries(today))
        {
            db.MilkRecords.Add(new MilkRecord
            {
                ClientRecordId = Guid.CreateVersion7(),
                MemberId = members[e.MemberIndex].Id,
                Date = e.Date,
                Shift = e.Shift,
                QuantityKg = e.Kg,
                Source = MilkSource.Employee,
                EnteredByUserId = employee.Id,
                CreatedAtUtc = nowUtc,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Demo verisi yüklendi: {Staff} personel, {Members} çiftçi, {Products} ürün, süt kayıtları ve fiyat geçmişi. Hesaplar aktivasyon bekliyor.",
            Staff.Count, Farmers.Count, DemoDataPlan.Products.Count);
    }

    private ApplicationUser NewUser(string userName, string fullName, string nationalId, string phone)
    {
        TurkishMobileNumber.TryNormalize(phone, out var e164);
        return new ApplicationUser
        {
            UserName = userName,
            NormalizedUserName = normalizer.NormalizeName(userName),
            FullName = fullName,
            PhoneNumber = e164,
            NationalIdEncrypted = protector.Encrypt(nationalId),
            NationalIdHash = protector.ComputeLookupHash(nationalId),
            IsActive = true,
            AccountStatus = AccountStatus.PendingActivation,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            CreatedAtUtc = time.GetUtcNow().UtcDateTime,
        };
    }
}
