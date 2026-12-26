using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// A4 + S29 = a: the delivery owner's definitely shipped totals of some order lines, each in the unit the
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
        ISalesShippedQuantityConversionPortV1? conversion, CancellationToken cancellationToken) =>
        (await SumLinkedAsync(companyId, answers, measuredUnitByLine, conversion, cancellationToken))
            .ToDictionary(pair => pair.Key, pair => pair.Value?.Total);

    /// <summary>
    /// S29 recorded link: as <see cref="SumAsync"/>, with the part linked to each shipment request (converted like the total; a
    /// part that cannot be converted makes the line unknown) and whether any part was shipped on lines older than the link. A part
    /// that is negative, or parts that add up to more than the entry's shipped total, are a malformed answer.
    /// </summary>
    public static async Task<IReadOnlyDictionary<Guid, SalesLineShipped?>> SumLinkedAsync(Guid companyId,
        IEnumerable<SalesOrderDeliveryReadAnswerV1> answers, IReadOnlyDictionary<Guid, Guid> measuredUnitByLine,
        ISalesShippedQuantityConversionPortV1? conversion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(answers);
        ArgumentNullException.ThrowIfNull(measuredUnitByLine);
        var totals = measuredUnitByLine.Keys.ToDictionary(line => line, _ => (decimal?)0m);
        var linked = measuredUnitByLine.Keys.ToDictionary(line => line, _ => new Dictionary<Guid, decimal>());
        var unmarked = new HashSet<Guid>();
        foreach (var answer in answers)
        {
            if (answer is null || answer.Lines is null || answer.CompanyId != companyId)
            {
                throw new SalesShippedAnswerInvalidException();
            }

            foreach (var entry in answer.Lines)
            {
                if (entry is null || entry.ShippedQuantity < 0m || entry.DeliveredQuantity < 0m
                    || entry.DeliveredQuantity > entry.ShippedQuantity || !LinksFit(entry))
                {
                    throw new SalesShippedAnswerInvalidException();
                }

                if (!measuredUnitByLine.TryGetValue(entry.OrderLineId, out var unitId) || entry.ShippedQuantity == 0m
                    || totals[entry.OrderLineId] is null)
                {
                    continue;
                }

                if (entry.UnmarkedShippedQuantity > 0m)
                {
                    unmarked.Add(entry.OrderLineId);
                }

                var quantity = await InUnitAsync(answer.OrderId, entry, entry.ShippedQuantity, unitId, conversion, cancellationToken);
                var parts = new List<(Guid RequestId, decimal Quantity)>();
                foreach (var part in entry.ShippedByRequest ?? [])
                {
                    if (part.ShippedQuantity == 0m)
                    {
                        continue;
                    }

                    var converted = await InUnitAsync(answer.OrderId, entry, part.ShippedQuantity, unitId, conversion, cancellationToken);
                    if (converted is null)
                    {
                        quantity = null;
                        break;
                    }

                    parts.Add((part.RequestId, converted.Value));
                }

                try
                {
                    totals[entry.OrderLineId] = quantity is { } value ? checked(totals[entry.OrderLineId]!.Value + value) : null;
                    foreach (var (requestId, part) in parts)
                    {
                        linked[entry.OrderLineId][requestId] = checked(linked[entry.OrderLineId].GetValueOrDefault(requestId) + part);
                    }
                }
                catch (OverflowException)
                {
                    throw new SalesShippedAnswerInvalidException();
                }
            }
        }

        return totals.ToDictionary(pair => pair.Key, pair => pair.Value is { } total
            ? new SalesLineShipped(total, linked[pair.Key], unmarked.Contains(pair.Key))
            : (SalesLineShipped?)null);
    }

    private static bool LinksFit(SalesOrderLineDeliveryV1 entry)
    {
        if (entry.UnmarkedShippedQuantity is < 0m || entry.UnmarkedShippedQuantity > entry.ShippedQuantity)
        {
            return false;
        }

        if (entry.ShippedByRequest is null)
        {
            return true;
        }

        var sum = 0m;
        foreach (var part in entry.ShippedByRequest)
        {
            if (part is null || part.RequestId == Guid.Empty || part.ShippedQuantity < 0m)
            {
                return false;
            }

            sum += part.ShippedQuantity;
        }

        return sum + (entry.UnmarkedShippedQuantity ?? 0m) <= entry.ShippedQuantity;
    }

    private static async Task<decimal?> InUnitAsync(Guid orderId, SalesOrderLineDeliveryV1 entry, decimal quantity, Guid unitId,
        ISalesShippedQuantityConversionPortV1? conversion, CancellationToken cancellationToken)
    {
        if (entry.UnitId == unitId)
        {
            return quantity;
        }

        var converted = conversion is null
            ? SalesShippedQuantityConversionV1.Unknown
            : await conversion.ConvertAsync(orderId, entry.OrderLineId, quantity, entry.UnitId, unitId, cancellationToken)
                ?? SalesShippedQuantityConversionV1.Unknown;
        if (converted.Converted && converted.Quantity is < 0m)
        {
            throw new SalesShippedAnswerInvalidException();
        }

        return converted.Converted ? converted.Quantity : null;
    }
}

/// <summary>A malformed delivery owner answer (negative, delivered above shipped, another company, overflow).</summary>
internal sealed class SalesShippedAnswerInvalidException() : Exception("Teslimat sahibinin sevk cevabı biçimsiz.");
