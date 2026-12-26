using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

/// <summary>
/// S29 recorded link: per (order, order line, unit) the shipped quantity of the lines linked to each Sales shipment request and the
/// shipped quantity of the lines recorded with neither a link nor the independent declaration (lines older than the link). One
/// grouped statement over the same company-filtered lines as the totals; a zero shipped group is left out.
/// </summary>
internal static class LogisticsShipmentRequestLinks
{
    public sealed record Answer(IReadOnlyList<SalesShipmentRequestShippedV1> ByRequest, decimal Unmarked);

    public static async Task<Dictionary<(Guid OrderId, Guid LineId, Guid UnitId), Answer>> ReadAsync(LogisticsDbContext dbContext,
        IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken)
    {
        var groups = await dbContext.Lines.AsNoTracking()
            .Where(line => orderIds.Contains(line.SourceOrderId) && line.Shipped > 0m
                && (line.SalesShipmentRequestId != null || !line.IsIndependentShipment))
            .GroupBy(line => new { line.SourceOrderId, line.SourceOrderLineId, line.UnitId, line.SalesShipmentRequestId })
            .Select(group => new
            {
                group.Key.SourceOrderId,
                group.Key.SourceOrderLineId,
                group.Key.UnitId,
                group.Key.SalesShipmentRequestId,
                Shipped = group.Sum(line => line.Shipped),
            })
            .ToListAsync(cancellationToken);
        return groups
            .GroupBy(group => (group.SourceOrderId, group.SourceOrderLineId, group.UnitId))
            .ToDictionary(group => group.Key, group => new Answer(
                [.. group.Where(item => item.SalesShipmentRequestId is not null)
                    .OrderBy(item => item.SalesShipmentRequestId)
                    .Select(item => new SalesShipmentRequestShippedV1(item.SalesShipmentRequestId!.Value, item.Shipped))],
                group.Where(item => item.SalesShipmentRequestId is null).Sum(item => item.Shipped)));
    }

    public static IReadOnlyList<SalesShipmentRequestShippedV1> ByRequestOf(
        Dictionary<(Guid OrderId, Guid LineId, Guid UnitId), Answer> links, Guid orderId, Guid lineId, Guid unitId) =>
        links.TryGetValue((orderId, lineId, unitId), out var answer) ? answer.ByRequest : [];

    public static decimal UnmarkedOf(
        Dictionary<(Guid OrderId, Guid LineId, Guid UnitId), Answer> links, Guid orderId, Guid lineId, Guid unitId) =>
        links.TryGetValue((orderId, lineId, unitId), out var answer) ? answer.Unmarked : 0m;
}
