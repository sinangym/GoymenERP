using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryStore : IInventoryPendingApprovalReaderV1
{
    public async Task<IReadOnlyList<InventoryStockCountPendingApprovalItemV1>> ReadStockCountsAsync(
        string excludingActorId,
        DateTimeOffset? afterSubmittedAtUtc,
        Guid? afterCountId,
        int limit,
        CancellationToken cancellationToken)
    {
        RequirePendingRead(excludingActorId, afterSubmittedAtUtc, afterCountId, limit);
        var query = dbContext.StockCounts.AsNoTracking()
            .Where(row => row.CountedKg != row.BookKg
                && row.RecordedBy != excludingActorId
                && !dbContext.StockCountDecisions.Any(decision => decision.CountId == row.Id));
        if (afterSubmittedAtUtc is not null && afterCountId is not null)
        {
            query = query.Where(row => row.RecordedAtUtc < afterSubmittedAtUtc.Value
                || row.RecordedAtUtc == afterSubmittedAtUtc.Value && row.Id.CompareTo(afterCountId.Value) > 0);
        }
        var rows = await (from row in query
                          join label in dbContext.Labels.AsNoTracking()
                              on new { row.CompanyId, row.LabelId }
                              equals new { label.CompanyId, LabelId = label.Id }
                          orderby row.RecordedAtUtc descending, row.Id
                          select new { Row = row, LabelCode = label.Code })
            .Take(limit)
            .ToListAsync(cancellationToken);

        return [.. rows.Select(item => StockCountPending(item.Row, item.LabelCode))];
    }

    public async Task<InventoryStockCountPendingApprovalItemV1?> ReadStockCountAsync(
        Guid countId,
        string excludingActorId,
        CancellationToken cancellationToken)
    {
        RequirePendingIdentity(countId, excludingActorId);
        var row = await (from candidate in dbContext.StockCounts.AsNoTracking()
                         join label in dbContext.Labels.AsNoTracking()
                             on new { candidate.CompanyId, candidate.LabelId }
                             equals new { label.CompanyId, LabelId = label.Id }
                         where candidate.Id == countId
                             && candidate.CountedKg != candidate.BookKg
                             && candidate.RecordedBy != excludingActorId
                             && !dbContext.StockCountDecisions.Any(decision => decision.CountId == candidate.Id)
                         select new { Row = candidate, LabelCode = label.Code })
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : StockCountPending(row.Row, row.LabelCode);
    }

    public async Task<IReadOnlyList<InventoryStockScrapPendingApprovalItemV1>> ReadStockScrapsAsync(
        string excludingActorId,
        DateTimeOffset? afterSubmittedAtUtc,
        Guid? afterScrapId,
        int limit,
        CancellationToken cancellationToken)
    {
        RequirePendingRead(excludingActorId, afterSubmittedAtUtc, afterScrapId, limit);
        var query = dbContext.StockScraps.AsNoTracking()
            .Where(row => row.RecordedBy != excludingActorId
                && !dbContext.StockScrapDecisions.Any(decision => decision.ScrapId == row.Id));
        if (afterSubmittedAtUtc is not null && afterScrapId is not null)
        {
            query = query.Where(row => row.RecordedAtUtc < afterSubmittedAtUtc.Value
                || row.RecordedAtUtc == afterSubmittedAtUtc.Value && row.Id.CompareTo(afterScrapId.Value) > 0);
        }
        var rows = await (from row in query
                          join label in dbContext.Labels.AsNoTracking()
                              on new { row.CompanyId, row.LabelId }
                              equals new { label.CompanyId, LabelId = label.Id }
                          orderby row.RecordedAtUtc descending, row.Id
                          select new { Row = row, LabelCode = label.Code })
            .Take(limit)
            .ToListAsync(cancellationToken);

        return [.. rows.Select(item => StockScrapPending(item.Row, item.LabelCode))];
    }

    public async Task<InventoryStockScrapPendingApprovalItemV1?> ReadStockScrapAsync(
        Guid scrapId,
        string excludingActorId,
        CancellationToken cancellationToken)
    {
        RequirePendingIdentity(scrapId, excludingActorId);
        var row = await (from candidate in dbContext.StockScraps.AsNoTracking()
                         join label in dbContext.Labels.AsNoTracking()
                             on new { candidate.CompanyId, candidate.LabelId }
                             equals new { label.CompanyId, LabelId = label.Id }
                         where candidate.Id == scrapId
                             && candidate.RecordedBy != excludingActorId
                             && !dbContext.StockScrapDecisions.Any(decision => decision.ScrapId == candidate.Id)
                         select new { Row = candidate, LabelCode = label.Code })
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : StockScrapPending(row.Row, row.LabelCode);
    }

    private static InventoryStockCountPendingApprovalItemV1 StockCountPending(
        StockCountRow row,
        string labelCode)
    {
        var view = StockCountView(row, decision: null);
        return new(
            view.CountId,
            view.CompanyId,
            view.LabelId,
            labelCode,
            view.LabelVersion,
            view.OwnerKind,
            view.OwnerId,
            view.CustodianKind,
            view.CustodianId,
            view.LocationId,
            view.ProductId,
            view.Block,
            view.BookKg,
            view.CountedKg,
            view.DifferenceKg,
            view.Reason,
            row.RecordedBy,
            view.RecordedAtUtc);
    }

    private static InventoryStockScrapPendingApprovalItemV1 StockScrapPending(
        StockScrapRow row,
        string labelCode)
    {
        if (row.QuantityKind == 2)
        {
            var native = BaseStockScrapView(row, decision: null);
            return new(native.ScrapId, native.CompanyId, native.LabelId, labelCode, native.LabelVersion, native.OwnerKind,
                native.OwnerId, native.CustodianKind, native.CustodianId, native.LocationId, native.ProductId, native.Block,
                BookKg: null, ScrapKg: null, RemainingKg: null, native.Reason, row.RecordedBy, native.RecordedAtUtc,
                new(native.UnitId, native.UnitProfileId, native.UnitProfileVersion, native.QuantityScale, native.BookQuantity,
                    native.ScrapQuantity, native.RemainingQuantity));
        }

        var view = StockScrapView(row, decision: null);
        return new(
            view.ScrapId,
            view.CompanyId,
            view.LabelId,
            labelCode,
            view.LabelVersion,
            view.OwnerKind,
            view.OwnerId,
            view.CustodianKind,
            view.CustodianId,
            view.LocationId,
            view.ProductId,
            view.Block,
            view.BookKg,
            view.ScrapKg,
            view.RemainingKg,
            view.Reason,
            row.RecordedBy,
            view.RecordedAtUtc);
    }

    private void RequirePendingRead(
        string excludingActorId,
        DateTimeOffset? afterSubmittedAtUtc,
        Guid? afterApprovalId,
        int limit)
    {
        RequireResolvedCompany();
        if (string.IsNullOrWhiteSpace(excludingActorId)
            || (afterSubmittedAtUtc is null) != (afterApprovalId is null)
            || (afterSubmittedAtUtc is not null && afterSubmittedAtUtc.Value.Offset != TimeSpan.Zero)
            || afterApprovalId == Guid.Empty
            || limit is < 1 or > InventoryPendingApprovalReadServiceV1.ReadLimit)
        {
            throw new InvalidOperationException("Inventory pending-approval read arguments are invalid.");
        }
    }

    private void RequirePendingIdentity(Guid id, string excludingActorId)
    {
        RequireResolvedCompany();
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(excludingActorId))
        {
            throw new InvalidOperationException("Inventory pending-approval read identity is invalid.");
        }
    }
}
