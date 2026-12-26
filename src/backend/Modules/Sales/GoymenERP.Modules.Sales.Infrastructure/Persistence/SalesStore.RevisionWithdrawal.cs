using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// C9: the revision withdrawal half of the Sales store — the line revision core's key rules and fences, one
/// save: the header's approval axis (back to Approved with the archived approval facts; the revision counter does NOT move), the
/// restored line quantity / commercial / tax columns (exactly the columns a quantity or commercial revision already moves, so the
/// write guard and the SQL checks admit them; no schema change), the attempt and the audit event whose before-state carries the
/// withdrawn pending values (the trail). The header version is the token: a racing approval and withdrawal of the same version
/// never both commit.
/// </summary>
public sealed partial class SalesStore
{
    public async Task<SalesDraftStateResult?> WithdrawPendingRevisionAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, RevisionWithdrawalFacts> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default)
    {
        const string commandName = SalesDraftCommands.WithdrawRevisionV1;
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(mutate);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(beforeWrite);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        if (ownedCustomerReturnDecision is not null || contractDiscountDecisionReadFence is not null)
            throw new InvalidOperationException("Selected return decision or contract read cannot dispatch a foreign draft mutation.");
        if (string.IsNullOrWhiteSpace(audit.EventType) || string.IsNullOrWhiteSpace(audit.Operation) || string.IsNullOrWhiteSpace(audit.Reason))
        {
            throw new ArgumentException("Revizyon geri çekmenin audit olayı tür, işlem ve gerekçe ister.", nameof(audit));
        }

        await RevisionWithdrawalFencesAsync(cancellationToken);
        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await dbContext.DraftAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        await RevisionWithdrawalFencesAsync(cancellationToken);
        if (attempt is not null)
        {
            // ADR-011 §3/§4: the same content of the same actor answers the stored record; a repeat has no second effect.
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

        var row = await dbContext.Drafts.SingleOrDefaultAsync(candidate => candidate.Id == draftId, cancellationToken);
        await RevisionWithdrawalFencesAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var lineRows = await dbContext.DraftLines.Where(line => line.DraftId == draftId).OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
        await RevisionWithdrawalFencesAsync(cancellationToken);
        var draft = (await RestoreAsync([row], cancellationToken)).Single();
        await beforeWrite(draft, cancellationToken);
        await RevisionWithdrawalFencesAsync(cancellationToken);
        var versionBefore = draft.Version;
        var revisionBefore = draft.Revision;
        // R10 (1): the header row's approval columns are overwritten by the restored approval; the pending revision's own approval
        // facts (a submission, a REJECTION with its decider and reason) are kept in the audit trail here, beside the rejection's own
        // audit event, so the first rejection and its approver are never lost.
        var stateBefore = draft.ApprovalState;
        var approvalBefore = draft.Approval;
        var allBefore = draft.AllLines.Select(line => (line.Id, line.IsRemoved)).ToArray();
        var now = timeProvider.GetUtcNow();
        var facts = mutate(draft, now);
        if (draft.Version != versionBefore + 1 || draft.Id != row.Id || draft.CompanyId != companyId
            || draft.Revision != revisionBefore || draft.ApprovalState != InternalApprovalState.Approved
            || !draft.AllLines.Select(line => (line.Id, line.IsRemoved)).SequenceEqual(allBefore)
            || !string.Equals(facts.WithdrawnBy, actorId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Revizyon geri çekme tam olarak bir sürüm ilerletir, revizyon sayacını ve satır kümesini değiştirmez, aktörün adına yapılır.");
        }

        row.ApprovalState = (int)draft.ApprovalState;
        row.SubmittedBy = draft.Approval.SubmittedBy;
        row.SubmittedAtUtc = draft.Approval.SubmittedAtUtc;
        row.DecidedBy = draft.Approval.DecidedBy;
        row.DecidedAtUtc = draft.Approval.DecidedAtUtc;
        row.RejectionReason = draft.Approval.RejectionReason;
        row.Version = draft.Version;
        row.UpdatedAtUtc = draft.UpdatedAtUtc;
        foreach (var lineRow in lineRows)
        {
            var line = draft.AllLines.Single(candidate => candidate.LineNo == lineRow.LineNo);
            if (line.IsRemoved)
            {
                continue;
            }

            // Assigned only when the value moved, so an unchanged line stays unmodified (the write guard sees nothing of it).
            if (lineRow.Quantity != line.Quantity.Value || !string.Equals(lineRow.QuantityText, line.QuantityText, StringComparison.Ordinal))
            {
                lineRow.Quantity = line.Quantity.Value;
                lineRow.QuantityText = line.QuantityText;
            }

            var pricing = SalesLinePricingJson.Serialize(line.Commercial);
            if (!string.Equals(lineRow.UnitPrice, line.Commercial.UnitPrice, StringComparison.Ordinal)
                || lineRow.PriceUnitId != line.Commercial.PriceUnitId
                || !string.Equals(lineRow.DiscountPercent, line.Commercial.DiscountPercent, StringComparison.Ordinal)
                || !string.Equals(lineRow.PricingJson, pricing, StringComparison.Ordinal))
            {
                lineRow.UnitPrice = line.Commercial.UnitPrice;
                lineRow.PriceUnitId = line.Commercial.PriceUnitId;
                lineRow.DiscountPercent = line.Commercial.DiscountPercent;
                lineRow.PricingJson = pricing;
            }

            if (!Equals(SalesTaxJson.RestoreLine(lineRow.TaxJson), line.Tax))
            {
                lineRow.TaxJson = SalesTaxJson.SerializeLine(line.Tax);
            }

            // SAT-D556: the approved revision's certificate request comes back.
            if (!string.Equals(lineRow.CertificateRequest, line.CertificateRequest, StringComparison.Ordinal))
            {
                lineRow.CertificateRequest = line.CertificateRequest;
            }
        }

        var before = new
        {
            state = "PendingRevision",
            approvalState = stateBefore.ToString(),
            submittedBy = approvalBefore.SubmittedBy,
            submittedAtUtc = approvalBefore.SubmittedAtUtc,
            decidedBy = approvalBefore.DecidedBy,
            decidedAtUtc = approvalBefore.DecidedAtUtc,
            rejectionReason = approvalBefore.RejectionReason,
            withdrawnRevision = facts.WithdrawnRevision,
            version = versionBefore,
            pendingLines = facts.PendingLines.Select(line => new
            {
                line.LineId,
                line.LineNo,
                quantity = line.QuantityText,
                line.Commercial.UnitPrice,
                line.Commercial.PriceUnitId,
                line.Commercial.DiscountPercent,
                tax = SalesTaxJson.SerializeLine(line.Tax),
            }),
        };
        var after = new
        {
            state = draft.ApprovalState.ToString(),
            restoredFromRevision = facts.RestoredFromRevision,
            revision = draft.Revision,
            version = draft.Version,
            reason = facts.Reason,
            approvedBy = draft.Approval.DecidedBy,
        };
        AddAttemptAndAudit(companyId, keyHash, actorId, commandName, requestHash, envelope, draft, null, now, audit, versionBefore,
            before, after);
        await SaveAsync(cancellationToken);
        return new SalesDraftStateResult(draft, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    /// <summary>The same read/decision fences the line revision core measures between its reads.</summary>
    private async Task RevisionWithdrawalFencesAsync(CancellationToken cancellationToken)
    {
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
    }
}
