using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the prepared inventory cost proposals of one kind (invoiced shipment,
/// purchase cost difference) as Work's follow-up cycle reads them, under the server-resolved company only (no user): the screen
/// list's own read and item builder, then the notification-safe shaping of <see cref="WorkInboxFollowUpKitV1"/> (the prepared TL
/// amount the screen shows as the rule's actual value is not kept for notification).
/// <para>
/// The decision (D10), from the proposal's own append-only versions only. A cycle is one Prepared version (it waits since
/// that version was recorded). The version after it decides it: Posted or RoundedNoCost was approved at the
/// <c>approvedAtUtc</c> the owner stored in that version's view; a re-preparation or a Stale closure ended it without a
/// decision. With no later version it waits, unless the source invoice was cancelled or Inventory took the difference back: then it left
/// approval without a decision. A version of another kind or company, or an inconsistent version, is unavailable.
/// </para>
/// </summary>
internal abstract partial class AccountingInventoryCostWorkInboxSourceBaseV1 : IWorkInboxFollowUpSourceV1
{
    internal const int PostedStatus = 3;
    internal const int RoundedNoCostStatus = 6;
    internal const int StaleStatus = 7;

    /// <summary>More versions than this for one proposal is not a shape the owner writes: unavailable, never a guess.</summary>
    internal const int MaxDecisionVersions = 256;

    public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ListAsync(companyId, maxCount, fence.SameCompany,
            token => ReadPendingAsync(companyId, maxCount, token),
            rows => BuildPendingPage(rows, maxCount), cancellationToken);

    public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
        CancellationToken cancellationToken) =>
        WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, fence.SameCompany, async token =>
        {
            var versions = await dbContext.InventoryCostProposals.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == itemId).OrderBy(row => row.Version)
                .Take(MaxDecisionVersions + 1).ToListAsync(token);
            if (versions.Count == 0 || versions.Count > MaxDecisionVersions) return null;
            await fence.FollowUpFence(companyId)(token);
            var eventId = versions[0].EventId;
            var sources = await dbContext.InventoryCostSources.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.EventId == eventId).Take(2).ToListAsync(token);
            if (sources.Count != 1 || sources[0].Kind != (int)CostKind) return null;
            var admission = sources[0].AdmissionId;
            var cancelled = CostKind == AccountingInventoryCostKindV1.SalesInvoicedShipment
                ? await dbContext.SourceInvoiceCancellations.AsNoTracking().AnyAsync(row => row.CompanyId == companyId && row.SourceDocumentId == admission, token)
                : await dbContext.PurchaseCostReversals.AsNoTracking().AnyAsync(row => row.CompanyId == companyId && row.ReversedDifferenceEventId == eventId, token);
            return DecisionFact(versions, waitingSinceUtc, cancelled);
        }, cancellationToken);

    /// <summary>The asked cycle's decision from the proposal's versions (oldest first), or the latest cycle when none matches.</summary>
    internal static WorkInboxDecisionFactV1? DecisionFact(IReadOnlyList<AccountingInventoryCostProposalRow> versions,
        DateTimeOffset waitingSinceUtc, bool sourceCancelled)
    {
        var first = versions[0];
        if (first.Id == Guid.Empty || first.CompanyId == Guid.Empty
            || versions.Any(row => row.Id != first.Id || row.CompanyId != first.CompanyId || row.EventId != first.EventId)
            || versions.Zip(versions.Skip(1)).Any(pair => pair.Second.Version <= pair.First.Version))
            return null;
        var prepared = versions.Select((row, index) => (row, index))
            .Where(pair => pair.row.Status == PreparedStatus).ToArray();
        if (prepared.Length == 0) return null;
        var cycle = prepared.FirstOrDefault(pair => pair.row.RecordedAtUtc == waitingSinceUtc);
        // No cycle began at the asked time: answer the latest cycle (the kit then answers "no decision recorded").
        var (row, at) = cycle.row is null ? prepared[^1] : cycle;
        if (row.PreparedBy is not { } preparedBy || preparedBy == Guid.Empty || row.ApprovedBy is not null || row.JournalId is not null)
            return null;
        var since = row.RecordedAtUtc.ToUniversalTime();
        if (at + 1 >= versions.Count)
            return sourceCancelled
                ? WorkInboxDecisionFactV1.Ended(row.CompanyId, row.Id, since)
                : WorkInboxDecisionFactV1.Pending(row.CompanyId, row.Id, since);
        var next = versions[at + 1];
        return next.Status switch
        {
            PostedStatus or RoundedNoCostStatus when next.ApprovedBy is { } by && by != Guid.Empty && by != preparedBy
                && (next.Status == PostedStatus) == (next.JournalId is not null)
                && StoredApprovedAt(next.ViewJson, row.Id) is { } decidedAt =>
                WorkInboxDecisionFactV1.Decided(row.CompanyId, row.Id, since, decidedAt, WorkInboxDecisionsV1.Approved),
            // A re-preparation starts a new cycle; a Stale closure ends this one: no decision of this cycle with a time.
            PreparedStatus or StaleStatus when next.ApprovedBy is null => WorkInboxDecisionFactV1.Ended(row.CompanyId, row.Id, since),
            _ => null,
        };
    }

    /// <summary>The approval time the owner stored in the approved version's view (<c>approvedAtUtc</c>), or null.</summary>
    internal static DateTimeOffset? StoredApprovedAt(string viewJson, Guid proposalId)
    {
        try
        {
            using var document = JsonDocument.Parse(viewJson);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && SameGuid(root, "proposalId", proposalId)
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
