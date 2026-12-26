using System.Text.Json;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

public sealed partial class SalesStore
{
    /// <summary>
    /// SAT-D538: the conversion of an approved credit order to cash, one save — the user closure's key rules and shape. The header
    /// is tracked; <paramref name="beforeWrite"/> (the caller's fences, the domain's preconditions and the Logistics vehicle
    /// reading) runs on the draft as read; the domain decides (version, state, reason) and returns the facts. The conversion row
    /// is APPENDED beside the header's version, the attempt record and the audit event — or nothing at all. No line, revision,
    /// schedule, lifecycle or approval column changes (checked); no stock or money event and no other module's record is written.
    /// A second conversion of the same order loses on the table's key (one per order) and is a concurrent change.
    /// </summary>
    public async Task<SalesDraftStateResult?> ConvertDraftToCashAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, CashConversionFacts> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default,
        Func<System.Data.Common.DbConnection, System.Data.Common.DbTransaction, SalesOrderDraft, CancellationToken, Task>? lockLines = null)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(mutate);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(beforeWrite);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireCommand(commandName);
        if (commandName != SalesDraftCommands.ConvertToCashV1)
        {
            throw new ArgumentException("Yalnız peşine çevirme komutu siparişi bu yoldan peşine çevirir.", nameof(commandName));
        }

        if (string.IsNullOrWhiteSpace(audit.EventType) || string.IsNullOrWhiteSpace(audit.Operation) || string.IsNullOrWhiteSpace(audit.Reason))
        {
            throw new ArgumentException("Peşine çevirme komutunun audit olayı tür, işlem ve gerekçe ister.", nameof(audit));
        }

        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await dbContext.DraftAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (attempt is not null)
        {
            if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal)
                || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
            {
                throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                    "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
            }

            if (attempt.Outcome != AttemptOutcomeRecorded || attempt.DraftId is not { } recordedId)
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.");
            }

            var stored = await FindDraftAsync(recordedId, cancellationToken)
                ?? throw new InvalidOperationException("Kayıtlı deneme kaydının taslağı bulunamadı.");
            return new SalesDraftStateResult(stored, SalesDraftWriteOutcome.Replayed, attempt.CorrelationId);
        }

        if (draftId == Guid.Empty)
        {
            return null;
        }

        // inceleme: one transaction from the line locks to the commit; the vehicle reading happens under the locks.
        await using var transaction = lockLines is null ? null : await BeginCancellationTransactionAsync(cancellationToken);
        var row = await dbContext.Drafts.SingleOrDefaultAsync(candidate => candidate.Id == draftId, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var draft = (await RestoreAsync([row], cancellationToken)).Single();
        if (transaction is not null)
        {
            await lockLines!(dbContext.Database.GetDbConnection(), transaction.GetDbTransaction(), draft, cancellationToken);
        }

        await beforeWrite(draft, cancellationToken);

        var before = new { state = draft.State.ToString(), approvalState = draft.ApprovalState.ToString(), revision = draft.Revision, version = draft.Version };
        var versionBefore = draft.Version;
        var revisionBefore = draft.Revision;
        var stateBefore = draft.State;
        var approvalBefore = (draft.ApprovalState, draft.Approval);
        var linesBefore = draft.Lines.Select(line => (line.Id, line.QuantityText, line.Commercial)).ToArray();
        var now = timeProvider.GetUtcNow();
        var facts = mutate(draft, now);
        if (draft.Version != versionBefore + 1 || draft.Id != row.Id || draft.CompanyId != companyId
            || draft.Revision != revisionBefore || draft.State != stateBefore || (draft.ApprovalState, draft.Approval) != approvalBefore
            // SAT-D550: an approved order converts its current revision; a rejected change converts the last approved one.
            || facts is null || draft.CashConversion != facts || facts.Revision != (draft.ApprovalState == InternalApprovalState.Approved
                ? draft.Revision : draft.ArchivedRevisions.Count == 0 ? -1 : draft.ArchivedRevisions[^1].Revision)
            || !linesBefore.SequenceEqual(draft.Lines.Select(line => (line.Id, line.QuantityText, line.Commercial))))
        {
            throw new InvalidOperationException("Peşine çevirme tam olarak bir sürüm ilerletir; revizyonu, yaşam döngüsünü, onay eksenini ve satırları değiştirmez.");
        }

        dbContext.DraftCashConversions.Add(new DraftCashConversionRow
        {
            CompanyId = companyId,
            DraftId = draft.Id,
            Revision = facts.Revision,
            ConvertedBy = facts.ConvertedBy,
            ConvertedAtUtc = facts.ConvertedAtUtc,
            Reason = facts.Reason,
            DraftVersion = draft.Version,
            CorrelationId = envelope.CorrelationId.Trim(),
        });
        row.Version = draft.Version;
        row.UpdatedAtUtc = draft.UpdatedAtUtc;
        dbContext.DraftAttempts.Add(new DraftAttemptRow
        {
            CompanyId = companyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = actorId,
            Outcome = AttemptOutcomeRecorded,
            DraftId = draft.Id,
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = now,
        });
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            audit.EventType,
            DraftEntityType,
            draft.Id.ToString("D"),
            audit.Operation,
            EntityVersionBefore: versionBefore,
            EntityVersionAfter: draft.Version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            JsonSerializer.Serialize(before, Json),
            JsonSerializer.Serialize(new
            {
                state = draft.State.ToString(),
                approvalState = draft.ApprovalState.ToString(),
                revision = draft.Revision,
                version = draft.Version,
                cashConversion = new { facts.ConvertedBy, facts.ConvertedAtUtc, facts.Reason },
            }, Json),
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
        await SaveAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return new SalesDraftStateResult(draft, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }
}
