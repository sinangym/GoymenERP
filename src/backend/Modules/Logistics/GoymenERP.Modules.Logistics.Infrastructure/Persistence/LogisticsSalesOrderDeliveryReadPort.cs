using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

/// <summary>
/// AT-024: the Logistics-owned answer to the Sales-declared <see cref="ISalesOrderDeliveryReadPortV1"/> — per Sales order
/// line (the D4 binding every loading-instruction line carries) and unit, the SHIPPED and DELIVERED totals Logistics
/// recorded, summed over every instruction of the context company. It reads Logistics's own company-filtered lines only
/// (another company's instructions are invisible, never a 403), untracked, and creates nothing: no attempt, audit, share
/// or version effect. The totals are the stored share totals the store moves in the same save as each appended share
/// (checked on every rebuild, <c>CK_LoadingInstructionLines_Shares</c>: delivered ≤ shipped ≤ loaded ≤ instructed), so a
/// replayed command or a repeated delivery id — which never appends a second share — is never counted twice.
/// <see cref="SalesOrderLineDeliveryV1.ShippedBy"/> (SAT-D216/SAT-D222, B-33) names the distinct, ordinally sorted actors who recorded the
/// shipment shares of the line and unit; a counted shipment without a recorded actor leaves it null (fail-closed), and nothing is
/// back-filled. The port carries no authority (LOG-4 D6): the Sales draft read measures its own name around the call.
/// </summary>
internal sealed class LogisticsSalesOrderDeliveryReadPort(LogisticsDbContext dbContext, ICompanyContext companyContext)
    : ISalesOrderDeliveryReadPortV1
{
    /// <summary>
    /// API-41: the per-order answers of up to <see cref="ISalesOrderDeliveryReadPortV1.MaximumBatchSize"/> orders in ONE grouped
    /// statement over the same company-filtered lines; every requested order answers (an empty list when nothing is recorded).
    /// </summary>
    public async Task<IReadOnlyList<SalesOrderDeliveryReadAnswerV1>> ReadOrdersDeliveriesAsync(IReadOnlyCollection<Guid> orderIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orderIds);
        cancellationToken.ThrowIfCancellationRequested();
        var companyId = RequireCompany();
        if (orderIds.Count > ISalesOrderDeliveryReadPortV1.MaximumBatchSize)
        {
            throw new ArgumentOutOfRangeException(nameof(orderIds),
                $"En fazla {ISalesOrderDeliveryReadPortV1.MaximumBatchSize} sipariş birlikte okunur.");
        }

        var ids = orderIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [.. orderIds.Distinct().Select(orderId => new SalesOrderDeliveryReadAnswerV1(companyId, orderId, []))];
        }

        var totals = await dbContext.Lines.AsNoTracking()
                .Where(line => ids.Contains(line.SourceOrderId))
                .GroupBy(line => new { line.SourceOrderId, line.SourceOrderLineId, line.UnitId })
                .Select(group => new
                {
                    group.Key.SourceOrderId,
                    group.Key.SourceOrderLineId,
                    group.Key.UnitId,
                    Shipped = group.Sum(line => line.Shipped),
                    Delivered = group.Sum(line => line.Delivered),
                })
                .ToListAsync(cancellationToken);
        var shippers = await ReadShippersAsync(ids, cancellationToken);
        var links = await LogisticsShipmentRequestLinks.ReadAsync(dbContext, ids, cancellationToken);
        return [.. orderIds.Distinct().Select(orderId => new SalesOrderDeliveryReadAnswerV1(companyId, orderId,
            [.. totals.Where(total => total.SourceOrderId == orderId)
                .OrderBy(total => total.SourceOrderLineId).ThenBy(total => total.UnitId)
                .Select(total => Line(orderId, total.SourceOrderLineId, total.UnitId, total.Shipped, total.Delivered, shippers, links))]))];
    }

    private Guid RequireCompany()
    {
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            // Without a server-resolved company there is no tenant filter to read under: refuse, never read unscoped.
            throw new InvalidOperationException("Teslimat okuması yalnız çözümlenmiş şirket bağlamında yapılır.");
        }

        return companyContext.CompanyId;
    }

    public async Task<SalesOrderDeliveryReadAnswerV1> ReadOrderDeliveriesAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var companyId = RequireCompany();
        if (orderId == Guid.Empty)
        {
            return new SalesOrderDeliveryReadAnswerV1(companyId, orderId, []);
        }

        var totals = await dbContext.Lines.AsNoTracking()
            .Where(line => line.SourceOrderId == orderId)
            .GroupBy(line => new { line.SourceOrderLineId, line.UnitId })
            .Select(group => new
            {
                group.Key.SourceOrderLineId,
                group.Key.UnitId,
                Shipped = group.Sum(line => line.Shipped),
                Delivered = group.Sum(line => line.Delivered),
            })
            .ToListAsync(cancellationToken);
        var shippers = await ReadShippersAsync([orderId], cancellationToken);
        var links = await LogisticsShipmentRequestLinks.ReadAsync(dbContext, [orderId], cancellationToken);

        return new SalesOrderDeliveryReadAnswerV1(companyId, orderId,
            [.. totals.OrderBy(total => total.SourceOrderLineId).ThenBy(total => total.UnitId)
                .Select(total => Line(orderId, total.SourceOrderLineId, total.UnitId, total.Shipped, total.Delivered, shippers, links))]);
    }

    /// <summary>One line's answer; S29: with the per-request shipped part and the part of lines older than the link.</summary>
    private static SalesOrderLineDeliveryV1 Line(Guid orderId, Guid lineId, Guid unitId, decimal shipped, decimal delivered,
        Dictionary<(Guid OrderId, Guid LineId, Guid UnitId), IReadOnlyList<string>?> shippers,
        Dictionary<(Guid OrderId, Guid LineId, Guid UnitId), LogisticsShipmentRequestLinks.Answer> links) =>
        new(lineId, unitId, shipped, delivered, ShippedByOf(shippers, orderId, lineId, unitId),
            LogisticsShipmentRequestLinks.ByRequestOf(links, orderId, lineId, unitId),
            LogisticsShipmentRequestLinks.UnmarkedOf(links, orderId, lineId, unitId));

    /// <summary>
    /// SAT-D216 / SAT-D222: the distinct actors who recorded the SHIPMENT shares (kind 2) of each (order, order line, unit), from the
    /// same company-filtered tables and the same statement family as the totals. A shipment share recorded before the actor column
    /// existed has no actor (never back-filled): its group is marked unknown so Sales refuses fail-closed instead of guessing.
    /// </summary>
    private async Task<Dictionary<(Guid OrderId, Guid LineId, Guid UnitId), IReadOnlyList<string>?>> ReadShippersAsync(
        IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken)
    {
        var shipments = await (from share in dbContext.Shares.AsNoTracking()
                join line in dbContext.Lines.AsNoTracking()
                    on new { share.CompanyId, share.InstructionId, share.LineId } equals new { line.CompanyId, line.InstructionId, line.LineId }
                where share.Kind == ShipmentKind && orderIds.Contains(line.SourceOrderId)
                select new { line.SourceOrderId, line.SourceOrderLineId, line.UnitId, share.RecordedBy })
            .Distinct()
            .ToListAsync(cancellationToken);
        return shipments
            .GroupBy(shipment => (shipment.SourceOrderId, shipment.SourceOrderLineId, shipment.UnitId))
            .ToDictionary(group => group.Key, group => group.Any(shipment => string.IsNullOrWhiteSpace(shipment.RecordedBy))
                ? null
                : (IReadOnlyList<string>?)[.. group.Select(shipment => shipment.RecordedBy!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]);
    }

    private static IReadOnlyList<string>? ShippedByOf(
        Dictionary<(Guid OrderId, Guid LineId, Guid UnitId), IReadOnlyList<string>?> shippers, Guid orderId, Guid lineId, Guid unitId) =>
        shippers.TryGetValue((orderId, lineId, unitId), out var named) ? named : null;

    /// <summary><see cref="LoadingShareKind.Shipped"/> as stored (<c>CK_LoadingShares_Kind</c>).</summary>
    private const int ShipmentKind = (int)LoadingShareKind.Shipped;
}
