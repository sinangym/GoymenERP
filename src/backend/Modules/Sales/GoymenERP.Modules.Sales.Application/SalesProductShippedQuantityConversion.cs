using System.Globalization;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// A4 / S29: the verified conversion of a sales shipment, registered by
/// <c>SalesContractCommitmentRegistration</c> over the host's Product conversion (<c>TrainCompletionHostComposition</c> registers
/// <see cref="IProductPurchaseUnitConversionV1"/>). Without the Product owner every shipment in another unit stays unknown and the
/// bağlantı waits (fail-closed).
/// <para>
/// The candidate is Product's card conversion (<see cref="IProductPurchaseUnitConversionV1"/>, contract
/// <see cref="ProductPurchaseUnitConversionContractV1.Version"/>): the card's units, its versioned dimension / weight table / policy
/// sources and the owner's deterministic calculator. It is accepted only when EXACT and on the line's own product card:
/// outcome Available, a quantity, no unconverted kilogram remainder (a whole-piece rounding is not a conversion of what was
/// shipped), and the source's product version equal to the order line's (a later card edit is not the line's conversion). Anything
/// else is unknown — never a guess. The answer names the source and its versions (<see cref="SalesShippedQuantityConversionV1.Source"/>).
/// The effective date is the company's business day (Europe/Istanbul).
/// </para>
/// </summary>
public sealed class SalesProductShippedQuantityConversion(
    IProductPurchaseUnitConversionV1? conversion,
    ISalesOrderDraftStore orders,
    TimeProvider timeProvider) : ISalesShippedQuantityConversionPortV1
{
    public async Task<SalesShippedQuantityConversionV1> ConvertAsync(Guid orderId, Guid orderLineId, decimal quantity, Guid fromUnitId,
        Guid toUnitId, CancellationToken cancellationToken = default)
    {
        if (conversion is null || quantity < 0m || fromUnitId == Guid.Empty || toUnitId == Guid.Empty)
        {
            return SalesShippedQuantityConversionV1.Unknown;
        }

        var draft = await orders.FindDraftAsync(orderId, cancellationToken);
        var line = draft?.AllLines.FirstOrDefault(item => item.Id == orderLineId);
        if (line is null)
        {
            return SalesShippedQuantityConversionV1.Unknown;
        }

        DateOnly today;
        try
        {
            today = SalesBusinessDay.DateOf(timeProvider.GetUtcNow());
        }
        catch (SalesBusinessDayUnavailableException)
        {
            return SalesShippedQuantityConversionV1.Unknown;
        }

        var result = await conversion.ConvertAsync(new ProductPurchaseUnitConversionRequestV1(line.Product.ProductId, quantity,
            fromUnitId, toUnitId, today), cancellationToken);
        if (result.Outcome != ProductPurchaseUnitConversionOutcomeV1.Available || result.Quantity is not { } converted || converted < 0m
            || result.RemainderKg is not (null or 0m) || result.Source is not { } source
            || source.ProductId != line.Product.ProductId
            || !string.Equals(source.ProductVersion, line.Product.ProductVersion, StringComparison.Ordinal))
        {
            return SalesShippedQuantityConversionV1.Unknown;
        }

        return new SalesShippedQuantityConversionV1(true, converted, string.Join(';',
            $"product:{source.ProductId:D}@{source.ProductVersion}",
            $"contract:v{source.ContractVersion.ToString(CultureInfo.InvariantCulture)}",
            $"formula:{source.FormulaVersion}",
            $"dimension:{source.DimensionVersion?.ToString(CultureInfo.InvariantCulture) ?? "-"}",
            $"weightTable:{source.WeightTableVersion?.ToString(CultureInfo.InvariantCulture) ?? "-"}",
            $"policy:{(source.PolicyId is { } policy ? $"{policy:D}@{source.PolicyVersion}" : "-")}"));
    }
}
