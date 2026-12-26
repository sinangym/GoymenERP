using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the prepared invoiced-shipment cost cancellations as Work's follow-up
/// cycle reads them, under the server-resolved company only (no user): the screen list's own read and item builder, then the
/// notification-safe shaping of <see cref="WorkInboxFollowUpKitV1"/>.
/// <para>
/// The decision (D10), from the proposal's append-only cancellation versions only. A cycle is one Prepared version (it waits
/// since that version was recorded). The version after it decides it: the Approved version of the same cancellation step
/// was approved at the <c>approvedAtUtc</c> the owner stored in its view; a new preparation ended it without a decision.
/// The owner records no rejection or withdrawal; any inconsistent version is unavailable.
/// </para>
/// </summary>
internal sealed partial class AccountingInventoryCostCancellationWorkInboxSourceV1 : IWorkInboxFollowUpSourceV1
{
    internal const int ApprovedStatus = 2;

    /// <summary>More versions than this for one proposal is not a shape the owner writes: unavailable, never a guess.</summary>
    internal const int MaxDecisionVersions = 256;

    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ListAsync(companyId, maxCount, fence.SameCompany,
            token => ReadPendingAsync(companyId, maxCount, token),
            rows => AccountingWorkInboxFence.Page(rows, maxCount, Item), cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var versions = await dbContext.InventoryCostCancellationVersions.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.InventoryCostProposalId == itemId).OrderBy(row => row.Version)
                .Take(MaxDecisionVersions + 1).ToListAsync(token);
            return versions.Count is 0 or > MaxDecisionVersions ? null : DecisionFact(versions, waitingSinceUtc);
        }, cancellationToken);

    /// <summary>The asked cycle's decision from the cancellation versions (oldest first), or the latest cycle when none matches.</summary>
    internal static WorkInboxDecisionFactV1? DecisionFact(IReadOnlyList<InventoryCostCancellationVersionRow> versions,
        DateTimeOffset waitingSinceUtc)
    {
        var first = versions[0];
        if (first.InventoryCostProposalId == Guid.Empty || first.CompanyId == Guid.Empty
            || versions.Any(row => row.CompanyId != first.CompanyId || row.InventoryCostProposalId != first.InventoryCostProposalId)
            || versions.Zip(versions.Skip(1)).Any(pair => pair.Second.Version <= pair.First.Version))
            return null;
        var prepared = versions.Select((row, index) => (row, index)).Where(pair => pair.row.Status == PreparedStatus).ToArray();
        if (prepared.Length == 0) return null;
        var cycle = prepared.FirstOrDefault(pair => pair.row.RecordedAtUtc == waitingSinceUtc);
        // No cycle began at the asked time: answer the latest cycle (the kit then answers "no decision recorded").
        var (row, at) = cycle.row is null ? prepared[^1] : cycle;
        if (row.Id == Guid.Empty || row.PreparedBy == Guid.Empty || row.ApprovedBy is not null) return null;
        var since = row.RecordedAtUtc.ToUniversalTime();
        if (at + 1 >= versions.Count) return WorkInboxDecisionFactV1.Pending(row.CompanyId, row.InventoryCostProposalId, since);
        var next = versions[at + 1];
        if (next.Status == PreparedStatus && next.Id != row.Id)
            return WorkInboxDecisionFactV1.Ended(row.CompanyId, row.InventoryCostProposalId, since);
        return next.Status == ApprovedStatus && next.Id == row.Id && next.CancellationId == row.CancellationId
            && next.PreparedBy == row.PreparedBy && next.ApprovedBy is { } by && by != Guid.Empty && by != row.PreparedBy
            && StoredApprovedAt(next.ViewJson, row.InventoryCostProposalId) is { } decidedAt
            ? WorkInboxDecisionFactV1.Decided(row.CompanyId, row.InventoryCostProposalId, since, decidedAt, WorkInboxDecisionsV1.Approved)
            : null;
    }

    /// <summary>The approval time the owner stored in the approved cancellation version's view (<c>approvedAtUtc</c>), or null.</summary>
    internal static DateTimeOffset? StoredApprovedAt(string viewJson, Guid proposalId)
    {
        try
        {
            using var document = JsonDocument.Parse(viewJson);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("inventoryCostProposalId", out var id) && id.ValueKind == JsonValueKind.String
                && id.TryGetGuid(out var actual) && actual == proposalId
                && root.TryGetProperty("approvedAtUtc", out var value) && value.ValueKind == JsonValueKind.String
                && value.TryGetDateTimeOffset(out var at)
                ? at.ToUniversalTime()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
