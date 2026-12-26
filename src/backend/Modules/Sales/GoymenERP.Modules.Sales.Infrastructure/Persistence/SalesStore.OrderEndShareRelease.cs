using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// A11 = a: an order cancellation or closure gives the bound bağlantı shares back in its OWN SQL
/// transaction — the cancellation returns the whole share, a closure keeps only the definitely shipped quantity. The share moves
/// with the decision or not at all (a rolled-back command leaves the share as it was); the next read and the next increase approval
/// see the released share at once (no lazy release needed for these lines).
/// </summary>
public sealed partial class SalesStore
{
    private static readonly SalesDraftStateAudit OrderCancelledShareReleasedAudit = new("sales.contract.allocation-released-by-order-end.v1",
        "ReleaseContractAllocationByOrderCancel", "Sipariş iptal edildi; bağlı pay bağlantıya geri açıldı");

    private static readonly SalesDraftStateAudit OrderClosedShareReleasedAudit = new("sales.contract.allocation-released-by-order-end.v1",
        "ReleaseContractAllocationByOrderClose", "Sipariş ya da satır kapatıldı; sevk edilmeyen bağlı pay bağlantıya geri açıldı");

    private const string OrderCancelledShareReason = "Sipariş iptal edildi; satırın bağlı payı bağlantıya geri açıldı.";

    private const string OrderClosedShareReason = "Sipariş ya da satır kapatıldı; kesin sevk edilenin üstündeki bağlı pay bağlantıya geri açıldı.";

    public async Task ReleaseSharesOnOrderEndAsync(SalesDraftWriteEnvelope envelope, SalesOrderEndShareRelease release,
        CancellationToken cancellationToken = default)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(release.Lines);
        RequireEnvelope(envelope);
        if (release.OrderId == Guid.Empty || release.Kind is not (SalesOrderEndKind.Cancelled or SalesOrderEndKind.Closed)
            || release.Lines.Any(line => line is null || line.OrderLineId == Guid.Empty || line.Kept < 0m)
            || release.Lines.Select(line => line.OrderLineId).Distinct().Count() != release.Lines.Count
            || (release.Kind == SalesOrderEndKind.Cancelled && release.Lines.Any(line => line.Kept != 0m))
            || (release.Kind == SalesOrderEndKind.Closed && release.ShippedAgainAsync is null))
        {
            throw new ArgumentException("Sipariş sonu pay bırakma: iptal hiçbir şey tutmaz, kapanış sevk edileni tutar ve yeniden okur.",
                nameof(release));
        }

        var companyId = RequireResolvedCompany();
        var actorId = envelope.ActorId.Trim();
        var kept = release.Lines.ToDictionary(line => line.OrderLineId, line => line.Kept);
        var ids = kept.Keys.ToArray();
        // The lines that hold a share above what they keep, read before the locks (only they are locked and re-read below).
        var candidates = (await LastAllocationsAsync(ids, cancellationToken))
            .Where(last => last.Quantity > kept[last.OrderLineId])
            .Select(last => last.OrderLineId)
            .Order()
            .ToArray();
        if (candidates.Length == 0)
        {
            return;
        }

        if (dbContext.Database.IsRelational())
        {
            var transaction = dbContext.Database.CurrentTransaction
                ?? throw new InvalidOperationException("Sipariş sonu pay bırakma yalnız iptal ya da kapanış komutunun açık SQL işleminde çalışır.");
            if (salesLineLocks is null)
            {
                throw Refused(SalesLineLockUnavailableCode, "Satış satırı kilidi bu host'ta kayıtlı değil; hiçbir şey kaydedilmedi.");
            }

            var binder = salesLineLocks.Bind((System.Data.Common.DbConnection)dbContext.Database.GetDbConnection(),
                (System.Data.Common.DbTransaction)transaction.GetDbTransaction());
            foreach (var lineId in candidates)
            {
                try
                {
                    // S31 lock order: ascending line id, the same order every multi-line writer takes.
                    await binder.AcquireAsync(lineId, cancellationToken);
                }
                catch (GoymenERP.BuildingBlocks.Concurrency.SalesOrderLineBusyException exception)
                {
                    throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Satış satırı başka bir yazmada kilitli; hiçbir şey kaydedilmedi.", exception);
                }
            }
        }

        if (release.Kind == SalesOrderEndKind.Closed)
        {
            // A shipment recorded after the command read the shipped quantity would leave the share below it: refuse, retry.
            var again = await release.ShippedAgainAsync!(cancellationToken);
            if (again is null || candidates.Any(lineId => !again.TryGetValue(lineId, out var shipped) || shipped != kept[lineId]))
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Satırın kesin sevki kapanış okumasından sonra değişti; hiçbir şey kaydedilmedi.");
            }
        }

        // Under the locks: the last allocation of each line again (a bind, revision or release in between is seen here).
        var locked = await LastAllocationsAsync(candidates, cancellationToken);
        if (locked.Any(last => last.OrderId != release.OrderId))
        {
            throw new InvalidOperationException("Satırın bağlı payı başka bir siparişe ait; hiçbir şey kaydedilmedi.");
        }

        var now = timeProvider.GetUtcNow();
        var (audit, reason) = release.Kind == SalesOrderEndKind.Cancelled
            ? (OrderCancelledShareReleasedAudit, OrderCancelledShareReason)
            : (OrderClosedShareReleasedAudit, OrderClosedShareReason);
        foreach (var contract in locked.Where(last => last.Quantity > kept[last.OrderLineId]).GroupBy(last => last.ContractId))
        {
            var row = await dbContext.ContractCommitments.SingleAsync(candidate => candidate.ContractId == contract.Key, cancellationToken);
            var item = await RestoreCommitmentAsync(row, tracked: true, cancellationToken);
            var before = CommitmentAuditState(item);
            var versionBefore = item.Version;
            var countBefore = item.Revisions.Count;
            foreach (var last in contract.OrderBy(last => last.OrderLineId))
            {
                _ = item.Release(last.AllocationId, kept[last.OrderLineId], actorId, reason, now)
                    ?? throw new InvalidOperationException("Bağlı pay tutulandan fazla okunmuştu; bırakılacak pay bulunamadı.");
            }

            item.TouchForReleases(now);
            var appended = item.PendingRevisions;
            if (appended.Count != contract.Count() || item.Version != versionBefore + 1 || item.CompanyId != companyId
                || item.Revisions.Count != countBefore + appended.Count
                || appended.Any(revision => revision.Quantity != kept[revision.OrderLineId]))
            {
                throw new InvalidOperationException("Sipariş sonu pay bırakma satır başına bir Released sürümü ve bağlantı başına bir sürüm adımı ekler.");
            }

            // Staged only: the command's single save writes the ledger, the revisions and this audit with the decision.
            row.AllocatedQuantity = item.AllocatedQuantity;
            row.UpdatedAtUtc = item.UpdatedAtUtc;
            row.Version = item.Version;
            var sequence = countBefore;
            foreach (var released in appended)
            {
                dbContext.ContractAllocationRevisions.Add(new ContractAllocationRevisionRow
                {
                    CompanyId = companyId,
                    AllocationId = released.AllocationId,
                    Revision = released.Revision,
                    Sequence = ++sequence,
                    ContractId = item.ContractId,
                    OrderId = released.OrderId,
                    OrderLineId = released.OrderLineId,
                    ProductId = released.ProductId,
                    Quantity = released.Quantity,
                    Delta = released.Delta,
                    Change = (int)released.Change,
                    RecordedBy = released.RecordedBy,
                    RecordedAtUtc = released.RecordedAtUtc,
                    Reason = released.Reason,
                    CoveredByOrderRevision = released.CoveredByOrderRevision,
                    CoveredByApprover = released.CoveredByApprover,
                    CorrelationId = envelope.CorrelationId.Trim(),
                });
            }

            EnqueueCommitmentAudit(envelope, companyId, audit, item, versionBefore, before, appended);
        }
    }

    private sealed record LastAllocation(Guid OrderLineId, Guid AllocationId, Guid ContractId, Guid OrderId, decimal Quantity);

    /// <summary>The last allocation revision of each line that has one (company-filtered).</summary>
    private async Task<IReadOnlyList<LastAllocation>> LastAllocationsAsync(IReadOnlyCollection<Guid> lineIds, CancellationToken cancellationToken)
    {
        var rows = await dbContext.ContractAllocationRevisions.AsNoTracking()
            .Where(candidate => lineIds.Contains(candidate.OrderLineId))
            .Select(candidate => new { candidate.OrderLineId, candidate.AllocationId, candidate.ContractId, candidate.OrderId,
                candidate.Quantity, candidate.Revision, candidate.Sequence })
            .ToListAsync(cancellationToken);
        // Per allocation its last revision; a line holds at most one allocation above zero (a released one stays at its kept part).
        var current = rows.GroupBy(candidate => candidate.AllocationId)
            .Select(group => group.OrderByDescending(candidate => candidate.Revision).First())
            .ToList();
        return [.. current.GroupBy(candidate => candidate.OrderLineId)
            .Select(group => group.OrderByDescending(candidate => candidate.Quantity).ThenByDescending(candidate => candidate.Sequence).First())
            .Select(last => new LastAllocation(last.OrderLineId, last.AllocationId, last.ContractId, last.OrderId, last.Quantity))];
    }
}
