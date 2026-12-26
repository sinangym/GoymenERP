using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// Refund cancel/reject slice (S10 tren, THROW 52729): a customer refund request (purpose not SupplierPayment) is cancelled by
/// its preparer (Draft, or Approved with a reason: the bank may already have been instructed) or rejected by another person
/// (Draft, reason required, same separation as approval). Status change only: actor, time, reason, attempt, audit, expected
/// version and idempotency key; a replay answers the original outcome. The FNS-D270 reservation is released in the same save
/// (the refundable measure counts only Draft and Approved requests). Each runs in one transaction under the payment's own
/// application lock, the lock the record takes first: a cancel and a record of the same payment are measured one after the
/// other — exactly one wins. Recorded money is never cancelled (409; the reversal is its path).
/// </summary>
public sealed partial class ManualBankPaymentService : IManualBankPaymentClosureServiceV1
{
    public const string CancelCommand = "finance.manual-bank-payment.cancel";
    public const string RejectCommand = "finance.manual-bank-payment.reject";
    private const int ClosureReasonMaximumLength = 500;

    public Task<ManualBankPaymentCommandResult> CancelAsync(FinanceContext context, CommandMetadata metadata,
        CancelManualBankPaymentRequest request, CancellationToken cancellationToken) =>
        CloseAsync(context, metadata, request.PaymentId, request.ExpectedVersion, request.Reason, request, cancel: true,
            cancellationToken);

    public Task<ManualBankPaymentCommandResult> RejectAsync(FinanceContext context, CommandMetadata metadata,
        RejectManualBankPaymentRequest request, CancellationToken cancellationToken) =>
        CloseAsync(context, metadata, request.PaymentId, request.ExpectedVersion, request.Reason, request, cancel: false,
            cancellationToken);

    private async Task<ManualBankPaymentCommandResult> CloseAsync<TRequest>(FinanceContext context, CommandMetadata metadata,
        Guid paymentId, string expectedVersion, string? reason, TRequest request, bool cancel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var action = cancel ? FinanceAction.SaveManualBankPaymentDraft : FinanceAction.ApproveManualBankPayment;
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        if (await FenceAsync(context, action, paymentId, cancellationToken) is { } denied) return denied;
        return await FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            () => CloseCoreAsync(context, metadata, paymentId, expectedVersion, reason, request, cancel, action, cancellationToken),
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable,
                Issue("paymentId", FinanceCustomerRefundCashUseGuard.UnavailableCode))),
            auditOwner, cancellationToken, result => result.Outcome == CommandOutcome.Succeeded);
    }

    private async Task<ManualBankPaymentCommandResult> CloseCoreAsync<TRequest>(FinanceContext context, CommandMetadata metadata,
        Guid paymentId, string expectedVersion, string? reason, TRequest request, bool cancel, FinanceAction action,
        CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, action, paymentId, cancellationToken) is { } denied) return denied;
        if (!ValidMetadata(context, metadata))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("idempotencyKey", "idempotency_key_invalid"));
        var command = cancel ? CancelCommand : RejectCommand;
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payloadHash = Hash(request);
        if (await PriorAsync(context, command, action, keyHash, payloadHash, cancellationToken) is { } prior) return prior;
        if (paymentId == Guid.Empty || string.IsNullOrWhiteSpace(expectedVersion))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "payment_identity_invalid"));
        var trimmed = reason?.Trim();
        if (reason is not null && (trimmed!.Length == 0 || trimmed.Length > ClosureReasonMaximumLength || trimmed != reason))
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("reason", ManualBankPaymentClosureProblemCodesV1.ReasonRequired));
        // The payment's own lock first (the record takes it first too), then the row.
        if (!await FinanceCustomerRefundCashUseGuard.LockPaymentAsync(dbContext, context.CompanyId, paymentId, cancellationToken))
            return Refused(context, CommandOutcome.Unavailable,
                Issue("paymentId", FinanceCustomerRefundCashUseGuard.UnavailableCode));
        var row = await dbContext.ManualBankPayments.SingleOrDefaultAsync(candidate => candidate.Id == paymentId, cancellationToken);
        if (await FenceAsync(context, action, paymentId, cancellationToken) is { } afterRead) return afterRead;
        if (row is null)
            return await TerminalAsync(context, command, action, keyHash, payloadHash, null,
                Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "payment_not_found")), cancellationToken);
        if (VersionText(row.Version) != expectedVersion)
            return await TerminalAsync(context, command, action, keyHash, payloadHash, row.Id,
                Refused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", "version_conflict")), cancellationToken);
        if (row.Purpose == (int)ManualBankPaymentPurpose.SupplierPayment)
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("paymentId", ManualBankPaymentClosureProblemCodesV1.NotRefund));
        if (cancel)
        {
            if (row.Status is not (ManualBankPaymentStatuses.Draft or ManualBankPaymentStatuses.Approved))
                return await TerminalAsync(context, command, action, keyHash, payloadHash, row.Id,
                    Refused(context, CommandOutcome.VersionConflict, Issue("status", row.Status == ManualBankPaymentStatuses.Recorded
                        ? ManualBankPaymentClosureProblemCodesV1.NotCancellable : ManualBankPaymentClosureProblemCodesV1.Closed)),
                    cancellationToken);
            if (!string.Equals(row.PreparedBy, context.ActorId, StringComparison.Ordinal))
                return Refused(context, CommandOutcome.ValidationFailed,
                    Issue("paymentId", ManualBankPaymentClosureProblemCodesV1.NotPreparer));
            if (row.Status == ManualBankPaymentStatuses.Approved && trimmed is null)
                return Refused(context, CommandOutcome.ValidationFailed,
                    Issue("reason", ManualBankPaymentClosureProblemCodesV1.ReasonRequired));
        }
        else
        {
            if (trimmed is null)
                return Refused(context, CommandOutcome.ValidationFailed,
                    Issue("reason", ManualBankPaymentClosureProblemCodesV1.ReasonRequired));
            if (row.Status != ManualBankPaymentStatuses.Draft)
                return await TerminalAsync(context, command, action, keyHash, payloadHash, row.Id,
                    Refused(context, CommandOutcome.VersionConflict, Issue("status", row.Status == ManualBankPaymentStatuses.Recorded
                        || row.Status == ManualBankPaymentStatuses.Approved
                        ? ManualBankPaymentClosureProblemCodesV1.NotRejectable : ManualBankPaymentClosureProblemCodesV1.Closed)),
                    cancellationToken);
            // The same separation as the approval (FNS-D118): the preparer and every reviser of the draft cannot reject it.
            var reviser = await RevisedByAsync(row.Id, context.ActorId, cancellationToken);
            if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterRevisers) return afterRevisers;
            if (reviser || string.Equals(row.PreparedBy, context.ActorId, StringComparison.Ordinal))
                return Refused(context, CommandOutcome.ValidationFailed,
                    Issue("paymentId", ManualBankPaymentClosureProblemCodesV1.RejecterIsPreparer));
        }

        var before = AuditJson(row);
        var versionBefore = row.Version;
        var now = timeProvider.GetUtcNow();
        row.Status = cancel ? ManualBankPaymentStatuses.Cancelled : ManualBankPaymentStatuses.Rejected;
        row.ClosedBy = context.ActorId;
        row.ClosedAtUtc = now;
        row.ClosedReason = trimmed;
        row.Version = checked(row.Version + 1);
        var result = Succeeded(context, row);
        AddCommand(context, command, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, row, cancel ? envelopes.Draft : envelopes.Approve,
            cancel ? "finance.manual-bank-payment.cancelled.v1" : "finance.manual-bank-payment.rejected.v1",
            cancel ? "Cancel" : "Reject", versionBefore, before);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } beforeSave) return beforeSave;
        return await SaveAsync(context, command, action, keyHash, payloadHash, cancellationToken) ?? result;
    }
}
