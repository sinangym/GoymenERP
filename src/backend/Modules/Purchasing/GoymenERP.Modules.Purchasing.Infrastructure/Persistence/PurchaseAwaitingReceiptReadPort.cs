using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// The Purchasing-owned goods-receipt queue (<see cref="IPurchaseAwaitingReceiptReadPortV1"/>) over Purchasing's own company-filtered
/// rows, in ONE SQL statement per page: the APPROVED orders' non-service lines whose remaining is above zero — the same filter and
/// formula as <see cref="PurchaseOpenLineReadPort"/> — with the order's document number and the earliest date of the line's CURRENT
/// delivery schedule (its latest schedule revision; a correlated subquery, never a read per row). Newest order first, then line number;
/// the keyset cursor is the open-line reader's (company-bound). Untracked; writes nothing. A stored value above its unit's scale or a
/// row of another company fails closed.
/// </summary>
internal sealed class PurchaseAwaitingReceiptReadPort(PurchasingDbContext dbContext, ICompanyContext companyContext)
    : IPurchaseAwaitingReceiptReadPortV1
{
    private const int ApprovedStatus = (int)PurchaseOrderStatus.Approved;

    public async Task<PurchaseAwaitingReceiptPageV1> ListAsync(int pageSize, string? cursor, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            throw new InvalidOperationException("Kabul bekleyen satırlar yalnız çözümlenmiş şirket bağlamında okunur.");
        }

        if (pageSize is < 1 or > PurchaseOpenLineReadPort.MaximumLinePageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize));
        }

        var companyId = companyContext.CompanyId;
        var slices = dbContext.DeliverySlices.AsNoTracking();
        var query =
            from line in dbContext.OrderLines.AsNoTracking()
            join order in dbContext.Orders.AsNoTracking() on new { line.CompanyId, Id = line.OrderId } equals new { order.CompanyId, order.Id }
            where order.CompanyId == companyId && order.Status == ApprovedStatus && !line.IsService
                && line.Ordered + line.AcceptedExcess - line.Technical - line.Accepted - line.Cancelled - line.Closed - line.DefinitiveReturned > 0m
            select new
            {
                order.CompanyId,
                OrderId = order.Id,
                order.CreatedAtUtc,
                order.DocumentNumber,
                order.SupplierPartyId,
                line.LineId,
                line.LineNo,
                line.ProductId,
                line.ProductVersion,
                line.UnitId,
                line.UnitIsKilogram,
                line.Ordered,
                line.Technical,
                line.Accepted,
                line.Cancelled,
                line.Closed,
                line.DefinitiveReturned,
                line.AcceptedExcess,
                DeliveryDate = slices
                    .Where(slice => slice.CompanyId == line.CompanyId && slice.OrderId == line.OrderId && slice.LineId == line.LineId
                        && slice.OrderVersionAfter == slices
                            .Where(latest => latest.CompanyId == line.CompanyId && latest.OrderId == line.OrderId && latest.LineId == line.LineId)
                            .Max(latest => latest.OrderVersionAfter))
                    .Min(slice => (DateOnly?)slice.DeliveryDate),
            };

        if (cursor is not null)
        {
            var (createdAtUtc, orderId, lineNo) = PurchaseOpenLineReadPort.Cursor.Decode(cursor, companyId);
            query = query.Where(row => row.CreatedAtUtc < createdAtUtc
                || (row.CreatedAtUtc == createdAtUtc && (row.OrderId.CompareTo(orderId) < 0 || (row.OrderId == orderId && row.LineNo > lineNo))));
        }

        var rows = await query
            .OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.OrderId).ThenBy(row => row.LineNo)
            .Take(pageSize + 1)
            .ToListAsync(cancellationToken);
        var hasMore = rows.Count > pageSize;
        var page = hasMore ? rows.Take(pageSize).ToList() : rows;
        var items = new List<PurchaseAwaitingReceiptRowV1>(page.Count);
        foreach (var row in page)
        {
            if (row.CompanyId != companyId || string.IsNullOrWhiteSpace(row.ProductVersion))
            {
                throw new InvalidOperationException("Kayıtlı alış satırı okunamadı.");
            }

            var unit = row.UnitIsKilogram ? QuantityUnit.Kilogram : QuantityUnit.Piece;
            var committed = row.Ordered - row.Technical;
            items.Add(new PurchaseAwaitingReceiptRowV1(row.CompanyId, row.OrderId, row.DocumentNumber, row.SupplierPartyId, row.LineId,
                row.LineNo, row.ProductId, row.ProductVersion, row.UnitId,
                row.UnitIsKilogram ? PurchaseAwaitingReceiptUnitKindsV1.Kilogram : PurchaseAwaitingReceiptUnitKindsV1.Piece,
                Text(committed, unit), Text(row.Accepted, unit),
                Text(committed + row.AcceptedExcess - row.Accepted - row.Cancelled - row.Closed - row.DefinitiveReturned, unit),
                row.DeliveryDate));
        }

        var last = page.LastOrDefault();
        return new PurchaseAwaitingReceiptPageV1(items,
            hasMore && last is not null ? PurchaseOpenLineReadPort.Cursor.Encode(companyId, last.CreatedAtUtc, last.OrderId, last.LineNo) : null);
    }

    private static string Text(decimal value, QuantityUnit unit) => Quantity.Of(value, unit).Value.ToString(CultureInfo.InvariantCulture);
}
