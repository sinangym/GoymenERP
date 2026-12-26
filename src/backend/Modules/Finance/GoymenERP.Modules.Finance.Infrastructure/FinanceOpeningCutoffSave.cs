using System.Data;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// YOL-D259: a save of dated Finance rows outside any transaction runs in a short ReadCommitted transaction (the unit
/// SaveChanges would open itself), so the opening cut-off lock is its first step and <see cref="FinanceOpeningCutoffGuard"/>
/// judges the rows under it. <see cref="FinanceDbContext"/> does this for every asynchronous save; a command that must read
/// again under its locks before it writes opens the transaction itself with <see cref="BeginAsync"/>.
/// </summary>
internal static class FinanceOpeningCutoffSave
{
    /// <summary>
    /// Opens that transaction ahead of the save, for a command that must read again under its locks before it writes. Null
    /// when a caller's transaction is already open or the provider is not relational: there is nothing to commit here.
    /// </summary>
    internal static async Task<IDbContextTransaction?> BeginAsync(FinanceDbContext dbContext, CancellationToken cancellationToken) =>
        !dbContext.Database.IsRelational() || dbContext.Database.CurrentTransaction is not null
            ? null
            : await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

    /// <summary>Whether the pending changes hold a row the opening cut-off judges.</summary>
    internal static bool WritesDatedRows(FinanceDbContext dbContext) => dbContext.ChangeTracker.Entries().Any(entry =>
        entry.State is EntityState.Added or EntityState.Modified
        && FinanceOpeningCutoffCatalog.RuleFor(entry.Metadata.ClrType) is { Class: not FinanceOpeningCutoffCatalog.RowClass.NoBalance });
}
