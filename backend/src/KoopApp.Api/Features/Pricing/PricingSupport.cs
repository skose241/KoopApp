using FluentValidation;
using KoopApp.Api.Authorization;
using KoopApp.Domain.Milk;

namespace KoopApp.Api.Features.Pricing;

internal static class PricingSupport
{
    public static readonly DateOnly MinDate = new(2000, 1, 1);
    public static readonly DateOnly MaxDate = new(2100, 12, 31);

    public static DateOnly Today(TimeProvider time) => TurkeyTime.Today(time);

    /// <summary>Fiyat girme izni olan (Muhasebe) iptal gerekçesini ve işlemi yapan kişileri de görür.</summary>
    public static Task<bool> CanSeeDetailsAsync(ICurrentUser user, CancellationToken ct)
        => user.HasPermissionAsync(Permissions.ContractsPricesManage, ct);

    public static IRuleBuilderOptions<T, decimal> ValidUnitPrice<T>(this IRuleBuilder<T, decimal> rule)
        => rule
            .GreaterThan(0).WithMessage("Birim fiyat 0'dan büyük olmalı.")
            .LessThanOrEqualTo(ProductRules.MaxUnitPrice).WithMessage($"Birim fiyat en fazla {ProductRules.MaxUnitPrice:N0} olabilir.")
            .Must(p => decimal.Round(p, ProductRules.MaxUnitPriceDecimals) == p)
            .WithMessage($"Birim fiyat en fazla {ProductRules.MaxUnitPriceDecimals} ondalık basamaklı olabilir.");

    public static IRuleBuilderOptions<T, DateOnly> ValidPriceDate<T>(this IRuleBuilder<T, DateOnly> rule)
        => rule.Must(d => d >= MinDate && d <= MaxDate).WithMessage("Tarih 2000-2100 arasında olmalı.");
}
