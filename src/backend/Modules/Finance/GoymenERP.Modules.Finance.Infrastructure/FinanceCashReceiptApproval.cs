using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// 2A v3.1 (FNS-D241): THE one approval filter every reader of
/// "what a receipt allocation collected" goes through. A cash receipt whose second-person approval is not given (FNS-D207
/// <see cref="ReceiptApprovalStatuses.Pending"/>; a <see cref="ReceiptApprovalStatuses.Rejected"/> one is never a payment
/// either) keeps its allocation verified and stored, but the allocation collects nothing: it does not settle an invoice
/// (<see cref="FinanceSalesInvoiceSettlementReaderV1"/>), it does not close an item in the Sales risk
/// (<see cref="FinanceSalesPartyRiskReadPortV1.OpenReceivableSharesAsync"/>), and it does not lower nor settle a linked
/// dishonoured instrument (<see cref="FinanceDishonouredInstrumentLink"/>: its collected amount, its dated collected amount and
/// its settlement step). An approved one collects from its allocation's day, but never before the approval's business day.
/// A bank receipt, a generated reversal source and a draft carry no approval status: they collect as recorded.
/// The coverage test (<c>FinanceCashReceiptApprovalCoverageGuardTests</c>) turns red when a member that reads a linked
/// dishonoured item's collection does not call into this class.
/// </summary>
internal static class FinanceCashReceiptApproval
{
    private const int Pending = ReceiptApprovalStatuses.Pending;
    private const int Rejected = ReceiptApprovalStatuses.Rejected;

    /// <summary>The one predicate: the receipt's approval is not given (Pending or Rejected).</summary>
    internal static bool Awaits(int? approvalStatus) => approvalStatus is Pending or Rejected;

    /// <summary>The receipts whose allocations collect nothing yet (the query form of <see cref="Awaits"/>).</summary>
    internal static IQueryable<ReceiptDraftRow> AwaitingReceipts(FinanceDbContext dbContext) =>
        dbContext.ReceiptDrafts.Where(receipt => receipt.ApprovalStatus == Pending || receipt.ApprovalStatus == Rejected);

    /// <summary>
    /// The ACTIVE receipt allocations whose receipt awaits approval: stored, verified, and collecting nothing. With
    /// <paramref name="companyId"/> both the allocation and its receipt are also pinned to that company (beside the tenant filter).
    /// </summary>
    internal static IQueryable<FinanceAllocationRow> AwaitingAllocations(FinanceDbContext dbContext, Guid? companyId = null)
    {
        var active = FinanceAllocationStatuses.Active;
        var receipts = AwaitingReceipts(dbContext);
        if (companyId is { } company) receipts = receipts.Where(receipt => receipt.CompanyId == company);
        var allocations = dbContext.Allocations.Where(allocation => allocation.Status == active
            && receipts.Any(receipt => receipt.Id == allocation.SourceId));
        return companyId is { } pinned ? allocations.Where(allocation => allocation.CompanyId == pinned) : allocations;
    }

    /// <summary>
    /// Per item of <paramref name="itemIds"/>, the item-side amounts of its stored awaiting allocations (exact text, in the
    /// item's currency, FX-D) — what the item's stored outstanding already took off but nothing has collected yet.
    /// </summary>
    internal static async Task<ILookup<Guid, string>> AwaitingItemAmountsAsync(FinanceDbContext dbContext,
        IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken)
    {
        if (itemIds.Count == 0) return Array.Empty<(Guid, string)>().ToLookup(row => row.Item1, row => row.Item2);
        var rows = await AwaitingAllocations(dbContext).AsNoTracking()
            .Where(allocation => itemIds.Contains(allocation.OpenItemId))
            .Select(allocation => new { allocation.OpenItemId, Amount = allocation.ItemAmountText ?? allocation.AmountText })
            .ToListAsync(cancellationToken);
        return rows.ToLookup(row => row.OpenItemId, row => row.Amount);
    }

    /// <summary>
    /// The save step's view (<see cref="FinanceDishonouredInstrumentLink.SyncAsync"/>): the items of <paramref name="itemIds"/>
    /// with at least one ACTIVE awaiting allocation, the tracked state of this save winning over the stored one — an allocation
    /// added or released in this save, a receipt approved or rejected in it.
    /// </summary>
    internal static async Task<HashSet<Guid>> ItemsAwaitingInSaveAsync(FinanceDbContext dbContext, IReadOnlyCollection<Guid> itemIds,
        CancellationToken cancellationToken)
    {
        if (itemIds.Count == 0) return [];
        var active = FinanceAllocationStatuses.Active;
        var tracked = dbContext.ChangeTracker.Entries<FinanceAllocationRow>()
            .Where(entry => itemIds.Contains(entry.Entity.OpenItemId))
            .ToList();
        var trackedIds = tracked.Select(entry => entry.Entity.Id).ToHashSet();
        var stored = await dbContext.Allocations.AsNoTracking()
            .Where(allocation => itemIds.Contains(allocation.OpenItemId) && allocation.Status == active)
            .Select(allocation => new { allocation.Id, allocation.OpenItemId, allocation.SourceId })
            .ToListAsync(cancellationToken);
        var candidates = stored.Where(row => !trackedIds.Contains(row.Id)).Select(row => (row.OpenItemId, row.SourceId))
            .Concat(tracked.Where(entry => entry.State is not (EntityState.Deleted or EntityState.Detached)
                    && entry.Entity.Status == active)
                .Select(entry => (entry.Entity.OpenItemId, entry.Entity.SourceId)))
            .ToList();
        if (candidates.Count == 0) return [];
        var sourceIds = candidates.Select(row => row.SourceId).Distinct().ToList();
        var statuses = (await dbContext.ReceiptDrafts.AsNoTracking().Where(receipt => sourceIds.Contains(receipt.Id))
                .Select(receipt => new { receipt.Id, receipt.ApprovalStatus }).ToListAsync(cancellationToken))
            .ToDictionary(receipt => receipt.Id, receipt => receipt.ApprovalStatus);
        foreach (var entry in dbContext.ChangeTracker.Entries<ReceiptDraftRow>()
                     .Where(entry => entry.State != EntityState.Detached && sourceIds.Contains(entry.Entity.Id)))
        {
            statuses[entry.Entity.Id] = entry.Entity.ApprovalStatus;
        }

        return candidates.Where(row => statuses.TryGetValue(row.SourceId, out var status) && Awaits(status))
            .Select(row => row.OpenItemId).ToHashSet();
    }

    /// <summary>
    /// The receipts whose approval status this save changes (approved or rejected now): the save step re-reads the linked
    /// items they are allocated to, so an approval settles an instrument its own save did not otherwise touch.
    /// </summary>
    internal static List<ReceiptDraftRow> DecidedInSave(FinanceDbContext dbContext) =>
        dbContext.ChangeTracker.Entries<ReceiptDraftRow>()
            .Where(entry => entry.State == EntityState.Modified && entry.Property(row => row.ApprovalStatus).IsModified)
            .Select(entry => entry.Entity)
            .ToList();

    /// <summary>
    /// The day from which a receipt allocation dated <paramref name="allocationDay"/> collects: never while its receipt awaits
    /// approval (null), from the later of its day and the approval's business day when the receipt is an approved cash one,
    /// and from its own day otherwise (a bank receipt carries no approval).
    /// </summary>
    internal static DateOnly? CollectsFrom(int? approvalStatus, DateOnly? approvalDay, DateOnly? allocationDay)
    {
        if (Awaits(approvalStatus) || allocationDay is not { } day) return null;
        if (approvalStatus != ReceiptApprovalStatuses.Approved) return day;
        return approvalDay is { } approved ? (approved > day ? approved : day) : null;
    }
}
