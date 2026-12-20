using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// SINAN-CEVAP Issue #1189 7884498226 (option A), as superseded by the direct decisions R16-R18 (2, 10, 13): "Kontrol ettim ve
/// onaya gönder". The payment's preparer, still holding the draft save permission, sends it, at its expected version, to the
/// approval list (Onaylarım shows only submitted drafts). No money effect; the submitter is on
/// the preparer side (FNS-D118 as updated) and cannot approve. Editing a submitted draft returns it to draft. Existing drafts
/// are not marked retroactively: they are sent with this command like any other draft. The durable submission event for the
/// receipt print (B lane) is not written here; its outbox is not on the train.
/// </summary>
public sealed partial class ManualBankPaymentService
{
    /// <summary>Only the preparer sends a payment for approval (SINAN-CEVAP R18 decision 13).</summary>
    public const string SubmitterNotPreparerCode = "payment_submitter_not_preparer";

    public async Task<ManualBankPaymentCommandResult> SubmitAsync(
        FinanceContext context,
        CommandMetadata metadata,
        SubmitManualBankPaymentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        if (await FenceAsync(context, FinanceAction.SaveManualBankPaymentDraft, request.PaymentId, cancellationToken)
            is { } denied) return denied;
        if (!ValidMetadata(context, metadata))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("idempotencyKey", "idempotency_key_invalid"));
        if (request.PaymentId == Guid.Empty || !ManualBankPaymentValidator.IsOpaqueVersion(request.ExpectedVersion))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("request", "request_invalid"));

        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payloadHash = Hash(request);
        if (await PriorAsync(context, SubmitCommand, FinanceAction.SaveManualBankPaymentDraft, keyHash, payloadHash,
                cancellationToken) is { } prior) return prior;
        var row = await dbContext.ManualBankPayments.SingleOrDefaultAsync(candidate => candidate.Id == request.PaymentId,
            cancellationToken);
        if (await FenceAsync(context, FinanceAction.SaveManualBankPaymentDraft, request.PaymentId, cancellationToken)
            is { } afterRead) return afterRead;
        if (row is null)
            return await TerminalAsync(context, SubmitCommand, FinanceAction.SaveManualBankPaymentDraft, keyHash,
                payloadHash, null, Refused(context, CommandOutcome.ValidationFailed,
                    Issue("paymentId", "payment_not_found")), cancellationToken);
        if (VersionText(row.Version) != request.ExpectedVersion)
            return await TerminalAsync(context, SubmitCommand, FinanceAction.SaveManualBankPaymentDraft, keyHash,
                payloadHash, row.Id, Refused(context, CommandOutcome.VersionConflict,
                    Issue("expectedVersion", "version_conflict")), cancellationToken);
        if (row.Status != ManualBankPaymentStatuses.Draft)
            return await TerminalAsync(context, SubmitCommand, FinanceAction.SaveManualBankPaymentDraft, keyHash,
                payloadHash, row.Id, Refused(context, CommandOutcome.ValidationFailed,
                    Issue("paymentId", "payment_not_draft")), cancellationToken);
        // SINAN-CEVAP R18 (decision 13; R8 / ADR-PRT-002 for the bank): only the payment's first preparer sends it, bank
        // and cash alike. Another holder of the draft save permission, a reviser included, cannot; nothing changes.
        if (!string.Equals(row.PreparedBy, context.ActorId, StringComparison.Ordinal))
            return await TerminalAsync(context, SubmitCommand, FinanceAction.SaveManualBankPaymentDraft, keyHash,
                payloadHash, row.Id, Refused(context, CommandOutcome.ValidationFailed,
                    Issue("paymentId", SubmitterNotPreparerCode)), cancellationToken);

        var before = AuditJson(row);
        var versionBefore = row.Version;
        var now = timeProvider.GetUtcNow();
        row.Status = ManualBankPaymentStatuses.Submitted;
        row.SubmittedBy = context.ActorId;
        row.SubmittedAtUtc = now;
        row.Version = checked(row.Version + 1);
        var result = Succeeded(context, row);
        AddCommand(context, SubmitCommand, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, row, envelopes.Draft, "finance.manual-bank-payment.submitted.v1", "Submit",
            versionBefore, before);
        if (await FenceAsync(context, FinanceAction.SaveManualBankPaymentDraft, row.Id, cancellationToken)
            is { } beforeSave) return beforeSave;
        return await SaveAsync(context, SubmitCommand, FinanceAction.SaveManualBankPaymentDraft, keyHash, payloadHash,
            cancellationToken) ?? result;
    }
}
