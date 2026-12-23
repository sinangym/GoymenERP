using System.Data;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryStore
{
    private bool stockCountCommandActive;

    private async Task SaveStockCountAsync(Func<CancellationToken, Task> fence, CancellationToken token)
    {
        await fence(token);
        // Flush this command's real scoped collector in its existing TX before SaveChanges. A later
        // SavingChanges interceptor refusal must not leave an audit interceptor's attached batch for a retry.
        await lossDecisionAuditWriter!.WritePendingAsync(dbContext.Database.CurrentTransaction!.GetDbTransaction(), token);
        await fence(token);
        if (lossDecisionAuditWriter.HasPendingDrafts) throw StockCountError(503, InventoryStockCountCodesV1.Unavailable);
        await dbContext.SaveChangesAsync(token);
        await fence(token);
    }

    private async Task<InventoryStockCountResultV1> RunStockCountCommandAsync(
        Func<Func<CancellationToken, Task>, bool, Task<InventoryStockCountResultV1>> command,
        Func<CancellationToken, Task> freshAuthorityFence, bool decision, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        try
        {
            return await RunOwnedStockCountAsync(command, freshAuthorityFence, decision, false, token);
        }
        catch (StockCountSaveRace)
        {
            // Dispose and discard the failed mutation before reading a winner in one fresh, read-only transaction.
            // No mutation retry or durable concurrency refusal is produced here.
            return await RunOwnedStockCountAsync(command, freshAuthorityFence, decision, true, token);
        }
    }

    private async Task<InventoryStockCountResultV1> RunOwnedStockCountAsync(
        Func<Func<CancellationToken, Task>, bool, Task<InventoryStockCountResultV1>> command,
        Func<CancellationToken, Task> freshAuthorityFence, bool decision, bool replayOnly, CancellationToken token)
    {
        // Refuse entry outside cleanup: another caller's transaction, tracker and audit drafts belong to that caller.
        if (lossDecisionAuditWriter is null || System.Transactions.Transaction.Current is not null
            || !dbContext.Database.IsRelational() || dbContext.Database.CurrentTransaction is not null
            || dbContext.ChangeTracker.HasChanges() || lossDecisionAuditWriter.HasPendingDrafts
            || stockCountCommandActive)
            throw StockCountError(503, InventoryStockCountCodesV1.Unavailable);
        RequireResolvedCompany();
        var companyId = companyContext.CompanyId;
        async Task Fence(CancellationToken current)
        {
            if (!companyContext.IsResolved || companyContext.CompanyId != companyId)
                throw StockCountError(403, InventoryStockCountCodesV1.Forbidden);
            await freshAuthorityFence(current);
            if (!companyContext.IsResolved || companyContext.CompanyId != companyId)
                throw StockCountError(403, InventoryStockCountCodesV1.Forbidden);
        }

        var completed = await RunCoreAsync();
        // Release only after commit/dispose and native owned cleanup; refusal cannot roll back a committed result.
        await Fence(token);
        token.ThrowIfCancellationRequested();
        return completed;

        async Task<InventoryStockCountResultV1> RunCoreAsync()
        {
            stockCountCommandActive = true;
            try
            {
                await using var owned = await dbContext.Database.BeginTransactionAsync(
                    decision ? IsolationLevel.Serializable : IsolationLevel.ReadCommitted, token);
                try
                {
                    await Fence(token);
                    var result = await command(Fence, replayOnly);
                    await Fence(token);
                    // AuditSaveChangesInterceptor may have flushed already; without it use the same scoped writer/TX.
                    if (lossDecisionAuditWriter.HasPendingDrafts)
                    {
                        await lossDecisionAuditWriter.WritePendingAsync(owned.GetDbTransaction(), token);
                        await Fence(token);
                    }
                    if (lossDecisionAuditWriter.HasPendingDrafts)
                        throw StockCountError(503, InventoryStockCountCodesV1.Unavailable);
                    await Fence(token);
                    await owned.CommitAsync(token);
                    return result;
                }
                catch (Exception exception)
                {
                    // Even an unconfirmed rollback or failed dispose must not retain this owned attempt's
                    // tracked mutation/audit drafts. Cleanup errors escape here, before any winner replay.
                    try
                    {
                        await owned.RollbackAsync(CancellationToken.None);
                    }
                    finally
                    {
                        try
                        {
                            await owned.DisposeAsync();
                        }
                        finally
                        {
                            try { dbContext.ChangeTracker.Clear(); }
                            finally { lossDecisionAuditWriter.DiscardPending(); }
                        }
                    }
                    if (exception is DbUpdateException update
                            && (update is DbUpdateConcurrencyException || IsUniqueConstraintViolation(update))
                        || IsDeadlockVictim(exception))
                    {
                        if (replayOnly) throw StockCountError(409, InventoryStockCountCodesV1.ConcurrentChange, exception);
                        throw new StockCountSaveRace(exception);
                    }
                    await RecordPhysicalRefusalAfterRollbackAsync(exception);
                    throw;
                }
            }
            finally
            {
                stockCountCommandActive = false;
                negativeValidationTransaction = null;
                negativeCountBoundaries.Clear();
            }
        }
    }

    /// <summary>SQL Server ended a lock cycle by rolling this transaction back (1205), whichever read or write carried it.</summary>
    internal static bool IsDeadlockVictim(Exception? exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is SqlException { Number: 1205 }) return true;
        return false;
    }

    private sealed class StockCountSaveRace(Exception inner) : Exception("Stock count save race.", inner);
}
