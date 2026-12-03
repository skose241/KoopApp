using System.Text.Json.Serialization;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Security;

namespace KoopApp.Api.Features.Members;

/// <summary>
/// Üye yanıtı. Id, MemberCode ve FullName her zaman vardır (UserId: kişinin hesap kimliği; pasifleştirme/telefon değişikliği uçları bunu kullanır); diğer alanlar yalnızca TAM görünümde dolu gelir
/// (temel görünümde — ör. kasiyer — hiç yazılmaz). TC hiçbir zaman açık gelmez, yalnızca maskeli (ör. 104******12).
/// </summary>
public sealed record MemberDto(
    Guid Id,
    string MemberCode,
    string FullName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? UserId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NationalIdMasked,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PhoneNumber,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Neighborhood,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AccountStatus? AccountStatus,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? IsActive);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public enum MemberView
{
    /// <summary>Id, üye kodu, ad (Members.Records.View.Basic).</summary>
    Basic,

    /// <summary>Tüm alanlar, TC maskeli (Members.Records.View.All / View.Own).</summary>
    Full,
}

internal static class MemberMapping
{
    /// <summary>Üye + hesap durumu -> DTO. Full görünümde TC çözülüp MASKELENİR; açık hali dışarı çıkmaz.</summary>
    public static MemberDto ToDto(Member member, AccountStatus accountStatus, string? nationalIdEncrypted, MemberView view, INationalIdProtector protector)
        => view == MemberView.Basic
            ? new MemberDto(member.Id, member.MemberCode, member.FullName, null, null, null, null, null, null)
            : new MemberDto(
                member.Id, member.MemberCode, member.FullName, member.UserId,
                nationalIdEncrypted is null ? null : protector.Mask(protector.Decrypt(nationalIdEncrypted)),
                member.PhoneNumber, member.Neighborhood, accountStatus, member.IsActive);
}
