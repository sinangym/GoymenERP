using System.Text.Json;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.SalesContracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// AG-079 / AG-108 (SAT-D524, K-04): the bağlantı half of the Sales store. The attempt rules are the contract's (ADR-011 §2–§8) in
/// the commitment's own attempt table. One save writes the ledger (allocated total + version), the appended allocation revisions,
/// the attempt and the audit event. The ledger's <c>Version</c> is the optimistic token: two concurrent binds of the same contract
/// both read version v, only one update of v commits and the other is the save's concurrent change (nothing of it is stored).
/// CK_ContractCommitments_Quantity refuses a bound total above the bağlantı in SQL as well. Sales writes only its own tables.
/// </summary>
public sealed partial class SalesStore : ISalesContractCommitmentStore
{
    private const string CommitmentEntityType = "Sales.ContractCommitment";

    public async Task<SalesContractCommitmentReplay?> FindCommitmentReplayAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, CancellationToken cancellationToken = default)
    {
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireCommitmentCommand(commandName);
        RequireResolvedCompany();
        var attempt = await FindCommitmentAttemptAsync(commandName, IdempotencyKeyHash(envelope.IdempotencyKey), cancellationToken);
        if (attempt is null)
        {
            return null;
        }

        RequireSameCommitmentRequest(attempt, envelope.ActorId.Trim(), requestHash);
        return await ReadCommitmentReplayAsync(attempt, cancellationToken);
    }

    public async Task<SalesContractCommitmentStoreResult> StoreCommitmentAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        SalesContractCommitment commitment, SalesDraftStateAudit audit, CancellationToken cancellationToken = default)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(commitment);
        RequireContractAudit(audit);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        var companyId = RequireResolvedCompany();
        RequireCompany(commitment.CompanyId);
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await FindCommitmentAttemptAsync(SalesContractCommitmentCommands.RecordV1, keyHash, cancellationToken);
        if (attempt is not null)
        {
            return await ReplayCommitmentAttemptAsync(attempt, actorId, requestHash, cancellationToken);
        }

        if (commitment.Version != 1 || commitment.Revisions.Count != 0
            || !string.Equals(commitment.CreatedBy, actorId, StringComparison.Ordinal)
            || !await dbContext.Contracts.AsNoTracking().AnyAsync(row => row.Id == commitment.ContractId, cancellationToken))
        {
            throw new ArgumentException("Bağlantı şirketin var olan sözleşmesine, yazma zarfının aktörü adına, boş olarak kaydedilir.",
                nameof(commitment));
        }

        // A second bağlantı of the same contract loses at the primary key (the save's concurrent change).
        var now = timeProvider.GetUtcNow();
        dbContext.ContractCommitments.Add(new ContractCommitmentRow
        {
            CompanyId = companyId,
            ContractId = commitment.ContractId,
            PartyId = commitment.PartyId,
            CompanyAccountId = commitment.CompanyAccountId,
            UnitId = commitment.UnitId,
            CommittedQuantity = commitment.CommittedQuantity,
            AllocatedQuantity = 0m,
            CreatedBy = commitment.CreatedBy,
            CreatedAtUtc = commitment.CreatedAtUtc,
            Version = commitment.Version,
            UpdatedAtUtc = commitment.UpdatedAtUtc,
            CorrelationId = envelope.CorrelationId.Trim(),
        });
        dbContext.ContractCommitmentAttempts.Add(NewCommitmentAttempt(companyId, SalesContractCommitmentCommands.RecordV1, keyHash,
            requestHash, actorId, AttemptOutcomeRecorded, commitment.ContractId, null, envelope.CorrelationId, now));
        EnqueueCommitmentAudit(envelope, companyId, audit, commitment, null, "{}", []);
        await SaveAsync(cancellationToken);
        return new SalesContractCommitmentStoreResult(commitment, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    public async Task<SalesContractCommitmentStoreResult?> ChangeCommitmentAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, Guid contractId, Action<SalesContractCommitment, DateTimeOffset> mutate, SalesDraftStateAudit audit,
        SalesOrderVersionFence? orderFence = null, CancellationToken cancellationToken = default,
        IReadOnlyList<SalesShipmentRequestLedgerFence>? requestFences = null)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(mutate);
        RequireContractAudit(audit);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireCommitmentCommand(commandName);
        if (commandName == SalesContractCommitmentCommands.RecordV1)
        {
            throw new ArgumentException("Kayıt kendi mağaza yöntemini kullanır.", nameof(commandName));
        }

        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await FindCommitmentAttemptAsync(commandName, keyHash, cancellationToken);
        if (attempt is not null)
        {
            return await ReplayCommitmentAttemptAsync(attempt, actorId, requestHash, cancellationToken);
        }

        if (contractId == Guid.Empty)
        {
            return null;
        }

        // S16: the lines whose shipment requests bound this change are locked first and their ledgers re-read in this transaction.
        var fences = requestFences ?? [];
        await using var lineLock = await BeginLineLockedAsync(fences.Select(fence => fence.OrderLineId), cancellationToken);
        await RequireRequestLedgersAsync(fences, cancellationToken);
        var row = await dbContext.ContractCommitments.SingleOrDefaultAsync(candidate => candidate.ContractId == contractId,
            cancellationToken);
        if (row is null)
        {
            return null;
        }

        var item = await RestoreCommitmentAsync(row, tracked: true, cancellationToken);
        var before = CommitmentAuditState(item);
        var versionBefore = item.Version;
        var countBefore = item.Revisions.Count;
        var now = timeProvider.GetUtcNow();
        mutate(item, now);
        var appended = item.PendingRevisions;
        var proposals = item.ChangedProposals;
        if ((appended.Count == 0 && proposals.Count != 1) || (appended.Count != 0 && proposals.Count != 0)
            || item.Version != versionBefore + 1 || item.ContractId != row.ContractId || item.CompanyId != companyId
            || item.Revisions.Count != countBefore + appended.Count
            || appended.Any(revision => !string.Equals(revision.RecordedBy, actorId, StringComparison.Ordinal))
            || proposals.Any(proposal => !string.Equals(proposal.DecidedBy ?? proposal.ProposedBy, actorId, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("Bağlantı değişikliği tam olarak bir sürüm ilerletir, aktörün adına sürüm ekler ve kaydı değiştirmez.");
        }

        if (orderFence is not null)
        {
            // R11 (finding 2) / R12 (4): the target order joins the save only after the domain accepted the change, so a refused
            // command's terminal record never writes the order row (SalesStore.ShipmentRequests.FenceOrderAsync).
            await FenceOrderAsync(orderFence, cancellationToken);
        }

        row.AllocatedQuantity = item.AllocatedQuantity;
        row.CommittedQuantity = item.CommittedQuantity;
        row.UpdatedAtUtc = item.UpdatedAtUtc;
        foreach (var proposal in proposals)
        {
            var stored = await dbContext.ContractCommitmentIncreases
                .SingleOrDefaultAsync(candidate => candidate.ProposalId == proposal.ProposalId, cancellationToken);
            if (stored is null)
            {
                dbContext.ContractCommitmentIncreases.Add(new ContractCommitmentIncreaseRow
                {
                    CompanyId = companyId,
                    ProposalId = proposal.ProposalId,
                    ContractId = item.ContractId,
                    ProposalNo = proposal.ProposalNo,
                    FromQuantity = proposal.FromQuantity,
                    ToQuantity = proposal.ToQuantity,
                    State = (int)proposal.State,
                    ProposedBy = proposal.ProposedBy,
                    ProposedAtUtc = proposal.ProposedAtUtc,
                    Reason = proposal.Reason,
                    CorrelationId = envelope.CorrelationId.Trim(),
                });
            }
            else
            {
                stored.State = (int)proposal.State;
                stored.DecidedBy = proposal.DecidedBy;
                stored.DecidedAtUtc = proposal.DecidedAtUtc;
                stored.DecisionReason = proposal.DecisionReason;
            }
        }

        row.Version = item.Version;
        var sequence = countBefore;
        foreach (var revision in appended)
        {
            dbContext.ContractAllocationRevisions.Add(new ContractAllocationRevisionRow
            {
                CompanyId = companyId,
                AllocationId = revision.AllocationId,
                Revision = revision.Revision,
                Sequence = ++sequence,
                ContractId = item.ContractId,
                OrderId = revision.OrderId,
                OrderLineId = revision.OrderLineId,
                ProductId = revision.ProductId,
                Quantity = revision.Quantity,
                Delta = revision.Delta,
                Change = (int)revision.Change,
                RecordedBy = revision.RecordedBy,
                RecordedAtUtc = revision.RecordedAtUtc,
                Reason = revision.Reason,
                CoveredByOrderRevision = revision.CoveredByOrderRevision,
                CoveredByApprover = revision.CoveredByApprover,
                CorrelationId = envelope.CorrelationId.Trim(),
            });
        }

        dbContext.ContractCommitmentAttempts.Add(NewCommitmentAttempt(companyId, commandName, keyHash, requestHash, actorId,
            AttemptOutcomeRecorded, item.ContractId, null, envelope.CorrelationId, now));
        EnqueueCommitmentAudit(envelope, companyId, audit, item, versionBefore, before, appended);
        await SaveAsync(cancellationToken);
        if (lineLock is not null)
        {
            await lineLock.CommitAsync(cancellationToken);
        }

        return new SalesContractCommitmentStoreResult(item, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    /// <summary>S31: the audit of a share released by an approved remainder reduction (the commitment's own event, same save).</summary>
    private static readonly SalesDraftStateAudit RemainderShareReleasedAudit = new("sales.contract.allocation-released-by-remainder.v1",
        "ReleaseContractAllocationByRemainder", "Sipariş satırı kalanı azaltıldı; bağlı payın fazlası bağlantıya geri açıldı");

    private const string RemainderShareReleaseReason = "Satır kalanı onaylı olarak azaltıldı; yeni miktarı aşan bağlı pay serbest bırakıldı.";

    public async Task ReleaseShareWithinRemainderAsync(SalesDraftWriteEnvelope envelope, SalesRemainderShareRelease release,
        CancellationToken cancellationToken = default)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(release);
        RequireEnvelope(envelope);
        if (release.OrderLineId == Guid.Empty || release.NewQuantity < 0m || release.Requested < 0m
            || release.Requested > release.NewQuantity || release.Determination <= release.NewQuantity)
        {
            throw new ArgumentException("Kalan payı bırakma yalnız yeni miktarı aşan payı, S29 tabanının üstünde bırakır.", nameof(release));
        }

        var companyId = RequireResolvedCompany();
        var actorId = envelope.ActorId.Trim();
        if (dbContext.Database.IsRelational())
        {
            // The remainder approval's own transaction (its decision boundary or the S15 release transaction): never one of its own.
            var transaction = dbContext.Database.CurrentTransaction
                ?? throw new InvalidOperationException("Kalan payı bırakma yalnız satır kalanı onayının açık SQL işleminde çalışır.");
            if (salesLineLocks is null)
            {
                throw Refused(SalesLineLockUnavailableCode, "Satış satırı kilidi bu host'ta kayıtlı değil; hiçbir şey kaydedilmedi.");
            }

            try
            {
                await salesLineLocks.Bind((System.Data.Common.DbConnection)dbContext.Database.GetDbConnection(),
                    (System.Data.Common.DbTransaction)transaction.GetDbTransaction()).AcquireAsync(release.OrderLineId, cancellationToken);
            }
            catch (GoymenERP.BuildingBlocks.Concurrency.SalesOrderLineBusyException exception)
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Satış satırı başka bir yazmada kilitli; hiçbir şey kaydedilmedi.", exception);
            }
        }

        // A13: the shipped quantity the floor was measured with is read again only now, under the line lock.
        if (release.Shipped is { } shippedFence)
        {
            var again = await shippedFence.ReadAgainAsync(cancellationToken);
            if (again != shippedFence.Expected)
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Satırın kesin sevki kalan onayının okumasından sonra değişti; hiçbir şey kaydedilmedi.");
            }
        }

        // S16 under the lock: the requests and the share are still what the service measured (S29 floor ≤ new quantity).
        await RemainderDecisionReadFenceAsync(cancellationToken);
        await RequireRequestLedgersAsync([new SalesShipmentRequestLedgerFence(release.OrderLineId, release.LedgerVersion)], cancellationToken);
        await RequireDeterminationAsync(new SalesDeterminationFence(release.OrderLineId, release.Determination), cancellationToken);
        var last = await dbContext.ContractAllocationRevisions.AsNoTracking()
            .Where(candidate => candidate.OrderLineId == release.OrderLineId)
            .OrderByDescending(candidate => candidate.Revision)
            .Select(candidate => new { candidate.AllocationId, candidate.ContractId, candidate.OrderId })
            .FirstAsync(cancellationToken);
        if (last.OrderId != release.OrderId)
        {
            throw new InvalidOperationException("Satırın bağlı payı başka bir siparişe ait; hiçbir şey kaydedilmedi.");
        }

        var row = await dbContext.ContractCommitments.SingleAsync(candidate => candidate.ContractId == last.ContractId, cancellationToken);
        var item = await RestoreCommitmentAsync(row, tracked: true, cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var before = CommitmentAuditState(item);
        var versionBefore = item.Version;
        var countBefore = item.Revisions.Count;
        var now = timeProvider.GetUtcNow();
        var released = item.Release(last.AllocationId, release.NewQuantity, actorId, RemainderShareReleaseReason, now)
            ?? throw new InvalidOperationException("Bağlı pay yeni miktarın üstünde okunmuştu; bırakılacak pay bulunamadı.");
        item.TouchForReleases(now);
        var appended = item.PendingRevisions;
        if (appended.Count != 1 || !ReferenceEquals(appended[0], released) || released.Quantity != release.NewQuantity
            || item.Version != versionBefore + 1 || item.CompanyId != companyId || item.Revisions.Count != countBefore + 1)
        {
            throw new InvalidOperationException("Kalan payı bırakma tam olarak bir Released sürümü ve bir sürüm adımı ekler.");
        }

        // Staged only: the remainder decision's single save writes the ledger, the revision and this audit with the decision.
        row.AllocatedQuantity = item.AllocatedQuantity;
        row.UpdatedAtUtc = item.UpdatedAtUtc;
        row.Version = item.Version;
        dbContext.ContractAllocationRevisions.Add(new ContractAllocationRevisionRow
        {
            CompanyId = companyId,
            AllocationId = released.AllocationId,
            Revision = released.Revision,
            Sequence = countBefore + 1,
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
        EnqueueCommitmentAudit(envelope, companyId, RemainderShareReleasedAudit, item, versionBefore, before, appended);
    }

    public async Task RecordCommitmentRefusalAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid contractId, SalesDraftTerminalRefusal refusal, CancellationToken cancellationToken = default)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(refusal);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireCommitmentCommand(commandName);
        if (commandName == SalesContractCommitmentCommands.RecordV1)
        {
            throw new ArgumentException("Yalnız bir tahsis komutu terminal ret kaydeder.", nameof(commandName));
        }

        var companyId = RequireResolvedCompany();
        if (refusal.Status is < 400 or > 599 || string.IsNullOrWhiteSpace(refusal.Code) || refusal.Errors is null
            || refusal.Errors.Any(error => error is null || string.IsNullOrWhiteSpace(error.Field) || string.IsNullOrWhiteSpace(error.Code)))
        {
            throw new ArgumentException("Terminal ret bir durum, bir kod ve tam alan hataları taşır.", nameof(refusal));
        }

        if (contractId == Guid.Empty)
        {
            throw new ArgumentException("Sözleşme kimliği boş olamaz.", nameof(contractId));
        }

        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        if (await FindCommitmentAttemptAsync(commandName, keyHash, cancellationToken) is not null)
        {
            throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar zaten bir deneme taşıyor; tekrar onu alır.");
        }

        dbContext.ContractCommitmentAttempts.Add(NewCommitmentAttempt(companyId, commandName, keyHash, requestHash,
            envelope.ActorId.Trim(), AttemptOutcomeRefused, contractId, JsonSerializer.Serialize(refusal, Json), envelope.CorrelationId,
            timeProvider.GetUtcNow()));
        await SaveAsync(cancellationToken);
    }

    public async Task<SalesContractCommitment?> FindCommitmentAsync(Guid contractId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var row = await dbContext.ContractCommitments.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.ContractId == contractId, cancellationToken);
        return row is null ? null : await RestoreCommitmentAsync(row, tracked: false, cancellationToken);
    }

    public async Task<decimal?> FindLineDeterminationAsync(Guid orderLineId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var last = await dbContext.ContractAllocationRevisions.AsNoTracking()
            .Where(candidate => candidate.OrderLineId == orderLineId)
            .OrderByDescending(candidate => candidate.Revision)
            .Select(candidate => (decimal?)candidate.Quantity)
            .FirstOrDefaultAsync(cancellationToken);
        return last;
    }

    public async Task<IReadOnlyList<SalesContractCommitment>> ListCommitmentsAsync(int limit, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        if (limit < 1 || limit > SalesContractCommitmentApiV1.MaximumListed)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        var rows = await dbContext.ContractCommitments.AsNoTracking().OrderByDescending(row => row.CreatedAtUtc)
            .ThenByDescending(row => row.ContractId).Take(limit).ToListAsync(cancellationToken);
        var items = new List<SalesContractCommitment>(rows.Count);
        foreach (var row in rows)
        {
            items.Add(await RestoreCommitmentAsync(row, tracked: false, cancellationToken));
        }

        return items;
    }

    private async Task<SalesContractCommitment> RestoreCommitmentAsync(ContractCommitmentRow row, bool tracked,
        CancellationToken cancellationToken)
    {
        // The revisions are append-only and never tracked for change; the ledger row is the token.
        _ = tracked;
        var revisions = await dbContext.ContractAllocationRevisions.AsNoTracking()
            .Where(candidate => candidate.ContractId == row.ContractId)
            .OrderBy(candidate => candidate.Sequence)
            .ToListAsync(cancellationToken);
        if (revisions.Select((candidate, index) => candidate.Sequence == index + 1).Any(match => !match))
        {
            throw new InvalidOperationException("Kayıtlı bağlantı tahsis sırası kesintili.");
        }

        var commitment = SalesContractCommitment.Restore(row.ContractId, row.CompanyId, row.PartyId, row.CompanyAccountId, row.UnitId,
            row.CommittedQuantity, row.AllocatedQuantity, row.CreatedBy, row.CreatedAtUtc, row.Version, row.UpdatedAtUtc,
            [.. revisions.Select(candidate => new SalesContractAllocationRevision(candidate.AllocationId, candidate.Revision,
                candidate.OrderId, candidate.OrderLineId, candidate.ProductId, candidate.Quantity, candidate.Delta,
                (SalesContractAllocationChange)candidate.Change, candidate.RecordedBy, candidate.RecordedAtUtc, candidate.Reason,
                candidate.CoveredByOrderRevision, candidate.CoveredByApprover))]);
        var increases = await dbContext.ContractCommitmentIncreases.AsNoTracking()
            .Where(candidate => candidate.ContractId == row.ContractId)
            .OrderBy(candidate => candidate.ProposalNo)
            .ToListAsync(cancellationToken);
        commitment.RestoreIncreaseProposals([.. increases.Select(candidate => new SalesContractIncreaseProposal(candidate.ProposalId,
            candidate.ProposalNo, candidate.FromQuantity, candidate.ToQuantity, (SalesContractIncreaseState)candidate.State,
            candidate.ProposedBy, candidate.ProposedAtUtc, candidate.Reason, candidate.DecidedBy, candidate.DecidedAtUtc,
            candidate.DecisionReason))]);
        return commitment;
    }

    private Task<ContractCommitmentAttemptRow?> FindCommitmentAttemptAsync(string commandName, string keyHash,
        CancellationToken cancellationToken) =>
        dbContext.ContractCommitmentAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);

    private static ContractCommitmentAttemptRow NewCommitmentAttempt(Guid companyId, string commandName, string keyHash,
        string requestHash, string actorId, int outcome, Guid contractId, string? refusalJson, string correlationId,
        DateTimeOffset now) => new()
    {
        CompanyId = companyId,
        CommandName = commandName,
        IdempotencyKeyHash = keyHash,
        RequestHash = requestHash,
        ActorId = actorId,
        Outcome = outcome,
        ContractId = contractId,
        RefusalJson = refusalJson,
        CorrelationId = correlationId.Trim(),
        RecordedAtUtc = now,
    };

    private static void RequireCommitmentCommand(string commandName)
    {
        if (!SalesContractCommitmentCommands.IsCommitmentCommand(commandName))
        {
            throw new ArgumentException("Yalnız bağlantı komutları bu deneme kaydını taşır.", nameof(commandName));
        }
    }

    private static void RequireSameCommitmentRequest(ContractCommitmentAttemptRow attempt, string actorId, string requestHash)
    {
        if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal)
            || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
        {
            throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
        }
    }

    /// <summary>
    /// ADR-011 §4: a recorded attempt answers the commitment as it is NOW (the ledger is append-only; the replay names the same
    /// allocation and its later revisions, never a second change). A refusal answers the same refusal.
    /// </summary>
    private async Task<SalesContractCommitmentReplay> ReadCommitmentReplayAsync(ContractCommitmentAttemptRow attempt,
        CancellationToken cancellationToken)
    {
        if (attempt.Outcome == AttemptOutcomeRecorded && attempt.RefusalJson is null)
        {
            var commitment = await FindCommitmentAsync(attempt.ContractId, cancellationToken)
                ?? throw new InvalidOperationException("Kayıtlı deneme kaydının bağlantısı bulunamadı.");
            return new SalesContractCommitmentReplay(commitment, null, attempt.CorrelationId);
        }

        var refusal = attempt.RefusalJson is null ? null : JsonSerializer.Deserialize<SalesDraftTerminalRefusal>(attempt.RefusalJson, Json);
        if (attempt.Outcome != AttemptOutcomeRefused || refusal is null || refusal.Status is < 400 or > 599
            || string.IsNullOrWhiteSpace(refusal.Code) || refusal.Errors is null)
        {
            throw new InvalidOperationException("Bağlantı deneme kaydı okunamadı.");
        }

        return new SalesContractCommitmentReplay(null, refusal, attempt.CorrelationId);
    }

    private async Task<SalesContractCommitmentStoreResult> ReplayCommitmentAttemptAsync(ContractCommitmentAttemptRow attempt,
        string actorId, string requestHash, CancellationToken cancellationToken)
    {
        RequireSameCommitmentRequest(attempt, actorId, requestHash);
        var replay = await ReadCommitmentReplayAsync(attempt, cancellationToken);
        if (replay.Commitment is null)
        {
            throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.");
        }

        return new SalesContractCommitmentStoreResult(replay.Commitment, SalesDraftWriteOutcome.Replayed, attempt.CorrelationId);
    }

    private void EnqueueCommitmentAudit(SalesDraftWriteEnvelope envelope, Guid companyId, SalesDraftStateAudit audit,
        SalesContractCommitment item, long? versionBefore, string before, IReadOnlyList<SalesContractAllocationRevision> appended) =>
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            audit.EventType,
            CommitmentEntityType,
            item.ContractId.ToString("D"),
            audit.Operation,
            EntityVersionBefore: versionBefore,
            EntityVersionAfter: item.Version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            before,
            CommitmentAuditState(item, appended),
            audit.Reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.IdempotencyKey));

    /// <summary>The ledger and (after a change) exactly the revisions this save appended; quantities as invariant text.</summary>
    private static string CommitmentAuditState(SalesContractCommitment item,
        IReadOnlyList<SalesContractAllocationRevision>? appended = null) => JsonSerializer.Serialize(new
    {
        item.ContractId,
        item.UnitId,
        committed = SalesContractCommitmentJson.Text(item.CommittedQuantity),
        allocated = SalesContractCommitmentJson.Text(item.AllocatedQuantity),
        remaining = SalesContractCommitmentJson.Text(item.Remaining),
        version = item.Version,
        appended = (appended ?? []).Select(revision => new
        {
            revision.AllocationId,
            revision.Revision,
            revision.OrderId,
            revision.OrderLineId,
            revision.ProductId,
            quantity = SalesContractCommitmentJson.Text(revision.Quantity),
            delta = SalesContractCommitmentJson.Text(revision.Delta),
            change = revision.Change.ToString(),
            revision.Reason,
            revision.CoveredByOrderRevision,
            revision.CoveredByApprover,
        }),
    }, Json);
}
