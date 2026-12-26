using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D208, FNS-D210, FNS-D213, FNS-D215 (Sinan, 14 December 2026): the decision after a record-first expense payment is
/// recorded. The money already left the bank or cash book at the record (FNS-D11 was checked then); a person other than the
/// recorder, the preparer and every reviser of the draft (FNS-D204, FNS-D118) approves it, or rejects it. Both run under the
/// EXISTING <c>finance.expense-payment.approve</c> permission (FNS-D210: no new name, no grant).
/// <para>
/// A rejection is ONE person's decision that writes, in the same Serializable save, its own
/// <see cref="ExpensePaymentRejectionRow"/> dated the rejection day — the company business day of the server clock at the
/// decision (<see cref="FinanceBusinessDay"/>, FNS-D215), never a date the client sends. FNS-D249 (2a): the amount no longer
/// comes back into the account; it becomes the payee's receivable that day (see <see cref="RejectionReceivableAsync"/>), and a
/// payment saved before FNS-D249 without a payee is not rejected (it waits). Rejections written before FNS-D249 stay reversals
/// (their disposition says so). The recorder and the rejecter are kept separately (row and audit) and cannot be the same
/// person (FNS-D213; also a BIN2 check in the database).
/// </para>
/// <para>
/// Each command has an expected version, an idempotency key (ADR-011, the payment's own command table), the correlation and
/// causation of the context and one audit event; a refusal writes nothing unless it is the key's terminal answer. The
/// authority is fenced after every owner read, right before the save and once more before the Serializable transaction
/// commits (canCommit), so a permission lost during the save rolls the whole decision back.
/// </para>
/// </summary>
public sealed partial class ExpensePaymentService : IExpensePaymentRecordApprovalService
{
    public const string ApproveRecordedCommand = "finance.expense-payment.recorded.approve";
    public const string RejectRecordedCommand = "finance.expense-payment.recorded.reject";
    public const string NotPendingCode = "expense_payment_not_pending";
    public const string DeciderIsRecorderCode = "finance_approver_is_recorder";
    public const string RejectionNotBusinessDayCode = "expense_payment_rejection_not_business_day";
    public const string ReversalBeforePaymentCode = "finance_reversal_before_payment";
    private const int RejectionReasonMaximumLength = 1000;

    public Task<ExpensePaymentCommandResult> ApproveRecordedAsync(FinanceContext context, CommandMetadata metadata,
        ApproveRecordedExpensePaymentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        return InTransactionAsync(context, request.PaymentId,
            () => DecideRecordedAsync(context, metadata, ApproveRecordedCommand, request.PaymentId, request.ExpectedVersion,
                Hash(request), rejectionReason: null, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// FNS-D215: the rejection day is the server's business day at the decision. It enters the idempotency payload, so the same
    /// key retried on a later business day is an idempotency conflict, never a second reversal.
    /// </summary>
    public Task<ExpensePaymentCommandResult> RejectRecordedAsync(FinanceContext context, CommandMetadata metadata,
        RejectRecordedExpensePaymentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        return InTransactionAsync(context, request.PaymentId,
            () => DecideRecordedAsync(context, metadata, RejectRecordedCommand, request.PaymentId, request.ExpectedVersion,
                payloadHash: null, rejectionReason: request.Reason ?? string.Empty, cancellationToken), cancellationToken);
    }

    // The balance guard reads under SERIALIZABLE; the authority is fenced again before the commit (FinanceCashAccountService's
    // and the cash receipt rejection's pattern): a permission lost during the save rolls back the decision, its reversal, its
    // event and its stored Succeeded answer.
    private Task<ExpensePaymentCommandResult> InTransactionAsync(FinanceContext context, Guid paymentId,
        Func<Task<ExpensePaymentCommandResult>> operation, CancellationToken cancellationToken)
    {
        const FinanceAction action = FinanceAction.ApproveExpensePayment;
        return FinanceTreasuryTransaction.ExecuteAsync(dbContext, operation,
            async () => await FenceAsync(context, action, paymentId, cancellationToken)
                ?? Refused(context, CommandOutcome.Unavailable, Issue("paymentId", "expense_payment_unavailable")),
            auditOwner, cancellationToken,
            result => result.Outcome == CommandOutcome.Succeeded,
            canCommit: async result => result.Outcome != CommandOutcome.Succeeded
                || await FenceAsync(context, action, paymentId, cancellationToken) is null);
    }

    private async Task<ExpensePaymentCommandResult> DecideRecordedAsync(FinanceContext context, CommandMetadata metadata,
        string commandName, Guid paymentId, string? expectedVersion, string? payloadHash, string? rejectionReason,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.ApproveExpensePayment;
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        if (await FenceAsync(context, action, paymentId, cancellationToken) is { } denied) return denied;
        if (!ValidMetadata(context, metadata))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("idempotencyKey", "idempotency_key_invalid"));
        if (paymentId == Guid.Empty)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "identity_required"));
        if (!DecisionVersion(expectedVersion, out _))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("expectedVersion", "expected_version_invalid"));
        var rejecting = rejectionReason is not null;
        var reason = rejectionReason?.Trim();
        if (rejecting && (string.IsNullOrEmpty(reason) || reason.Length > RejectionReasonMaximumLength))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("reason", "finance_reason_invalid"));
        var day = default(DateOnly);
        if (rejecting && !FinanceBusinessDay.TryToday(timeProvider, out day))
            return Refused(context, CommandOutcome.Unavailable,
                Issue("occurredOn", FinanceBusinessDay.BusinessDayUnavailable));
        payloadHash ??= Hash(new RejectRecordedPayload(paymentId, expectedVersion!, rejectionReason!, day));

        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        if (await PriorAsync(context, commandName, action, keyHash, payloadHash, cancellationToken) is { } prior) return prior;

        var row = await dbContext.ExpensePayments.SingleOrDefaultAsync(candidate => candidate.Id == paymentId,
            cancellationToken);
        if (await FenceAsync(context, action, paymentId, cancellationToken) is { } afterRow) return afterRow;
        if (row is null)
            return await TerminalAsync(context, commandName, action, keyHash, payloadHash, null,
                Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "payment_not_found")),
                cancellationToken);
        if (VersionText(row.Version) != expectedVersion)
            return await TerminalAsync(context, commandName, action, keyHash, payloadHash, row.Id,
                Refused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", "version_conflict")),
                cancellationToken);
        if (row.Status != ExpensePaymentStatuses.Recorded || row.RecordApproval != ExpensePaymentRecordApprovals.Pending
            || string.IsNullOrWhiteSpace(row.RecordedBy) || row.RecordedAtUtc is null)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", NotPendingCode));
        // FNS-D204 / FNS-D208 / FNS-D213: the decider is never the recorder (ordinal, as the database's BIN2 check) ...
        if (string.Equals(row.RecordedBy, context.ActorId, StringComparison.Ordinal))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("approval", DeciderIsRecorderCode));
        // ... nor the preparer or a reviser of the draft (FNS-D231 for the approval, FNS-D233 for the rejection; FNS-D118: everyone
        // who prepared it is on the preparer's side).
        var revisedByDecider = string.Equals(row.PreparedBy, context.ActorId, StringComparison.Ordinal)
            || await RevisedByAsync(row.Id, context.ActorId, cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterRevisers) return afterRevisers;
        if (revisedByDecider)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("approval", "payment_approval_invalid"));

        // FNS-D249 (2a): a payment saved before FNS-D249 names no payee; its rejection waits (nothing is guessed).
        if (rejecting && row.PayeeKind is null)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("payee", PayeeRequiredCode));

        var now = timeProvider.GetUtcNow();
        var before = AuditJson(row);
        var versionBefore = row.Version;
        ExpensePaymentRejectionRow? stored = null;
        if (!rejecting)
        {
            row.RecordApproval = ExpensePaymentRecordApprovals.Approved;
            row.ApprovedBy = context.ActorId;
            row.ApprovedAtUtc = now;
        }
        else
        {
            var reversal = await RejectionReceivableAsync(context, row, reason!, day, now, cancellationToken);
            if (reversal.Refusal is not null)
            {
                dbContext.ChangeTracker.Clear();
                return reversal.Refusal;
            }

            stored = reversal.Rejection;
            row.RecordApproval = ExpensePaymentRecordApprovals.Rejected;
        }

        // The decided payment keeps its recorded version (the cash transfer approval's rule, #1441): the recorded event, the
        // Accounting journal binding and the counter event all name it, so a decision never moves the version Accounting reads.
        // One decision only: a second one finds the payment no longer pending. Two deciders racing on the same row meet in the
        // SERIALIZABLE transaction (one is the deadlock victim and answers unavailable), never as two decisions; RecordApproval
        // is also a concurrency token, so a decision saved over a payment that is no longer pending matches no row.
        var view = View(row, stored);
        var result = new ExpensePaymentCommandResult(CommandOutcome.Succeeded, view, IsReplay: false, context.CorrelationId, []);
        AddCommand(context, commandName, keyHash, payloadHash, row.Id, result, now);
        var decision = JsonSerializer.Serialize(new
        {
            rule = "record-then-approve",
            preparedBy = row.PreparedBy,
            recordedBy = row.RecordedBy,
            decidedBy = context.ActorId,
            decision = rejecting ? "Rejected" : "Approved",
            receivableOn = stored?.OccurredOn,
            rejectionId = stored?.Id,
            receivableAdvanceId = stored?.ReceivableAdvanceId,
            payee = PayeeOf(row),
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Audit(context, metadata, row, envelopes.Approve,
            rejecting ? "finance.expense-payment.rejected.v1" : "finance.expense-payment.record-approved.v1",
            rejecting ? "Reject" : "Approve", versionBefore, before, decision);
        // FNS-D224: the accounting event was published at the record; an approval publishes nothing new. FNS-D249: a rejection
        // publishes, in this same save, the payee's receivable (never the earlier reversal counter event).
        if (rejecting)
            FinanceFinancialMovementOutboxV1.ExpenseRejectedToReceivable(dbContext, context, view, stored!.ReceivableAdvanceId);

        // The last fence that can still prevent the write.
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } beforeSave)
        {
            dbContext.ChangeTracker.Clear();
            return beforeSave;
        }

        return await SaveAsync(context, commandName, action, keyHash, payloadHash, cancellationToken) ?? result;
    }

    /// <summary>
    /// FNS-D249 (2a), on FNS-D213/D215's day rule: the rejection is dated the company business day of the decision and books no
    /// reversal — the recorded outflow stays and the exact amount becomes the payee's receivable that day (an employee: a
    /// receivable row of the advance ledger; a party: the party ledger reads this rejection). Refused (nothing written) when
    /// that day changed since the request was read, when it is before the payment's own date, when it is not in an open period,
    /// when an employee payee cannot be read now, or when the payment has no document number to carry.
    /// <para>No money moves, so no treasury balance is asked (FNS-D11 is not touched by a receivable).</para>
    /// </summary>
    private async Task<(ExpensePaymentRejectionRow? Rejection, ExpensePaymentCommandResult? Refusal)> RejectionReceivableAsync(
        FinanceContext context, ExpensePaymentRow row, string reason, DateOnly day, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        const FinanceAction action = FinanceAction.ApproveExpensePayment;
        if (!FinanceBusinessDay.TryDateOf(now, out var today))
            return (null, Refused(context, CommandOutcome.Unavailable,
                Issue("occurredOn", FinanceBusinessDay.BusinessDayUnavailable)));
        if (today != day)
            return (null, Refused(context, CommandOutcome.ValidationFailed, Issue("occurredOn", RejectionNotBusinessDayCode)));
        if (today < row.OccurredOn)
            return (null, Refused(context, CommandOutcome.ValidationFailed, Issue("occurredOn", ReversalBeforePaymentCode)));

        var period = await periodRule.CheckAsync(context, today, null, now, cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterPeriod) return (null, afterPeriod);
        if (period.Outcome != RecordPeriodOutcome.Open)
            return (null, Refused(context, period.Outcome == RecordPeriodOutcome.Unavailable
                    ? CommandOutcome.Unavailable : CommandOutcome.ValidationFailed,
                Issue("occurredOn", period.Code ?? (period.Outcome == RecordPeriodOutcome.Unavailable
                    ? RecordPeriodAnswer.RuleUnavailableCode : RecordPeriodAnswer.PeriodNotOpenCode))));

        Guid? receivableAdvanceId = null;
        if (row.PayeeKind == ExpensePaymentPayeeKinds.Employee)
        {
            if (payeeEmployees is null || row.PayeeEmployeeId is not { } employeeId
                || string.IsNullOrWhiteSpace(row.DocumentNumber) || string.IsNullOrWhiteSpace(row.DocumentNumberFormatVersion))
                return (null, Refused(context, CommandOutcome.Unavailable, Issue("payee", PayeeUnavailableCode)));
            FinanceExpenseClaimEmployeeAnswerV1 employee;
            try { employee = await payeeEmployees.GetAsync(context.CompanyId, employeeId, cancellationToken); }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                employee = new FinanceExpenseClaimEmployeeAnswerV1(FinanceExpenseClaimEmployeeOutcomeV1.Unavailable, null);
            }

            if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterEmployee) return (null, afterEmployee);
            // An employee who left keeps owing the amount: a found or inactive employee carries the receivable.
            if (employee.Outcome is not (FinanceExpenseClaimEmployeeOutcomeV1.Found or FinanceExpenseClaimEmployeeOutcomeV1.Inactive)
                || employee.Employee is not { } known || known.Id != employeeId)
                return (null, Refused(context, CommandOutcome.Unavailable, Issue("payee", PayeeUnavailableCode)));
            receivableAdvanceId = FinanceEmployeeReceivables.Open(dbContext, context, FinanceEmployeeReceivableSources.ExpensePayment,
                row.Id, employeeId, known.UserId, row.CurrencyId, row.AmountText, today, now, row.SourceKind, row.TreasuryAccountId,
                row.DocumentNumber, row.DocumentNumberFormatVersion).Id;
        }
        else if (row.PayeeKind != ExpensePaymentPayeeKinds.Party || row.PayeePartyId is null || row.PayeePartyAccountId is null)
        {
            return (null, Refused(context, CommandOutcome.ValidationFailed, Issue("payee", PayeeInvalidCode)));
        }

        var rejection = new ExpensePaymentRejectionRow
        {
            Id = Guid.NewGuid(),
            CompanyId = context.CompanyId,
            PaymentId = row.Id,
            SourceKind = row.SourceKind,
            TreasuryAccountId = row.TreasuryAccountId,
            CurrencyId = row.CurrencyId,
            AmountText = row.AmountText,
            OccurredOn = today,
            Reason = reason,
            RecordedBy = row.RecordedBy!,
            RejectedBy = context.ActorId,
            RejectedAtUtc = now,
            CorrelationId = context.CorrelationId,
            Disposition = ExpensePaymentRejectionDispositions.Receivable,
            ReceivableAdvanceId = receivableAdvanceId,
        };
        dbContext.ExpensePaymentRejections.Add(rejection);
        return (rejection, null);
    }

    /// <summary>The rejection's idempotency payload: the request and the server's rejection day (FNS-D215).</summary>
    private sealed record RejectRecordedPayload(Guid PaymentId, string ExpectedVersion, string Reason, DateOnly OccurredOn);
}
