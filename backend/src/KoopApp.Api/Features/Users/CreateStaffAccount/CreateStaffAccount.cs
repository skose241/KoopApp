using FluentValidation;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Features.Auth;
using KoopApp.Api.Features.Members.Import;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using KoopApp.Domain.Members;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Features.Users.CreateStaffAccount;

/// <summary>
/// Personel hesabı açar. Hesap "aktive edilmemiş" doğar ve ROLSÜZDÜR; kişi mevcut ilk giriş akışıyla (TC + telefon, SMS kodu, PIN)
/// kendi PIN'ini belirler. Rol ayrıca atanır (mali rol onay gerektirir).
/// </summary>
public sealed record CreateStaffAccountCommand(string NationalId, string FullName, string PhoneNumber);

public sealed class CreateStaffAccountValidator : AbstractValidator<CreateStaffAccountCommand>
{
    public CreateStaffAccountValidator(IOptions<MemberImportOptions> importOptions)
    {
        // Üye içe aktarmayla AYNI TC kuralı (geliştirmede sahte TC için aynı bayrak): tek doğruluk kaynağı.
        var validateChecksum = importOptions.Value.ValidateNationalIdChecksum;
        RuleFor(x => x.NationalId).NotEmpty().WithMessage("TC kimlik no gerekli.")
            .Must(v => v is { Length: 11 } && v.All(char.IsAsciiDigit)).WithMessage("TC kimlik no 11 haneli olmalı.")
            .Must(v => !validateChecksum || NationalIdValidator.IsValid(v)).WithMessage("TC kimlik no geçerli değil.");
        RuleFor(x => x.FullName).NotEmpty().WithMessage("Ad soyad gerekli.").MaximumLength(200).WithMessage("Ad soyad en fazla 200 karakter olabilir.");
        RuleFor(x => x.PhoneNumber).PhoneFormat();
    }
}

internal sealed class CreateStaffAccountHandler(
    KoopAppDbContext db,
    INationalIdProtector protector,
    ILookupNormalizer normalizer,
    IAuditEvents audit,
    TimeProvider time) : ICommandHandler<CreateStaffAccountCommand, UserResult<Guid>>
{
    public async Task<UserResult<Guid>> HandleAsync(CreateStaffAccountCommand command, CancellationToken cancellationToken)
    {
        var phone = AuthInputRules.NormalizePhone(command.PhoneNumber);
        var hash = protector.ComputeLookupHash(command.NationalId);

        // TC çakışması: kişi zaten üye/personel olabilir; ikinci hesap AÇILMAZ (TC tek hesapta). Üye ise rol atanır (ilke 2).
        if (await db.Users.AnyAsync(u => u.NationalIdHash == hash, cancellationToken))
        {
            return UserResult<Guid>.Fail(UserFailure.NationalIdInUse);
        }

        if (await PhoneInUseAsync(db, phone, null, cancellationToken))
        {
            return UserResult<Guid>.Fail(UserFailure.PhoneInUse);
        }

        var user = new ApplicationUser
        {
            // Kullanıcı adı yalnızca Identity'nin zorunlu alanıdır (giriş TC ile); kişisel veri içermez.
            FullName = command.FullName.Trim(),
            PhoneNumber = phone,
            NationalIdEncrypted = protector.Encrypt(command.NationalId),
            NationalIdHash = hash,
            IsActive = true,
            AccountStatus = AccountStatus.PendingActivation,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            CreatedAtUtc = time.GetUtcNow().UtcDateTime,
        };
        user.UserName = "staff-" + user.Id.ToString("N");
        user.NormalizedUserName = normalizer.NormalizeName(user.UserName);

        db.Users.Add(user);
        audit.Record(db, AuditActions.StaffAccountCreated, AuditEntityTypes.User, user.Id.ToString(), AuditCategory.Technical, null);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation } pg)
        {
            // Aynı anda yapılan başka bir istek aynı TC/telefonu yazdı (yarış).
            return UserResult<Guid>.Fail(pg.ConstraintName?.Contains("PhoneNumber", StringComparison.Ordinal) == true
                ? UserFailure.PhoneInUse
                : UserFailure.NationalIdInUse);
        }

        return UserResult<Guid>.Ok(user.Id);
    }

    /// <summary>Telefon başka bir hesaba (kullanıcı) ya da başka bir üyeye ait mi? <paramref name="exceptUserId"/> hariç.</summary>
    internal static async Task<bool> PhoneInUseAsync(KoopAppDbContext db, string phoneE164, Guid? exceptUserId, CancellationToken cancellationToken)
        => await db.Users.AnyAsync(u => u.PhoneNumber == phoneE164 && (exceptUserId == null || u.Id != exceptUserId.Value), cancellationToken)
           || await db.Members.AnyAsync(m => m.PhoneNumber == phoneE164 && (exceptUserId == null || m.UserId != exceptUserId.Value), cancellationToken);
}
