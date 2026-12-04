using FluentValidation;
using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Domain.Milk;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Milk.Records;

internal static class MilkRecordChangeRules
{
    public const int MaxReasonLength = 500;

    public static void ReasonRule<T>(IRuleBuilder<T, string> rule)
        => rule.NotEmpty().WithMessage("Gerekçe zorunlu.")
            .Must(r => r is null || r.Trim().Length >= 3).WithMessage("Gerekçe en az 3 karakter olmalı.")
            .MaximumLength(MaxReasonLength).WithMessage($"Gerekçe en fazla {MaxReasonLength} karakter olabilir.");

    /// <summary>
    /// Düzeltme ve silmenin ORTAK yetki + kilit kontrolü: tek kontrol noktası. Faz 3 hakediş kilidi IMilkPeriodLock ile buraya (ve ekleme yoluna) girer.
    /// </summary>
    public static async Task<ApiFailure?> CheckAsync(MilkRecord record, MilkEditAccess access, IMilkPeriodLock periodLock, CancellationToken ct)
    {
        if (!access.CanEdit(record.EnteredByUserId, record.CreatedAtUtc))
        {
            var code = access.DenialCode(record.EnteredByUserId, record.CreatedAtUtc);
            return ApiFailure.Forbidden(
                code == ApiErrorCodes.MilkEditDayPassed
                    ? "Kaydı yalnızca girildiği gün içinde düzeltebilir/silebilirsiniz; sonrasında Muhasebe düzeltir."
                    : "Yalnızca kendi girdiğiniz kaydı düzeltebilir/silebilirsiniz; başkasının kaydını Muhasebe düzeltir.",
                code);
        }

        if (await periodLock.IsLockedAsync(record.Date, ct))
        {
            return ApiFailure.Conflict("Bu kaydın ayı kilitli (hakediş onaylanmış); değiştirilemez. Düzeltme sonraki aya düzeltme kaydı olarak girilir.", ApiErrorCodes.PeriodLocked);
        }

        return null;
    }
}

// ---------- Düzeltme ----------

/// <summary>Yalnızca miktar ve not düzeltilir; üye/tarih/vardiya değişecekse kayıt silinip doğrusu girilir.</summary>
public sealed record CorrectMilkRecordCommand(Guid Id, decimal QuantityKg, string? Note, string Reason);

public sealed class CorrectMilkRecordValidator : AbstractValidator<CorrectMilkRecordCommand>
{
    public CorrectMilkRecordValidator()
    {
        RuleFor(x => x.QuantityKg).Custom((q, ctx) =>
        {
            switch (MilkRules.CheckQuantity(q))
            {
                case MilkRules.QuantityCheck.NotPositive:
                    ctx.AddFailure("Miktar 0'dan büyük olmalı. Kaydı kaldırmak için silin.");
                    break;
                case MilkRules.QuantityCheck.TooManyDecimals:
                    ctx.AddFailure("Miktar en fazla 2 ondalık basamaklı olabilir.");
                    break;
                case MilkRules.QuantityCheck.TooLarge:
                    ctx.AddFailure($"Miktar tek vardiyada en fazla {MilkRules.MaxKgPerShift:0} kg olabilir.");
                    break;
            }
        });
        RuleFor(x => x.Note).MaximumLength(MilkRules.MaxNoteLength).WithMessage($"Not en fazla {MilkRules.MaxNoteLength} karakter olabilir.");
        MilkRecordChangeRules.ReasonRule(RuleFor(x => x.Reason));
    }
}

internal sealed class CorrectMilkRecordHandler(
    KoopAppDbContext db, ICurrentUser user, TimeProvider time, IMilkPeriodLock periodLock, IAuditEvents audit)
    : ICommandHandler<CorrectMilkRecordCommand, Outcome<MilkRecordDto>>
{
    public async Task<Outcome<MilkRecordDto>> HandleAsync(CorrectMilkRecordCommand command, CancellationToken cancellationToken)
    {
        var record = await db.MilkRecords.SingleOrDefaultAsync(r => r.Id == command.Id && r.DeletedAtUtc == null, cancellationToken);
        if (record is null)
        {
            return Outcome<MilkRecordDto>.Fail(ApiFailure.NotFound("Süt kaydı bulunamadı.", ApiErrorCodes.MilkRecordNotFound));
        }

        var access = await MilkEditAccess.ResolveAsync(user, time, cancellationToken);
        if (await MilkRecordChangeRules.CheckAsync(record, access, periodLock, cancellationToken) is { } failure)
        {
            return Outcome<MilkRecordDto>.Fail(failure);
        }

        var newNote = string.IsNullOrWhiteSpace(command.Note) ? null : command.Note.Trim();
        if (record.QuantityKg != command.QuantityKg || record.Note != newNote)
        {
            var oldKg = record.QuantityKg;
            record.QuantityKg = command.QuantityKg;
            record.Note = newNote;
            record.UpdatedAtUtc = time.GetUtcNow().UtcDateTime;

            // Tekil "Updated" kaydı otomatik yazılır (eski/yeni miktar); bu olay GEREKÇEYİ ve neyin düzeltildiğini tek yerde taşır.
            audit.Record(db, AuditActions.MilkRecordCorrected, nameof(MilkRecord), record.Id.ToString(), AuditCategory.Financial, new
            {
                RecordId = record.Id,
                record.MemberId,
                record.Date,
                record.Shift,
                OldQuantityKg = oldKg,
                NewQuantityKg = record.QuantityKg,
                Reason = command.Reason.Trim(),
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        var row = await MilkRecordQueries.Project(db, MilkRecordQueries.Active(db).Where(r => r.Id == record.Id)).SingleAsync(cancellationToken);
        return Outcome<MilkRecordDto>.Ok(row.ToDto(access));
    }
}

// ---------- Silme ----------

public sealed record DeleteMilkRecordCommand(Guid Id, string Reason);

public sealed class DeleteMilkRecordValidator : AbstractValidator<DeleteMilkRecordCommand>
{
    public DeleteMilkRecordValidator() => MilkRecordChangeRules.ReasonRule(RuleFor(x => x.Reason));
}

/// <summary>Yumuşak silme: satır kalır, listelerden ve hesaplardan çıkar; gerekçe ve eski değer audit'e yazılır.</summary>
internal sealed class DeleteMilkRecordHandler(
    KoopAppDbContext db, ICurrentUser user, TimeProvider time, IMilkPeriodLock periodLock, IAuditEvents audit)
    : ICommandHandler<DeleteMilkRecordCommand, Outcome<bool>>
{
    public async Task<Outcome<bool>> HandleAsync(DeleteMilkRecordCommand command, CancellationToken cancellationToken)
    {
        var record = await db.MilkRecords.SingleOrDefaultAsync(r => r.Id == command.Id && r.DeletedAtUtc == null, cancellationToken);
        if (record is null)
        {
            return Outcome<bool>.Fail(ApiFailure.NotFound("Süt kaydı bulunamadı.", ApiErrorCodes.MilkRecordNotFound));
        }

        var access = await MilkEditAccess.ResolveAsync(user, time, cancellationToken);
        if (await MilkRecordChangeRules.CheckAsync(record, access, periodLock, cancellationToken) is { } failure)
        {
            return Outcome<bool>.Fail(failure);
        }

        var reason = command.Reason.Trim();
        record.DeletedAtUtc = time.GetUtcNow().UtcDateTime;
        record.DeletedByUserId = user.UserId;
        record.DeleteReason = reason;
        audit.Record(db, AuditActions.MilkRecordDeleted, nameof(MilkRecord), record.Id.ToString(), AuditCategory.Financial, new
        {
            RecordId = record.Id,
            record.MemberId,
            record.Date,
            record.Shift,
            OldQuantityKg = record.QuantityKg,
            Reason = reason,
        });
        await db.SaveChangesAsync(cancellationToken);
        return Outcome<bool>.Ok(true);
    }
}
