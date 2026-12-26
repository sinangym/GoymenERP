using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the official sales invoices waiting for approval as Work's follow-up
/// cycle reads them, under the server-resolved company only (no user). The list is the screen list's own read and item
/// builder; only the notification-safe shaping of <see cref="WorkInboxFollowUpKitV1"/> is added. An invoice waits since it was
/// recorded; each outcome is stored with its own actor and time: approved (<c>ApprovedBy/AtUtc</c>), rejected
/// (<c>RejectedBy/AtUtc</c>), withdrawn by its recorder (<c>WithdrawnBy/AtUtc</c>). A pending invoice carries none of them.
/// </summary>
internal sealed partial class FinanceOfficialSalesInvoiceWorkInboxSourceV1 : IWorkInboxFollowUpSourceV1
{
    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        FinanceWorkInboxRead.FollowUpListAsync(fence, companyId, maxCount, ReadAsync, Item, row => row.CompanyId,
            cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var rows = await dbContext.OfficialSalesInvoices.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).Take(2).ToListAsync(token);
            return rows.Count == 1 ? DecisionFact(rows[0]) : null;
        }, cancellationToken);

    internal static WorkInboxDecisionFactV1? DecisionFact(FinanceOfficialSalesInvoiceRow row)
    {
        var (approved, rejected, withdrawn) = (row.ApprovedAtUtc is not null || row.ApprovedBy is not null,
            row.RejectedAtUtc is not null || row.RejectedBy is not null, row.WithdrawnAtUtc is not null || row.WithdrawnBy is not null);
        return (FinanceOfficialSalesInvoiceStatusV1)row.Status switch
        {
            FinanceOfficialSalesInvoiceStatusV1.PendingApproval when !approved && !rejected && !withdrawn =>
                FinanceWorkInboxRead.StatusFact(row.CompanyId, row.Id, row.RecordedAtUtc, true, null, null, null),
            FinanceOfficialSalesInvoiceStatusV1.Approved when !rejected && !withdrawn =>
                FinanceWorkInboxRead.StatusFact(row.CompanyId, row.Id, row.RecordedAtUtc, false, WorkInboxDecisionsV1.Approved,
                    row.ApprovedBy, row.ApprovedAtUtc),
            FinanceOfficialSalesInvoiceStatusV1.Rejected when !approved && !withdrawn =>
                FinanceWorkInboxRead.StatusFact(row.CompanyId, row.Id, row.RecordedAtUtc, false, WorkInboxDecisionsV1.Rejected,
                    row.RejectedBy, row.RejectedAtUtc),
            FinanceOfficialSalesInvoiceStatusV1.Withdrawn when !approved && !rejected =>
                FinanceWorkInboxRead.StatusFact(row.CompanyId, row.Id, row.RecordedAtUtc, false, WorkInboxDecisionsV1.Withdrawn,
                    row.WithdrawnBy, row.WithdrawnAtUtc),
            _ => null,
        };
    }
}
