using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// YOL-D143 / S-22: the goods receipt shares and the receipt corrections of an instant window over Purchasing's OWN
/// company-filtered tables (acceptance shares, receipt adjustments and the order line for its product and unit; every set carries
/// the company query filter, each statement names the company again and every join keeps it). A share counts by its receipt time
/// (the mal kabul time recorded on it); a correction by the time it was recorded; a supplier return is not a receipt fact (its own
/// read, <see cref="ReadRecordedSupplierReturnsAsync"/>). Untracked;
/// nothing is created, audited or versioned. A stored fact that breaks the owner's own shape (a share or correction without its
/// order line, a non-positive quantity or kilograms) fails the whole answer closed; more than
/// <see cref="PurchaseGoodsReceiptPeriodQuantityRulesV1.MaximumLines"/> facts is refused, never cut.
/// </summary>
internal sealed class PurchaseGoodsReceiptPeriodQuantityReadPort(PurchasingDbContext dbContext, ICompanyContext companyContext)
    : IPurchaseGoodsReceiptPeriodQuantityReadPortV1
{
    public async Task<PurchaseGoodsReceiptPeriodQuantityAnswerV1> ReadAsync(Guid companyId, DateTimeOffset fromInclusiveUtc,
        DateTimeOffset toExclusiveUtc, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || companyId != companyContext.CompanyId)
        {
            return new PurchaseGoodsReceiptPeriodQuantityAnswerV1(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Denied, companyId, []);
        }

        if (toExclusiveUtc <= fromInclusiveUtc || toExclusiveUtc - fromInclusiveUtc > PurchaseGoodsReceiptPeriodQuantityRulesV1.MaximumWindow)
        {
            throw new ArgumentOutOfRangeException(nameof(toExclusiveUtc));
        }

        const int bound = PurchaseGoodsReceiptPeriodQuantityRulesV1.MaximumLines + 1;
        var accepted = await (from share in dbContext.Acceptances.AsNoTracking()
                              join line in dbContext.OrderLines.AsNoTracking()
                                  on new { share.CompanyId, share.OrderId, share.LineId }
                                  equals new { line.CompanyId, line.OrderId, line.LineId }
                                  into lines
                              from line in lines.DefaultIfEmpty()
                              where share.CompanyId == companyId && share.RecordedAtUtc >= fromInclusiveUtc && share.RecordedAtUtc < toExclusiveUtc
                              orderby share.RecordedAtUtc, share.AcceptanceId
                              select new Fact(PurchaseGoodsReceiptPeriodQuantityKindV1.Accepted, share.AcceptanceId, share.AcceptanceId,
                                  share.OrderId, share.LineId, share.RecordedAtUtc, line == null ? null : (Guid?)line.ProductId,
                                  line == null ? null : (Guid?)line.UnitId, share.Quantity, share.MeasuredQuantityKg))
            .Take(bound).ToListAsync(cancellationToken);
        var corrected = await (from adjustment in dbContext.ReceiptAdjustments.AsNoTracking()
                               join line in dbContext.OrderLines.AsNoTracking()
                                   on new { adjustment.CompanyId, adjustment.OrderId, adjustment.LineId }
                                   equals new { line.CompanyId, line.OrderId, line.LineId }
                                   into lines
                               from line in lines.DefaultIfEmpty()
                               where adjustment.CompanyId == companyId && !adjustment.IsSupplierReturn && adjustment.UndoQuantity != 0m
                                   && adjustment.RecordedAtUtc >= fromInclusiveUtc && adjustment.RecordedAtUtc < toExclusiveUtc
                               orderby adjustment.RecordedAtUtc, adjustment.AdjustmentId
                               select new Fact(PurchaseGoodsReceiptPeriodQuantityKindV1.Corrected, adjustment.AdjustmentId,
                                   adjustment.AcceptanceId, adjustment.OrderId, adjustment.LineId, adjustment.RecordedAtUtc,
                                   line == null ? null : (Guid?)line.ProductId, line == null ? null : (Guid?)line.UnitId, adjustment.UndoQuantity, null))
            .Take(bound).ToListAsync(cancellationToken);
        if (accepted.Count + corrected.Count > PurchaseGoodsReceiptPeriodQuantityRulesV1.MaximumLines)
        {
            return new PurchaseGoodsReceiptPeriodQuantityAnswerV1(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.TooManyLines, companyId, []);
        }

        var facts = new List<PurchaseGoodsReceiptPeriodQuantityLineV1>(accepted.Count + corrected.Count);
        foreach (var fact in accepted.Concat(corrected).OrderBy(fact => fact.OccurredAtUtc).ThenBy(fact => fact.Kind).ThenBy(fact => fact.FactId))
        {
            if (fact.ProductId is not { } product || fact.UnitId is not { } unit || product == Guid.Empty || unit == Guid.Empty
                || fact.Quantity <= 0m || fact.QuantityKg is <= 0m)
            {
                // The owner's own record breaks its shape: fail-closed, never a partial period.
                return new PurchaseGoodsReceiptPeriodQuantityAnswerV1(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Unavailable, companyId, []);
            }

            facts.Add(new PurchaseGoodsReceiptPeriodQuantityLineV1(fact.Kind, fact.FactId, fact.AcceptanceId, fact.OrderId, fact.LineId,
                fact.OccurredAtUtc, product, unit, fact.Quantity, fact.QuantityKg));
        }

        return new PurchaseGoodsReceiptPeriodQuantityAnswerV1(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Found, companyId, facts);
    }

    /// <summary>
    /// YOL-D143 (#1189 7874171352): the RECORDED supplier return documents of the window over Purchasing's own company-filtered tables
    /// (the return and its order line for the product, unit and kind; the statement names the company again and the join keeps it).
    /// The recording time is the approved exception's decision time, else the request time (a return on the invoice cost is
    /// recorded when requested). The quantity in the line unit is the return's receipt undo quantity, else on a kilogram line its
    /// kilograms, else null (never inferred). A return without its order line, a decided return without its decision time, a
    /// non-positive quantity or kilograms fails the whole answer closed; more than
    /// <see cref="PurchaseGoodsReceiptPeriodQuantityRulesV1.MaximumLines"/> returns is refused, never cut.
    /// </summary>
    public async Task<PurchaseSupplierReturnPeriodQuantityAnswerV1> ReadRecordedSupplierReturnsAsync(Guid companyId,
        DateTimeOffset fromInclusiveUtc, DateTimeOffset toExclusiveUtc, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || companyId != companyContext.CompanyId)
        {
            return new PurchaseSupplierReturnPeriodQuantityAnswerV1(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Denied, companyId, []);
        }

        if (toExclusiveUtc <= fromInclusiveUtc || toExclusiveUtc - fromInclusiveUtc > PurchaseGoodsReceiptPeriodQuantityRulesV1.MaximumWindow)
        {
            throw new ArgumentOutOfRangeException(nameof(toExclusiveUtc));
        }

        const int recorded = (int)PurchaseSupplierReturnStatus.Recorded;
        const int manualCost = (int)PurchaseSupplierReturnCostBasis.ManualCostWithException;
        var rows = await (from supplierReturn in dbContext.SupplierReturns.AsNoTracking()
                          join line in dbContext.OrderLines.AsNoTracking()
                              on new { supplierReturn.CompanyId, supplierReturn.OrderId, supplierReturn.LineId }
                              equals new { line.CompanyId, line.OrderId, line.LineId }
                              into lines
                          from line in lines.DefaultIfEmpty()
                          let recordedAt = supplierReturn.DecidedAtUtc ?? supplierReturn.RequestedAtUtc
                          where supplierReturn.CompanyId == companyId && supplierReturn.Status == recorded
                              && recordedAt >= fromInclusiveUtc && recordedAt < toExclusiveUtc
                          orderby recordedAt, supplierReturn.ReturnId
                          select new
                          {
                              supplierReturn.ReturnId,
                              supplierReturn.GoodsAcceptanceId,
                              supplierReturn.OrderId,
                              supplierReturn.LineId,
                              supplierReturn.CostBasis,
                              supplierReturn.DecidedAtUtc,
                              RecordedAtUtc = recordedAt,
                              supplierReturn.UndoQuantity,
                              supplierReturn.QuantityKg,
                              ProductId = line == null ? null : (Guid?)line.ProductId,
                              UnitId = line == null ? null : (Guid?)line.UnitId,
                              UnitIsKilogram = line == null ? null : (bool?)line.UnitIsKilogram,
                          })
            .Take(PurchaseGoodsReceiptPeriodQuantityRulesV1.MaximumLines + 1)
            .ToListAsync(cancellationToken);
        if (rows.Count > PurchaseGoodsReceiptPeriodQuantityRulesV1.MaximumLines)
        {
            return new PurchaseSupplierReturnPeriodQuantityAnswerV1(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.TooManyLines, companyId, []);
        }

        var facts = new List<PurchaseSupplierReturnPeriodQuantityLineV1>(rows.Count);
        foreach (var row in rows)
        {
            if (row.ProductId is not { } product || row.UnitId is not { } unit || row.UnitIsKilogram is not { } kilogramLine
                || product == Guid.Empty || unit == Guid.Empty || row.QuantityKg <= 0m || row.UndoQuantity is <= 0m
                || (row.CostBasis == manualCost) != (row.DecidedAtUtc is not null))
            {
                // The owner's own record breaks its shape: fail-closed, never a partial period.
                return new PurchaseSupplierReturnPeriodQuantityAnswerV1(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Unavailable, companyId, []);
            }

            var quantity = row.UndoQuantity ?? (kilogramLine ? row.QuantityKg : (decimal?)null);
            facts.Add(new PurchaseSupplierReturnPeriodQuantityLineV1(row.ReturnId, row.GoodsAcceptanceId, row.OrderId, row.LineId, row.RecordedAtUtc,
                product, unit, quantity, row.QuantityKg));
        }

        return new PurchaseSupplierReturnPeriodQuantityAnswerV1(PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Found, companyId, facts);
    }

    private sealed record Fact(PurchaseGoodsReceiptPeriodQuantityKindV1 Kind, Guid FactId, Guid AcceptanceId, Guid OrderId, Guid LineId,
        DateTimeOffset OccurredAtUtc, Guid? ProductId, Guid? UnitId, decimal Quantity, decimal? QuantityKg);
}
