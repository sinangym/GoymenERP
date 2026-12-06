using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D11/D22/D87/D102. The balance read and the economic fact are one SERIALIZABLE
/// transaction. No callback retry: a deadlock/serialization failure is unavailable,
/// leaves no command key, and the user may retry with the same key. InMemory is only
/// for explicitly synthetic service fixtures; the real ledger guard refuses it.
/// </summary>
internal static class FinanceTreasuryTransaction
{
    private sealed class Attempt { internal bool NumberReservationAttempted; }
    private static readonly ConditionalWeakTable<FinanceDbContext, Attempt> ActiveAttempts = new ConditionalWeakTable<FinanceDbContext, Attempt>();

    internal static void MarkNumberReservation(FinanceDbContext dbContext)
    {
        if (!ActiveAttempts.TryGetValue(dbContext, out var attempt))
            throw new InvalidOperationException("Belge numarası yalnız aktif kayıt işlemi içinde ayrılır.");
        attempt.NumberReservationAttempted = true;
    }

    // The marker survives a provider aborting/disconnecting the DbTransaction. Save helpers must
    // rethrow before a legacy conflict/replay conversion can hide a partially executed SQL save.
    internal static bool RequiresFullRollback(FinanceDbContext dbContext) => ActiveAttempts.TryGetValue(dbContext, out _);

    private static bool TryRegisterAttempt(FinanceDbContext dbContext, Attempt attempt)
    {
        // A competing or nested operation cannot replace the original rollback marker.
        lock (ActiveAttempts)
        {
            if (ActiveAttempts.TryGetValue(dbContext, out _)) return false;
            ActiveAttempts.Add(dbContext, attempt);
            return true;
        }
    }

    internal static async Task<T> ExecuteAsync<T>(
        FinanceDbContext dbContext, Func<Task<T>> operation, Func<Task<T>> unavailable,
        IAuditTransactionWriterV1? auditOwner, CancellationToken cancellationToken, Func<T, bool>? successful = null,
        Func<T, Task<bool>>? canCommit = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (dbContext.ChangeTracker.HasChanges() || auditOwner is { HasPendingDrafts: true })
            return await unavailable();
        var attempt = new Attempt();
        if (!TryRegisterAttempt(dbContext, attempt)) return await unavailable();
        IDbContextTransaction? transaction = null;
        var ownsTransaction = false;
        var completed = false;
        var rolledBack = false;
        var operationStarted = false;
        try
        {
            if (dbContext.Database.IsRelational())
            {
                transaction = dbContext.Database.CurrentTransaction;
                if (transaction is null)
                {
                    transaction = await dbContext.Database.BeginTransactionAsync(
                        IsolationLevel.Serializable, cancellationToken);
                    ownsTransaction = true;
                }
                else if (transaction.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
                {
                    // Do not abort or upgrade a caller transaction that this operation has not touched.
                    transaction = null;
                    return await unavailable();
                }
            }

            operationStarted = true;
            var result = await operation();
            // Settings can already have flushed its reservation/audit to this SAME transaction.
            // A subsequent denial or unavailable result must not commit a consumed number alone.
            if (attempt.NumberReservationAttempted && successful?.Invoke(result) != true)
            {
                await RollbackAsync();
                completed = true;
                return result;
            }
            // Optional owner fence for a request-scoped authority that can expire during SaveChanges.
            // The normal callers retain their existing contract when no fence is supplied.
            if (canCommit is not null && !await canCommit(result))
            {
                await RollbackAsync();
                completed = true;
                return await unavailable();
            }
            if (ownsTransaction) await transaction!.CommitAsync(cancellationToken);
            completed = true;
            return result;
        }
        catch (Exception exception) when (IsTreasuryDatabaseFailure(exception))
        {
            await RollbackAsync();
            if (operationStarted)
            {
                dbContext.ChangeTracker.Clear();
                auditOwner?.DiscardPending();
            }
            return await unavailable();
        }
        finally
        {
            ActiveAttempts.Remove(dbContext);
            if (!completed)
            {
                await RollbackAsync();
            }
            // Only an accepted attempt owns its staged drafts. Rejecting a weaker borrowed
            // transaction must preserve the caller's tracker and shared pending Audit batch.
            if (operationStarted)
            {
                dbContext.ChangeTracker.Clear();
                auditOwner?.DiscardPending();
            }
            if (ownsTransaction) await transaction!.DisposeAsync();
        }

        async Task RollbackAsync()
        {
            if (transaction is null || rolledBack) return;
            rolledBack = true;
            try { await transaction.RollbackAsync(CancellationToken.None); }
            catch (Exception exception) when (exception is DbException or InvalidOperationException)
            { /* A deadlock victim can already have been rolled back by SQL Server. */ }
        }
    }
    /// <summary>
    /// A SQL1205 deadlock victim in each shape EF Core surfaces it: SqlClient's own exception (raised while rows are
    /// read), the save's DbUpdateException, and either one inside the InvalidOperationException EF's non-retrying
    /// execution strategy adds when the statement or the save fails while it starts. The victim's transaction is the
    /// same in all four; an owner that answers a lost decision race must not answer one of them as unavailable.
    /// </summary>
    internal static bool IsDeadlockVictim(Exception error) => error is SqlException { Number: 1205 }
        or DbUpdateException { InnerException: SqlException { Number: 1205 } }
        or InvalidOperationException { InnerException: SqlException { Number: 1205 } }
        or InvalidOperationException { InnerException: DbUpdateException { InnerException: SqlException { Number: 1205 } } };

    internal static bool IsTreasuryDatabaseFailure(Exception error) => error is DbException or DbUpdateException
        || error is InvalidOperationException { InnerException: SqlException { Number: 1205 or 1222 } }
        || error is InvalidOperationException
            { InnerException: DbUpdateException { InnerException: SqlException { Number: 1205 or 1222 } } };

}
