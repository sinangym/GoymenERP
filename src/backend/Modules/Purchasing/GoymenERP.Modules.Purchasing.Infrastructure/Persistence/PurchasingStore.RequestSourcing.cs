using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingStore
{
    public async Task<IReadOnlyList<StoredRequestLineSourcing>> ListRequestSourcingAsync(Guid requestId, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        ArgumentNullException.ThrowIfNull(visibility);
        var seesAll = PurchasingRecordVisibilityQueries.SeesAll(visibility);
        var actorId = visibility.ActorId;
        var generalKind = (int)PurchaseOrderLineKind.General;
        // One statement, so an order's status and its share come from the same snapshot; the tenant filter covers both tables.
        var rows = await (from order in dbContext.Orders.AsNoTracking()
                          join line in dbContext.OrderLines.AsNoTracking() on order.Id equals line.OrderId
                          where order.SourceRequestId == requestId && line.Kind == generalKind && line.SourceRequestLineId != null
                          orderby order.CreatedAtUtc, order.Id, line.LineNo
                          select new
                          {
                              order.DocumentNumber,
                              order.Status,
                              Line = line,
                              Seen = seesAll || (actorId != null && (order.CreatedBy == actorId || order.CurrentPreparedBy == actorId)),
                          })
            .ToListAsync(cancellationToken);
        // AG-006: the totals stay the company's (a request ordered by a colleague is not open to order again); only the orders the
        // reader sees are named.
        return [.. rows.GroupBy(row => row.Line.SourceRequestLineId!.Value).Select(group => new StoredRequestLineSourcing(group.Key,
            RequestLineOrderedShare(group.Where(row => row.Status is (int)PurchaseOrderStatus.Approved or (int)PurchaseOrderStatus.Cancelled)
                .Select(row => row.Line), group.Key),
            RequestLineOrderedShare(group.Where(row => row.Status == (int)PurchaseOrderStatus.Draft).Select(row => row.Line), group.Key),
            [.. group.Where(row => row.Seen).Select(row => new StoredRequestLineOrderShare(row.Line.OrderId, row.DocumentNumber, (PurchaseOrderStatus)row.Status,
                row.Line.LineId, row.Line.Ordered))]))];
    }
}
