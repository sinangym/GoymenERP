using System.Data;
using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Work.Infrastructure.Delegations;

/// <summary>Work-owned read-only Serializable lease. Its separate connection retains native read/range locks
/// across the complete command, including that command's independent commit and disposal.</summary>
public sealed class WorkDelegationReadSessionV1 : IDisposable, IAsyncDisposable
{
    private readonly WorkDbContext db;
    private readonly DbConnection connection;
    private readonly DbTransaction transaction;
    private readonly ICompanyContext company;
    private readonly Guid companyId;
    private bool disposed;
    private WorkDelegationReadSessionV1(WorkDbContext db, DbConnection connection, DbTransaction transaction, ICompanyContext company)
    { this.db = db; this.connection = connection; this.transaction = transaction; this.company = company; companyId = company.CompanyId; }

    // Own connection: never enlist/adopt a native command's scoped DbContext or transaction.
    public static async Task<WorkDelegationReadSessionV1> OpenAsync(string connectionString,
        ICompanyContext company, CancellationToken token = default)
    {
        if (!company.IsResolved || company.CompanyId == Guid.Empty) throw new InvalidOperationException("Company is required.");
        var db = new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>().UseSqlServer(connectionString).Options, company);
        try
        {
            await db.Database.OpenConnectionAsync(token);
            await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            var session = new WorkDelegationReadSessionV1(db, db.Database.GetDbConnection(),
                db.Database.CurrentTransaction!.GetDbTransaction(), company);
            session.RequireActive(); return session;
        }
        catch { await db.DisposeAsync(); throw; }
    }

    public DbConnection Connection => connection;
    public DbTransaction Transaction => transaction;

    public async Task<WorkDelegationViewV1?> ReadAsync(Guid id, WorkInboxItemV1 item, Guid target,
        string permission, TimeProvider clock, CancellationToken token = default)
    {
        RequireActive(); token.ThrowIfCancellationRequested();
        if (id == Guid.Empty || target == Guid.Empty || item.Excludes(target.ToString("D"))) return null;
        // Read the actual row even if revoked: no projected pre-await eligibility result is adopted.
        var row = await db.Delegations.AsNoTracking().SingleOrDefaultAsync(value => value.CompanyId == companyId && value.Id == id, token);
        RequireActive(); token.ThrowIfCancellationRequested();
        var now = clock.GetUtcNow();
        if (row is null || row.DelegateUserId != target || row.DelegatorUserId == target || row.Kind != item.Kind
            || row.ApproverPermission != permission || row.Version != 1 || row.RevokedAtUtc is not null
            || row.RevokedByUserId is not null || row.StartsAtUtc > now || row.EndsAtUtc <= now) return null;
        return new(row.Id, row.CompanyId, row.Kind, row.ApproverPermission, row.DelegatorUserId, row.DelegateUserId,
            row.StartsAtUtc, row.EndsAtUtc, row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            row.RecordedByUserId, row.RecordedAtUtc, row.Reason, row.RevokedByUserId, row.RevokedAtUtc, row.RevocationReason);
    }
    public void RequireActive()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!company.IsResolved || company.CompanyId != companyId || connection.State != ConnectionState.Open
            || !ReferenceEquals(transaction.Connection, connection) || transaction.IsolationLevel != IsolationLevel.Serializable
            || db.Database.CurrentTransaction is not { } current || !ReferenceEquals(current.GetDbTransaction(), transaction)
            || db.ChangeTracker.HasChanges()) throw new InvalidOperationException("Work delegation transaction is no longer active.");
    }
    public void Dispose() { if (disposed) return; disposed = true; db.Dispose(); }
    public async ValueTask DisposeAsync() { if (disposed) return; disposed = true; await db.DisposeAsync(); }
}
