using System.Data;
using System.Data.Common;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// S16 (Sinan, 20 Dec 2026; KLN-D65 pattern): a shipment request and a bağlantı allocation of the SAME sales order line are
/// serialized under the host's sales order line lock. Each write opens its own ReadCommitted transaction, takes the lock of every
/// line it touches (ascending, the binding order) BEFORE re-reading the counter ledger, compares the counter ledger with what
/// the service read, and saves and commits under the lock. So "open requests ≤ bound share" holds even when a request and a
/// share decrease race: the second writer waits for the first, then finds the counter ledger moved and refuses (409 concurrent
/// change; the retry reads afresh). A host that did not register the lock refuses the write (503, fail-closed); a non-relational
/// provider (unit-test doubles) has no transaction to lock and keeps the version checks only.
/// </summary>
public sealed partial class SalesStore
{
    /// <summary>The store code of a missing line lock: unknown to the services' mapping, so it answers 503.</summary>
    internal const string SalesLineLockUnavailableCode = "sales_line_lock_unavailable";

    /// <summary>The host composition test's observation that the line lock is wired (UX integration, S16).</summary>
    internal bool HasSalesLineLocks => salesLineLocks is not null;

    private async Task<IDbContextTransaction?> BeginLineLockedAsync(IEnumerable<Guid> lineIds, CancellationToken cancellationToken)
    {
        var ordered = lineIds.Where(id => id != Guid.Empty).Distinct().Order().ToArray();
        if (!dbContext.Database.IsRelational() || ordered.Length == 0)
        {
            return null;
        }

        if (salesLineLocks is null)
        {
            throw Refused(SalesLineLockUnavailableCode, "Satış satırı kilidi bu host'ta kayıtlı değil; hiçbir şey kaydedilmedi.");
        }

        if (dbContext.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("Satır kilitli yazma kendi SQL işlemini açar; açık bir işleme katılmaz.");
        }

        var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            var locks = salesLineLocks.Bind((DbConnection)dbContext.Database.GetDbConnection(), (DbTransaction)transaction.GetDbTransaction());
            foreach (var lineId in ordered)
            {
                await locks.AcquireAsync(lineId, cancellationToken);
            }

            return transaction;
        }
        catch (SalesOrderLineBusyException exception)
        {
            await transaction.DisposeAsync();
            throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Satış satırı başka bir yazmada kilitli; hiçbir şey kaydedilmedi.", exception);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    /// <summary>S16: the request ledgers of the fenced lines are still at the versions the service read (none = still none).</summary>
    private async Task RequireRequestLedgersAsync(IReadOnlyList<SalesShipmentRequestLedgerFence> fences, CancellationToken cancellationToken)
    {
        if (fences.Count == 0)
        {
            return;
        }

        var ids = fences.Select(fence => fence.OrderLineId).ToArray();
        var stored = await dbContext.ShipmentRequestLedgers.AsNoTracking().Where(row => ids.Contains(row.OrderLineId))
            .Select(row => new { row.OrderLineId, row.Version }).ToListAsync(cancellationToken);
        foreach (var fence in fences)
        {
            var version = stored.SingleOrDefault(row => row.OrderLineId == fence.OrderLineId)?.Version;
            if (version != fence.LedgerVersion)
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange,
                    "Satırın sevk talepleri, bağlı payın okunmasından sonra değişti; hiçbir şey kaydedilmedi.");
            }
        }
    }

    /// <summary>S16: the line's product determination (the last allocation revision) is still what the service read.</summary>
    private async Task RequireDeterminationAsync(SalesDeterminationFence fence, CancellationToken cancellationToken)
    {
        var stored = await dbContext.ContractAllocationRevisions.AsNoTracking()
            .Where(candidate => candidate.OrderLineId == fence.OrderLineId)
            .OrderByDescending(candidate => candidate.Revision)
            .Select(candidate => (decimal?)candidate.Quantity)
            .FirstOrDefaultAsync(cancellationToken);
        if (stored != fence.Determination)
        {
            throw Refused(SalesDraftStoreCodes.ConcurrentChange,
                "Satırın bağlı payı, talebin okunmasından sonra değişti; hiçbir şey kaydedilmedi.");
        }
    }
}
