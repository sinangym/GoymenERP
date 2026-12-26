using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>Counts what still waits in a period. It writes nothing; without Inventory's answer its two numbers stay unread.</summary>
public sealed class AccountingPeriodWaitsStoreV1(AccountingDbContext db, ICompanyContext company, IAccountingVoucherOwnerReadPortV1? voucherOwners = null,
    IAccountingInventoryPeriodWaitReadPortV1? inventory = null) : IAccountingPeriodWaitsStoreV1
{
    /// <summary>AwaitingPreparation, Prepared and Stale (<c>CK_InventoryCostProposals_State</c>).</summary>
    private static readonly int[] OpenCostStatuses = [1, 2, 7];

    public async Task<AccountingPeriodWaitsViewV1?> ReadAsync(Guid periodId, CancellationToken cancellationToken = default)
    {
        var companyId = company.IsResolved ? company.CompanyId : Guid.Empty;
        Fence(companyId);
        var period = await db.Periods.AsNoTracking().Where(x => x.Id == periodId).Select(x => new { x.StartsOn, x.EndsOn }).SingleOrDefaultAsync(cancellationToken);
        if (period is null) return null;
        var held = await db.SourceDocumentAdmissions.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.Status == (int)AccountingSourceDocumentAdmissionStatusV1.Waiting
                && x.ReasonCode != AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerMikro)
            .StillWaiting(db.InventoryCostSources).NotCancelled(db.SourceInvoiceCancellations).WithoutPostedFinanceReversal(db, companyId)
            .Select(x => new { x.DocumentKind, x.RequestJson, x.SourceDocumentId }).ToListAsync(cancellationToken);
        var days = held.Select(x => AccountingPeriodWaitsRulesV1.Day(x.DocumentKind, x.RequestJson, companyId, x.SourceDocumentId)).ToArray();
        var drafts = await db.SourceDocumentVoucherDrafts.AsNoTracking()
            .Where(x => x.Status == AccountingSourceVoucherDraftStatusV1.Draft && x.DocumentDate >= period.StartsOn && x.DocumentDate <= period.EndsOn)
            .GroupBy(x => new { x.DocumentKind, x.DocumentDate }).Select(x => new { x.Key.DocumentKind, x.Key.DocumentDate, Count = x.Count() }).ToListAsync(cancellationToken);
        var vouchers = 0;
        foreach (var draft in drafts)
        {
            if (await AccountingVoucherOwnerRulesV1.HoldReasonAsync(voucherOwners, companyId, draft.DocumentKind, draft.DocumentDate, cancellationToken)
                != AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerMikro) vouchers += draft.Count;
        }

        var prepared = await db.NormalJournalDrafts.AsNoTracking().CountAsync(x => x.CompanyId == companyId && x.AccountingDate >= period.StartsOn && x.AccountingDate <= period.EndsOn
            && (x.Status == (int)NormalJournalDraftStatusV1.Draft || x.Status == (int)NormalJournalDraftStatusV1.AwaitingGeneralManager), cancellationToken);
        var costs = await CostsAsync(companyId, period.StartsOn, period.EndsOn, cancellationToken);
        var goods = inventory is null ? null : AccountingPeriodWaitsRulesV1.Trusted(
            await inventory.ReadAsync(companyId, period.StartsOn, period.EndsOn, cancellationToken), companyId, period.StartsOn, period.EndsOn);
        Fence(companyId);
        return new AccountingPeriodWaitsViewV1(companyId, periodId, period.StartsOn, period.EndsOn, days.Count(day => day >= period.StartsOn && day <= period.EndsOn), days.Count(day => day is null),
            vouchers, goods?.InvoicesAwaitingDifference, goods?.ReceiptsWithoutClass, prepared, costs);
    }

    /// <summary>
    /// Costs that still need a voucher: not prepared, prepared or closed as stale, unless the sale was cancelled or Inventory took the difference back.
    /// One whose day cannot be read may belong to this period, so the count is then unknown and never a smaller number.
    /// </summary>
    private async Task<int?> CostsAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var rows = await db.InventoryCostProposals.AsNoTracking().Where(x => x.CompanyId == companyId && OpenCostStatuses.Contains(x.Status)
                && !db.InventoryCostProposals.Any(later => later.EventId == x.EventId && later.ComponentKey == x.ComponentKey && later.Version > x.Version)
                && !db.PurchaseCostReversals.Any(reversal => reversal.ReversedDifferenceEventId == x.EventId)
                && !db.InventoryCostSources.Any(source => source.EventId == x.EventId && source.Kind == (int)AccountingInventoryCostKindV1.SalesInvoicedShipment
                    && db.SourceInvoiceCancellations.Any(cancellation => cancellation.SourceDocumentId == source.AdmissionId)))
            .Select(x => new { x.Id, x.ViewJson }).ToListAsync(cancellationToken);
        var days = rows.Select(x => AccountingPeriodWaitsRulesV1.CostDay(x.ViewJson, companyId, x.Id)).ToArray();
        if (days.Any(day => day is null)) return null;
        var count = 0;
        foreach (var day in days.Where(day => day >= from && day <= to).GroupBy(day => day!.Value))
        {
            if (await AccountingVoucherOwnerRulesV1.HoldReasonAsync(voucherOwners, companyId, AccountingVoucherOwnerRulesV1.CostOfGoodsSold, day.Key, cancellationToken)
                != AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerMikro) count += day.Count();
        }

        return count;
    }

    private void Fence(Guid captured)
    {
        if (captured == Guid.Empty || !company.IsResolved || company.CompanyId != captured) throw new InvalidOperationException("Şirket bağlamı değişti.");
    }
}
