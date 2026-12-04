using FluentValidation;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Pricing.Suppliers;

internal static class SupplierMapping
{
    public static SupplierDto ToDto(Supplier s) => new(s.Id, s.Name, s.ContractStart, s.ContractEnd, s.Note);
}

public sealed record ListSuppliersQuery;

internal sealed class ListSuppliersHandler(KoopAppDbContext db) : IQueryHandler<ListSuppliersQuery, IReadOnlyList<SupplierDto>>
{
    public async Task<IReadOnlyList<SupplierDto>> HandleAsync(ListSuppliersQuery query, CancellationToken cancellationToken)
        => (await db.Suppliers.AsNoTracking().OrderBy(s => s.Name).ToListAsync(cancellationToken)).Select(SupplierMapping.ToDto).ToList();
}

/// <summary>Firma + sözleşme bilgisi. Yalnızca bilgi amaçlıdır; fiyat hesabını etkilemez.</summary>
public sealed record SaveSupplierRequest(string Name, DateOnly? ContractStart = null, DateOnly? ContractEnd = null, string? Note = null);

public interface ISupplierData
{
    string Name { get; }
    DateOnly? ContractStart { get; }
    DateOnly? ContractEnd { get; }
    string? Note { get; }
}

public abstract class SupplierRulesValidator<T> : AbstractValidator<T> where T : ISupplierData
{
    protected SupplierRulesValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Firma adı gerekli.").MaximumLength(200).WithMessage("Firma adı en fazla 200 karakter olabilir.");
        RuleFor(x => x.Note).MaximumLength(1000).WithMessage("Not en fazla 1000 karakter olabilir.");
        RuleFor(x => x.ContractEnd).Must((x, end) => end is null || x.ContractStart is null || end >= x.ContractStart)
            .WithMessage("Sözleşme bitişi başlangıçtan önce olamaz.");
    }
}

public sealed record CreateSupplierCommand(string Name, DateOnly? ContractStart, DateOnly? ContractEnd, string? Note) : ISupplierData;

public sealed class CreateSupplierValidator : SupplierRulesValidator<CreateSupplierCommand>;

internal sealed class CreateSupplierHandler(KoopAppDbContext db, TimeProvider time) : ICommandHandler<CreateSupplierCommand, Outcome<SupplierDto>>
{
    public async Task<Outcome<SupplierDto>> HandleAsync(CreateSupplierCommand command, CancellationToken cancellationToken)
    {
        var name = command.Name.Trim();
        if (await NameTaken(db, name, null, cancellationToken))
        {
            return Outcome<SupplierDto>.Fail(ApiFailure.Conflict("Bu adla bir firma zaten kayıtlı.", ApiErrorCodes.SupplierNameInUse));
        }

        var supplier = new Supplier
        {
            Name = name,
            ContractStart = command.ContractStart,
            ContractEnd = command.ContractEnd,
            Note = string.IsNullOrWhiteSpace(command.Note) ? null : command.Note.Trim(),
            CreatedAtUtc = time.GetUtcNow().UtcDateTime,
        };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync(cancellationToken);
        return Outcome<SupplierDto>.Ok(SupplierMapping.ToDto(supplier));
    }

    internal static Task<bool> NameTaken(KoopAppDbContext db, string name, Guid? exceptId, CancellationToken ct)
    {
        var lower = name.ToLowerInvariant();
        return db.Suppliers.AnyAsync(s => s.Name.ToLower() == lower && s.Id != exceptId, ct);
    }
}

public sealed record UpdateSupplierCommand(Guid Id, string Name, DateOnly? ContractStart, DateOnly? ContractEnd, string? Note) : ISupplierData;

public sealed class UpdateSupplierValidator : SupplierRulesValidator<UpdateSupplierCommand>;

internal sealed class UpdateSupplierHandler(KoopAppDbContext db) : ICommandHandler<UpdateSupplierCommand, Outcome<SupplierDto>>
{
    public async Task<Outcome<SupplierDto>> HandleAsync(UpdateSupplierCommand command, CancellationToken cancellationToken)
    {
        var supplier = await db.Suppliers.SingleOrDefaultAsync(s => s.Id == command.Id, cancellationToken);
        if (supplier is null)
        {
            return Outcome<SupplierDto>.Fail(ApiFailure.NotFound("Firma bulunamadı."));
        }

        var name = command.Name.Trim();
        if (await CreateSupplierHandler.NameTaken(db, name, supplier.Id, cancellationToken))
        {
            return Outcome<SupplierDto>.Fail(ApiFailure.Conflict("Bu adla başka bir firma zaten kayıtlı.", ApiErrorCodes.SupplierNameInUse));
        }

        supplier.Name = name;
        supplier.ContractStart = command.ContractStart;
        supplier.ContractEnd = command.ContractEnd;
        supplier.Note = string.IsNullOrWhiteSpace(command.Note) ? null : command.Note.Trim();
        await db.SaveChangesAsync(cancellationToken);
        return Outcome<SupplierDto>.Ok(SupplierMapping.ToDto(supplier));
    }
}

public sealed record DeleteSupplierCommand(Guid Id);

/// <summary>Firma, hiçbir ürüne bağlı değilse silinebilir (silme audit'e Deleted olarak düşer). Bağlıysa 409: önce ürünlerden ayrılmalı.</summary>
internal sealed class DeleteSupplierHandler(KoopAppDbContext db) : ICommandHandler<DeleteSupplierCommand, Outcome<bool>>
{
    public async Task<Outcome<bool>> HandleAsync(DeleteSupplierCommand command, CancellationToken cancellationToken)
    {
        var supplier = await db.Suppliers.SingleOrDefaultAsync(s => s.Id == command.Id, cancellationToken);
        if (supplier is null)
        {
            return Outcome<bool>.Fail(ApiFailure.NotFound("Firma bulunamadı."));
        }

        if (await db.Products.AnyAsync(p => p.SupplierId == supplier.Id, cancellationToken))
        {
            return Outcome<bool>.Fail(ApiFailure.Conflict("Bu firmaya bağlı ürünler var; önce ürünlerin firmasını değiştirin.", ApiErrorCodes.SupplierInUse));
        }

        db.Suppliers.Remove(supplier);
        await db.SaveChangesAsync(cancellationToken);
        return Outcome<bool>.Ok(true);
    }
}
