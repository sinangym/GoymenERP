using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// YOL-D143 / S-22: the goods receipt shares and the receipt corrections of an instant window over Purchasing's OWN
/// company-filtered tables (acceptance shares, receipt adjustments and the order line for its product and unit; every set carries
/// the company query filter, each statement names the company again and every join keeps it). A share counts by its receipt time
/// (the mal kabul time recorded on it); a correction by the time it was recorded; a supplier return is not read. Untracked;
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

    private sealed record Fact(PurchaseGoodsReceiptPeriodQuantityKindV1 Kind, Guid FactId, Guid AcceptanceId, Guid OrderId, Guid LineId,
        DateTimeOffset OccurredAtUtc, Guid? ProductId, Guid? UnitId, decimal Quantity, decimal? QuantityKg);
}
