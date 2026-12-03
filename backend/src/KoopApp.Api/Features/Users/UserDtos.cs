using System.Text.Json.Serialization;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Users;

/// <summary>Kişide bulunan rol. IsFinancial: rolün izin içeriğinden hesaplanır (rol adından değil).</summary>
public sealed record UserRoleItem(Guid RoleId, string Name, string DisplayName, bool IsFinancial);

/// <summary>Kişi için bekleyen mali rol önerisi (Admin listesinde görünür).</summary>
public sealed record PendingProposalItem(
    Guid ProposalId, Guid RoleId, string RoleName, string RoleDisplayName,
    Guid ProposedByUserId, string ProposedByName, DateTime ProposedAtUtc);

/// <summary>
/// Kullanıcı listesi satırı. TC yalnızca maskeli (ör. 104******12); telefon HİÇ gösterilmez (ayrıntı: belge, ilke 10 — telefon
/// yalnızca telefon değiştirme izniyle ele alınır).
/// </summary>
public sealed record UserListItem(
    Guid Id,
    string FullName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NationalIdMasked,
    bool IsActive,
    AccountStatus AccountStatus,
    bool IsMember,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MemberCode,
    IReadOnlyList<UserRoleItem> Roles,
    IReadOnlyList<PendingProposalItem> PendingProposals);

internal static class UserListMapping
{
    /// <summary>Kullanıcı kimliklerine göre satırları üretir (roller, bekleyen öneriler, üyelik bilgisi toplu yüklenir).</summary>
    public static async Task<IReadOnlyList<UserListItem>> BuildAsync(
        KoopAppDbContext db, INationalIdProtector protector, IReadOnlyList<Guid> userIds, CancellationToken cancellationToken)
    {
        var users = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.NationalIdEncrypted, u.IsActive, u.AccountStatus })
            .ToListAsync(cancellationToken);

        var roles = await AccessSupport.LoadRolesAsync(db, cancellationToken);
        var userRoles = (await db.UserRoles.AsNoTracking().Where(ur => userIds.Contains(ur.UserId)).ToListAsync(cancellationToken))
            .ToLookup(ur => ur.UserId, ur => ur.RoleId);
        var members = (await db.Members.AsNoTracking().Where(m => userIds.Contains(m.UserId)).Select(m => new { m.UserId, m.MemberCode }).ToListAsync(cancellationToken))
            .ToDictionary(m => m.UserId, m => m.MemberCode);

        var proposals = await (
            from p in db.RoleAssignmentProposals.AsNoTracking()
            where p.Status == ProposalStatus.Pending && userIds.Contains(p.TargetUserId)
            join proposer in db.Users on p.ProposedByUserId equals proposer.Id
            orderby p.ProposedAtUtc
            select new { p.Id, p.TargetUserId, p.RoleId, p.ProposedByUserId, ProposerName = proposer.FullName, p.ProposedAtUtc })
            .ToListAsync(cancellationToken);
        var proposalsByUser = proposals.ToLookup(p => p.TargetUserId);

        var byId = users.ToDictionary(u => u.Id);
        return userIds.Where(byId.ContainsKey).Select(id =>
        {
            var u = byId[id];
            return new UserListItem(
                u.Id,
                u.FullName,
                u.NationalIdEncrypted is null ? null : protector.Mask(protector.Decrypt(u.NationalIdEncrypted)),
                u.IsActive,
                u.AccountStatus,
                members.ContainsKey(u.Id),
                members.GetValueOrDefault(u.Id),
                userRoles[u.Id].Where(roles.ContainsKey).Select(rid => roles[rid])
                    .OrderBy(r => r.DisplayName, StringComparer.CurrentCulture)
                    .Select(r => new UserRoleItem(r.Id, r.Name, r.DisplayName, r.IsFinancial)).ToList(),
                proposalsByUser[u.Id].Where(p => roles.ContainsKey(p.RoleId))
                    .Select(p => new PendingProposalItem(p.Id, p.RoleId, roles[p.RoleId].Name, roles[p.RoleId].DisplayName,
                        p.ProposedByUserId, p.ProposerName, p.ProposedAtUtc)).ToList());
        }).ToList();
    }
}
