using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// A4 + S29 = a (Sinan, 20 Dec 2026): the delivery owner's definitely shipped totals of some order lines, each in the unit the
/// caller measures that line in. Before this, a total recorded in another unit was silently counted as 0 (a bağlantı share could
/// then be released or decreased below what was really shipped). Now:
/// <list type="bullet">
/// <item>A total in the measured unit is added as it is; a zero total adds nothing whatever its unit (the house pattern,
/// <c>SalesDraftService.DeliveryProgress</c>).</item>
/// <item>A non-zero total in another unit is added only through the owner's VERIFIED conversion
/// (<see cref="ISalesShippedQuantityConversionPortV1"/>); without one the line's total is UNKNOWN (null) and the caller waits
/// (fail-closed: no release, no decrease, no figure).</item>
/// <item>A negative total, delivered above shipped, a negative converted quantity, an answer of another company, or an overflow is
/// a malformed owner answer: <see cref="SalesShippedAnswerInvalidException"/>.</item>
/// </list>
/// A line the owner holds nothing for is 0 (the port's contract). Lines not asked for are ignored.
/// </summary>
internal static class SalesShippedInUnit
{
    public static async Task<IReadOnlyDictionary<Guid, decimal?>> SumAsync(Guid companyId,
        IEnumerable<SalesOrderDeliveryReadAnswerV1> answers, IReadOnlyDictionary<Guid, Guid> measuredUnitByLine,
        ISalesShippedQuantityConversionPortV1? conversion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(answers);
        ArgumentNullException.ThrowIfNull(measuredUnitByLine);
        var totals = measuredUnitByLine.Keys.ToDictionary(line => line, _ => (decimal?)0m);
        foreach (var answer in answers)
        {
            if (answer is null || answer.Lines is null || answer.CompanyId != companyId)
            {
                throw new SalesShippedAnswerInvalidException();
            }

            foreach (var entry in answer.Lines)
            {
                if (entry is null || entry.ShippedQuantity < 0m || entry.DeliveredQuantity < 0m
                    || entry.DeliveredQuantity > entry.ShippedQuantity)
                {
                    throw new SalesShippedAnswerInvalidException();
                }

                if (!measuredUnitByLine.TryGetValue(entry.OrderLineId, out var unitId) || entry.ShippedQuantity == 0m
                    || totals[entry.OrderLineId] is null)
                {
                    continue;
                }

                decimal? quantity = entry.ShippedQuantity;
                if (entry.UnitId != unitId)
                {
                    var converted = conversion is null
                        ? SalesShippedQuantityConversionV1.Unknown
                        : await conversion.ConvertAsync(answer.OrderId, entry.OrderLineId, entry.ShippedQuantity, entry.UnitId, unitId,
                            cancellationToken) ?? SalesShippedQuantityConversionV1.Unknown;
                    if (converted.Converted && converted.Quantity is < 0m)
                    {
                        throw new SalesShippedAnswerInvalidException();
                    }

                    quantity = converted.Converted ? converted.Quantity : null;
                }

                try
                {
                    totals[entry.OrderLineId] = quantity is { } value ? checked(totals[entry.OrderLineId]!.Value + value) : null;
                }
                catch (OverflowException)
                {
                    throw new SalesShippedAnswerInvalidException();
                }
            }
        }

        return totals;
    }
}

/// <summary>A malformed delivery owner answer (negative, delivered above shipped, another company, overflow).</summary>
internal sealed class SalesShippedAnswerInvalidException() : Exception("Teslimat sahibinin sevk cevabı biçimsiz.");
