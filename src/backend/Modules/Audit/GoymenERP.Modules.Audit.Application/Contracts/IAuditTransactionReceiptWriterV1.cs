using System.Data;

namespace GoymenERP.Modules.Audit.Application.Contracts;

/// <summary>
/// Same company-fenced batch write as <see cref="IAuditTransactionWriterV1"/>, additionally answering the ids of the
/// events it appended, in draft order. An owner that must prove its own just-written event inside a Serializable
/// transaction reads it back by that primary key instead of scanning the Audit table, so a concurrent writer's
/// uncommitted Audit row is never part of its read set.
/// </summary>
public interface IAuditTransactionReceiptWriterV1 : IAuditTransactionWriterV1
{
    Task<IReadOnlyList<Guid>> WritePendingWithEventIdsAsync(IDbTransaction transaction, CancellationToken cancellationToken = default);
}
