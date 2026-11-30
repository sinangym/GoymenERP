using System.Data;
using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Identity.Infrastructure.Services;

/// <summary>Identity-only reads in the actual owner's Serializable transaction. Read/range locks
/// survive this participant's disposal until the owner completes its transaction (the native period-session pattern).</summary>
public sealed class IdentityDecisionAuthorityReadSessionV1 : IDisposable, IAsyncDisposable
{
    private readonly IdentityDbContext db;
    private readonly DbConnection connection;
    private readonly DbTransaction transaction;
    private readonly ICompanyContext company;
    private readonly Guid companyId;
    private bool disposed;
    private IdentityDecisionAuthorityReadSessionV1(IdentityDbContext db, DbConnection connection,
        DbTransaction transaction, ICompanyContext company)
    { this.db = db; this.connection = connection; this.transaction = transaction; this.company = company; companyId = company.CompanyId; }

    public static async Task<IdentityDecisionAuthorityReadSessionV1> EnlistAsync(DbConnection connection,
        DbTransaction transaction, ICompanyContext company, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(connection); ArgumentNullException.ThrowIfNull(transaction); ArgumentNullException.ThrowIfNull(company);
        if (!company.IsResolved || company.CompanyId == Guid.Empty || connection.State != ConnectionState.Open
            || !ReferenceEquals(transaction.Connection, connection) || transaction.IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("Identity decision evidence requires the owner's active Serializable transaction.");
        var db = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
            .UseSqlServer(connection, contextOwnsConnection: false).Options, company);
        try
        {
            await db.Database.UseTransactionAsync(transaction, token);
            var session = new IdentityDecisionAuthorityReadSessionV1(db, connection, transaction, company);
            session.RequireActive(); return session;
        }
        catch { await db.DisposeAsync(); throw; }
    }

    public async Task<IdentityDecisionAuthorityProofV1?> ReadAsync(Guid delegator, Guid target, string permission,
        TimeProvider clock, CancellationToken token = default)
    {
        RequireActive(); token.ThrowIfCancellationRequested();
        if (delegator == Guid.Empty || target == Guid.Empty || delegator == target) return null;
        var now = clock.GetUtcNow();
        // These are serializable reads in ONE caller transaction, not sequential independent callbacks:
        // the first actor's rows/ranges remain locked while the second and the native holder projection are read.
        var sender = await ErpAuthorizationService.ReadSnapshotRowsAsync(db, delegator, now, token);
        var receiver = await ErpAuthorizationService.ReadSnapshotRowsAsync(db, target, now, token);
        RequireActive();
        var holders = await new PermissionHolderListPortV1(db, company, clock).ListAsync(new(companyId, permission), token);
        RequireActive(); token.ThrowIfCancellationRequested();
        if (holders.Outcome != UserDirectoryOutcomeV1.Found) return null;
        var from = holders.Holders.SingleOrDefault(holder => holder.UserId == delegator);
        var to = holders.Holders.SingleOrDefault(holder => holder.UserId == target);
        var expires = sender.Concat(receiver).Where(row => row.CompanyId == companyId && row.ValidUntilUtc is not null)
            .Select(row => row.ValidUntilUtc).Min();
        // A scheduled assignment can change ROL-D4 eligibility without a write. Retain its range too
        // and stop at the first future activation; never claim the frozen holder projection past it.
        var nextStart = await db.RoleAssignments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && (row.UserId == delegator || row.UserId == target)
                && row.Status == RoleAssignmentStatus.Active && row.ValidFromUtc > now)
            .Select(row => (DateTimeOffset?)row.ValidFromUtc).MinAsync(token);
        if (nextStart is { } start && (expires is null || start < expires)) expires = start;
        RequireActive(); token.ThrowIfCancellationRequested();
        return new(companyId, delegator, target,
            ErpAuthorizationService.BuildSnapshot(delegator, companyId, [permission], sender),
            ErpAuthorizationService.BuildSnapshot(target, companyId, [permission], receiver), from, to, expires);
    }

    public void RequireActive()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!company.IsResolved || company.CompanyId != companyId || connection.State != ConnectionState.Open
            || !ReferenceEquals(transaction.Connection, connection) || transaction.IsolationLevel != IsolationLevel.Serializable
            || db.Database.CurrentTransaction is not { } current || !ReferenceEquals(current.GetDbTransaction(), transaction)
            || db.ChangeTracker.HasChanges()) throw new InvalidOperationException("Identity decision transaction is no longer active.");
    }
    public void Dispose() { if (disposed) return; disposed = true; db.Dispose(); }
    public async ValueTask DisposeAsync() { if (disposed) return; disposed = true; await db.DisposeAsync(); }
}
