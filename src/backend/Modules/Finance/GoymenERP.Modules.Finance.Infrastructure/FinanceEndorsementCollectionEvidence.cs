using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// S10 inceleme + inceleme: THE one rule for how much of
/// a customer-return advance is money for the CASH cover (refund cap, cash-shipment gate). The advance is capped by what the
/// ACTIVE (not released) allocations that closed the return's invoice items really collected: an approved (or approval-free)
/// receipt allocation, and an endorsement allocation whose instrument is collected: FNS-D276 — a VERIFIED
/// settlement (<see cref="FinanceVerifiedEndorsement"/>: EndorsementSettled with the document on its settlement step), the
/// same definition the cash cover and the refundable measure read. A released allocation (a dishonour, an explicit release) is neither counted nor deducted: the item it re-opened is
/// either paid again (that payment's own allocation counts) or the return applied to it (no advance for that part).
/// </summary>
internal static class FinanceEndorsementCollectionEvidence
{
    /// <summary>
    /// The pure arithmetic (golden table): the advance less what pending receipts paid (FNS-D241), never below zero; for the
    /// cash cover (<paramref name="collected"/> not null) also never above what the active allocations really collected.
    /// </summary>
    internal static FinanceExactDecimalText CountedAdvance(FinanceExactDecimalText advance, FinanceExactDecimalText awaiting,
        FinanceExactDecimalText? collected)
    {
        var counted = advance.CompareTo(awaiting) > 0 ? advance.Subtract(awaiting) : advance.Subtract(advance);
        return collected is { } cap && counted.CompareTo(cap) > 0 ? cap : counted;
    }

    /// <summary>
    /// Per item of <paramref name="itemIds"/>, the item-side amounts (exact text, the item's currency) of the ACTIVE allocations
    /// that collected money on it: receipt allocations whose receipt does not await its second person, and endorsement
    /// allocations whose instrument is a verified settlement (FNS-D276). Company-pinned beside the tenant filter.
    /// </summary>
    internal static async Task<ILookup<Guid, string>> CollectedItemAmountsAsync(FinanceDbContext dbContext, Guid companyId,
        IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken)
    {
        if (itemIds.Count == 0) return Array.Empty<(Guid, string)>().ToLookup(row => row.Item1, row => row.Item2);
        var active = FinanceAllocationStatuses.Active;
        var awaiting = FinanceCashReceiptApproval.AwaitingReceipts(dbContext);
        var receipts = await dbContext.Allocations.AsNoTracking()
            .Where(allocation => allocation.CompanyId == companyId && itemIds.Contains(allocation.OpenItemId)
                && allocation.Status == active && !awaiting.Any(receipt => receipt.Id == allocation.SourceId))
            .Select(allocation => new { allocation.OpenItemId, Amount = allocation.ItemAmountText ?? allocation.AmountText })
            .ToListAsync(cancellationToken);
        // FNS-D276: the one "collected" point — EndorsementSettled AND its verifying document.
        var verified = FinanceVerifiedEndorsement.VerifiedSettledIds(dbContext, companyId);
        var endorsements = await dbContext.CustomerInstrumentAllocations.AsNoTracking()
            .Where(allocation => allocation.CompanyId == companyId && itemIds.Contains(allocation.OpenItemId)
                && allocation.Status == active)
            .Join(dbContext.CustomerInstruments.AsNoTracking().Where(instrument => instrument.CompanyId == companyId),
                allocation => allocation.InstrumentId, instrument => instrument.Id,
                (allocation, instrument) => new
                {
                    allocation.OpenItemId, Collected = verified.Contains(instrument.Id),
                    Amount = allocation.ItemAmountText ?? allocation.AmountText,
                })
            .ToListAsync(cancellationToken);
        return receipts.Select(row => (row.OpenItemId, row.Amount))
            .Concat(endorsements.Where(row => row.Collected).Select(row => (row.OpenItemId, row.Amount)))
            .ToLookup(row => row.OpenItemId, row => row.Amount);
    }
}
