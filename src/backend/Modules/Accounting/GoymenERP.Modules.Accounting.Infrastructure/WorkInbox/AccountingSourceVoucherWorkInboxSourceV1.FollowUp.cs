using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the source document voucher drafts as Work's follow-up cycle reads
/// them, under the server-resolved company only (no user): the screen list's own read and item builder, then the
/// notification-safe shaping of <see cref="WorkInboxFollowUpKitV1"/> (the payable total the screen shows as the rule's actual
/// value is not kept for notification).
/// <para>
/// The decision (D10), from the voucher draft only: a draft whose invoice has no cancellation receipt waits; a posted
/// voucher was approved at its recorded <c>ApprovedAtUtc</c>; a draft whose invoice was cancelled, or a cancelled voucher,
/// left approval without a decision the voucher records with a time. Anything inconsistent is unavailable.
/// </para>
/// </summary>
internal sealed partial class AccountingSourceVoucherWorkInboxSourceV1
{
    /// <summary>The stored status of a posted (approved) voucher.</summary>
    internal const int PostedStatus = 2;

    /// <summary>The stored status of a voucher cancelled before approval.</summary>
    internal const int CancelledStatus = 3;

    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ListAsync(companyId, maxCount, fence.SameCompany,
            token => ReadPendingAsync(companyId, maxCount, token),
            rows => AccountingWorkInboxFence.Page(rows, maxCount, Item), cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var rows = await dbContext.SourceDocumentVoucherDrafts.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            if (rows.Count != 1) return null;
            await fence.FollowUpFence(companyId)(token);
            var sourceDocument = rows[0].SourceDocumentId;
            var cancelled = await dbContext.SourceInvoiceCancellations.AsNoTracking()
                .AnyAsync(row => row.CompanyId == companyId && row.SourceDocumentId == sourceDocument, token);
            return DecisionFact(rows[0], cancelled);
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(AccountingSourceDocumentVoucherDraftRow row, bool invoiceCancelled)
    {
        if (row.Id == Guid.Empty || row.CompanyId == Guid.Empty || row.SourceActorId == Guid.Empty) return null;
        var since = row.CreatedAtUtc.ToUniversalTime();
        return row.Status switch
        {
            DraftStatus when row.ApprovedBy is null && row.ApprovedAtUtc is null && row.JournalId is null =>
                invoiceCancelled
                    ? WorkInboxDecisionFactV1.Ended(row.CompanyId, row.Id, since)
                    : WorkInboxDecisionFactV1.Pending(row.CompanyId, row.Id, since),
            PostedStatus when row.ApprovedBy is { } by && by != Guid.Empty && row.ApprovedAtUtc is { } at && row.JournalId is not null =>
                WorkInboxDecisionFactV1.Decided(row.CompanyId, row.Id, since, at, WorkInboxDecisionsV1.Approved),
            // A voucher cancelled with its invoice before approval: no decision of this approval with a recorded time.
            CancelledStatus when row.ApprovedBy is null && row.ApprovedAtUtc is null =>
                WorkInboxDecisionFactV1.Ended(row.CompanyId, row.Id, since),
            _ => null,
        };
    }
}
