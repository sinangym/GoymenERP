using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// W1-A (AI-D31, AI-D32): the source document (invoice) voucher drafts waiting for approval (B-04b), as Accounting lists
/// them for the Work inbox. A draft waits while its status is 1 (draft) and its source invoice has no cancellation receipt
/// (<c>AccountingSourceVoucherRulesV1.RequireApproval</c>) since it was created; it is approved and posted on the source
/// vouchers screen by a company-wide holder of <c>accounting.normal-journal.draft.approve</c> (the permission the owner
/// binds to this approval). The owner refuses the person who finalized the source invoice ("Kaynak faturayı kesinleştiren
/// kişi fişini onaylayamaz"); the draft itself is made by the system from that invoice, so that person is its maker. No
/// one else is refused. The approve command accepts only a company-wide grant (D11: no scoped approver).
/// <para>
/// The rule carries the stored functional payable total as the actual value; Accounting stores the currency identity, not
/// its code, so the unit is left empty. When no open period covers the document date the approve command refuses
/// (<c>source_voucher_period_waiting</c>); that is shown as a second rule.
/// </para>
/// </summary>
internal sealed partial class AccountingSourceVoucherWorkInboxSourceV1(
    AccountingDbContext dbContext,
    AccountingWorkInboxFence fence,
    IAccountingSourceVoucherDecisionReadV1? owner = null,
    IAccountingVoucherOwnerReadPortV1? voucherOwners = null) : IWorkInboxFollowUpSourceV1
{
    public const string ModuleName = "accounting";
    public const string KindName = "accounting.source-voucher.v1";
    public const string PurposePath = AccountingSourceVoucherDecisionBindingV1.PurposePath;
    public const string ScreenPath = "/muhasebe/kaynak-fisler";

    /// <summary>The stored draft status the approve command accepts.</summary>
    internal const int DraftStatus = 1;

    /// <summary>The stored status of an open accounting period.</summary>
    internal const int OpenPeriodStatus = 1;

    /// <summary>The kinds the owner check of the draft table stores without a party and without an employee.</summary>
    private static readonly string[] WeighingKinds = ["weighing-difference", "weighing-difference-reversal"];

    /// <summary>An invoice's voucher is posted only with an approval by someone other than the invoice's finalizer.</summary>
    public const string ApprovalRequiredRule = "accounting.source-voucher-approval-required";

    /// <summary>No open period covers the document date yet; approval would be refused until one opens.</summary>
    public const string PeriodWaitingRule = "accounting.source-voucher-period-waiting";

    public string Module => ModuleName;

    public string Kind => KindName;

    public string ApproverPermission => NormalJournalPermissionNamesV1.DraftApprove;

    public Task<WorkInboxSourceResultV1> ListPendingAsync(
        WorkInboxSourceContextV1 context,
        int maxCount,
        CancellationToken cancellationToken) =>
        fence.ListAsync(context, ApproverPermission, maxCount,
            token => ReadPendingAsync(context.CompanyId, maxCount, token),
            rows => AccountingWorkInboxFence.Page(rows, maxCount, Item),
            cancellationToken);

    /// <summary>
    /// The one pending read of the screen list and the follow-up list: the company's draft vouchers whose invoice has no
    /// cancellation receipt (oldest first, at most <paramref name="maxCount"/> + 1), each with whether an open period covers it.
    /// </summary>
    private async Task<List<Pending>> ReadPendingAsync(Guid company, int maxCount, CancellationToken token)
    {
        var cancellations = dbContext.SourceInvoiceCancellations.AsNoTracking().Where(row => row.CompanyId == company);
        var openPeriods = dbContext.Periods.AsNoTracking()
            .Where(row => row.CompanyId == company && row.Status == OpenPeriodStatus);
        // The shared decision contract names a party or an employee. A weighing voucher rightly has neither, so it is approved on the source
        // voucher page. Any other voucher without its counterpart is broken and still makes the list unavailable.
        var waiting = dbContext.SourceDocumentVoucherDrafts.AsNoTracking()
            .Where(row => row.CompanyId == company && row.Status == DraftStatus
                && (row.PartyId != null || row.EmployeeId != null || !WeighingKinds.Contains(row.DocumentKind))
                && !cancellations.Any(cancellation => cancellation.SourceDocumentId == row.SourceDocumentId));
        // M-01: a draft that Mikro books now, or whose owner nobody recorded, asks nobody for an approval. It leaves before the page is cut.
        var dated = await waiting.Select(row => new { row.DocumentKind, row.DocumentDate }).Distinct().ToListAsync(token);
        foreach (var kind in dated.Where(item => AccountingVoucherOwnerRulesV1.Asks(item.DocumentKind)).GroupBy(item => item.DocumentKind))
        {
            var held = await AccountingVoucherOwnerRulesV1.HeldDatesAsync(voucherOwners, company, kind.Key, kind.Select(item => item.DocumentDate), token);
            if (held.Count > 0) waiting = waiting.Where(row => row.DocumentKind != kind.Key || !held.Contains(row.DocumentDate));
        }

        return await waiting
            .OrderBy(row => row.CreatedAtUtc).ThenBy(row => row.Id)
            .Select(row => new Pending(row,
                openPeriods.Any(period => period.StartsOn <= row.DocumentDate && period.EndsOn >= row.DocumentDate)))
            .Take(maxCount + 1)
            .ToListAsync(token);
    }

    private static WorkInboxItemV1? Item(Pending pending)
    {
        var row = pending.Row;
        if (row.Id == Guid.Empty || row.SourceDocumentId == Guid.Empty || row.InvoiceId == Guid.Empty
            || row.SourceActorId == Guid.Empty || !WorkSourceVoucherProofV1.IsOneCounterpart(row.PartyId, row.EmployeeId) || row.CurrencyId == Guid.Empty
            || row.ApprovedBy is not null || row.JournalId is not null)
        {
            return null;
        }

        return AccountingSourceVoucherDecisionBindingV1.Item(row.Id, row.SourceDocumentId, row.InvoiceId,
            row.SourceActorId, row.PartyId, row.EmployeeId, row.CurrencyId, row.CreatedAtUtc, row.OfficialInvoiceNo,
            row.FunctionalPayable, pending.PeriodOpen);
    }

    private sealed record Pending(AccountingSourceDocumentVoucherDraftRow Row, bool PeriodOpen);
}
