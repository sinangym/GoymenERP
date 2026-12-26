namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// A4 / S29 = a: "başka birimde kaydedilmiş sevk, doğrulanmış birim dönüşümüyle hesaba katılır; dönüşüm
/// karşılığı bilinmiyorsa pay bırakma bekler (fail-closed)". The owner's VERIFIED conversion of a line's definitely shipped total
/// from the unit it was recorded in to the unit the caller measures in (the bağlantı's or the order line's unit). Read-only, no
/// authority, the context company only. An unknown conversion answers <see cref="SalesShippedQuantityConversionV1.Unknown"/>,
/// never a guess. OPTIONAL: without a registered owner every shipment recorded in another unit is unknown, so the caller waits
///.
/// </summary>
public interface ISalesShippedQuantityConversionPortV1
{
    Task<SalesShippedQuantityConversionV1> ConvertAsync(Guid orderId, Guid orderLineId, decimal quantity, Guid fromUnitId, Guid toUnitId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The converted quantity, or <see cref="Unknown"/> (no verified conversion). <see cref="Source"/> names the owner's versioned source
/// the conversion was made from (product, card version, formula and table versions), so the evidence is never anonymous.
/// </summary>
public sealed record SalesShippedQuantityConversionV1(bool Converted, decimal? Quantity, string? Source = null)
{
    public static SalesShippedQuantityConversionV1 Unknown { get; } = new(false, null);
}
