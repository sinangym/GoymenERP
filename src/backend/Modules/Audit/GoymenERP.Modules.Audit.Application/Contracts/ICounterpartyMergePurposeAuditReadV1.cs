using System.Data.Common;

namespace GoymenERP.Modules.Audit.Application.Contracts;

/// <summary>Exact private KIM-D59 artifact read; no general Audit filter or read permission is exposed.</summary>
public interface ICounterpartyMergePurposeAuditReadV1
{
    Task<CounterpartyMergePurposeAuditArtifactV1?> ReadAsync(CounterpartyMergePurposeAuditSelectorV1 selector,
        Func<CancellationToken, Task> consumerFence, DbTransaction transaction, CancellationToken cancellationToken = default);
}
/// <param name="EventId">The owner's own just-written event id, when known: the read is then a primary-key seek and
/// never ranges over other writers' Audit rows. Every other predicate still applies.</param>
public sealed record CounterpartyMergePurposeAuditSelectorV1(Guid CompanyId, Guid MergedPartyId,
    string CurrentActorId, string OriginalActorId, string OriginalCorrelationId, string IdempotencyKeyHash, Guid? EventId = null);
public sealed record CounterpartyMergePurposeAuditArtifactV1(Guid EventId, string AfterJson, long? VersionBefore,
    long? VersionAfter, string IntegrityHash);
