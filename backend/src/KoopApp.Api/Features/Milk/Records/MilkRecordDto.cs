using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Milk.Records;

/// <param name="EnteredByName">Giren kullanıcının adı (kimin girdiği görüntülenebilsin); cihaz girişinde null.</param>
/// <param name="CanEdit">İsteği yapan kişi bu kaydı şimdi düzeltip silebilir mi (arayüzde düğme göstermek için; asıl denetim sunucudadır).</param>
public sealed record MilkRecordDto(
    Guid Id,
    Guid MemberId,
    string MemberCode,
    string MemberName,
    DateOnly Date,
    MilkShift Shift,
    decimal QuantityKg,
    MilkSource Source,
    Guid? EnteredByUserId,
    string? EnteredByName,
    string? Note,
    DateTime CreatedAtUtc,
    DateTime? UpdatedAtUtc,
    bool CanEdit);

internal sealed record MilkRecordRow(
    Guid Id, Guid MemberId, string MemberCode, string MemberName, DateOnly Date, MilkShift Shift, decimal QuantityKg,
    MilkSource Source, Guid? EnteredByUserId, string? EnteredByName, string? Note, DateTime CreatedAtUtc, DateTime? UpdatedAtUtc)
{
    public MilkRecordDto ToDto(MilkEditAccess access) => new(
        Id, MemberId, MemberCode, MemberName, Date, Shift, QuantityKg, Source, EnteredByUserId, EnteredByName, Note, CreatedAtUtc, UpdatedAtUtc,
        access.CanEdit(EnteredByUserId, CreatedAtUtc));
}

internal static class MilkRecordQueries
{
    /// <summary>Silinmemiş süt kayıtları (filtreler bunun üzerine eklenir, ardından <see cref="Project"/> çağrılır).</summary>
    public static IQueryable<MilkRecord> Active(KoopAppDbContext db) => db.MilkRecords.AsNoTracking().Where(r => r.DeletedAtUtc == null);

    /// <summary>Üye ve giren kullanıcı bilgisiyle (tek sorgu). Filtreler projeksiyondan ÖNCE uygulanmalıdır (EF çevirisi için).</summary>
    public static IQueryable<MilkRecordRow> Project(KoopAppDbContext db, IQueryable<MilkRecord> records)
        => from r in records
           join m in db.Members.AsNoTracking() on r.MemberId equals m.Id
           join u in db.Users.AsNoTracking() on r.EnteredByUserId equals u.Id into users
           from u in users.DefaultIfEmpty()
           select new MilkRecordRow(r.Id, r.MemberId, m.MemberCode, m.FullName, r.Date, r.Shift, r.QuantityKg, r.Source,
               r.EnteredByUserId, u.FullName, r.Note, r.CreatedAtUtc, r.UpdatedAtUtc);

    /// <summary>
    /// <see cref="Project"/> ile aynı, ama sıralama (tarih azalan, vardiya, üye kodu) select'ten ÖNCE yapılır:
    /// EF, kurucu ile oluşturulmuş kayıt üzerindeki sıralamayı SQL'e çeviremez.
    /// </summary>
    public static IQueryable<MilkRecordRow> ProjectOrdered(KoopAppDbContext db, IQueryable<MilkRecord> records)
        => from r in records
           join m in db.Members.AsNoTracking() on r.MemberId equals m.Id
           join u in db.Users.AsNoTracking() on r.EnteredByUserId equals u.Id into users
           from u in users.DefaultIfEmpty()
           orderby r.Date descending, r.Shift, m.MemberCode
           select new MilkRecordRow(r.Id, r.MemberId, m.MemberCode, m.FullName, r.Date, r.Shift, r.QuantityKg, r.Source,
               r.EnteredByUserId, u.FullName, r.Note, r.CreatedAtUtc, r.UpdatedAtUtc);
}
