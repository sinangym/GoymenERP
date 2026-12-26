using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// E-35 (FNS-D207, FNS-D210, FNS-D211, FNS-D212): the decision after a cash receipt is recorded. The money is already in the
/// cash book; another person (never the recorder) approves it, or rejects it. A rejection is ONE person's decision that writes,
/// in the same Serializable save, its own reversal: an immutable counter-source and counter-event in the cash book, checked
/// with the fail-closed balance guard on the cash kind (FNS-D11), plus the <see cref="ReceiptRejectionRow"/> that links the
/// receipt to that reversal. A distributed receipt is refused until its distribution is released (FNS-D212, the reversal's
/// existing gate). FNS-D214: the reversal is booked on the rejection's own day — the company business day of the server clock
/// at the decision (<see cref="FinanceBusinessDay"/>), never a date the client chooses; past days' cash balances and reports do
/// not change, and FNS-D11 is checked on the cash balance of that day. Both commands run under
/// <c>finance.manual-receipt.approve</c>, with an expected version, an idempotency key (ADR-011) and an audit event; a refusal
/// writes nothing unless it is the key's terminal answer, and the authority is fenced again right before the save and, for
/// the rejection, again before its Serializable transaction commits.
/// </summary>
public sealed partial class ReceiptDraftService
{
    public const string ApproveCashCommand = "finance.manual-receipt.cash.approve";
    public const string RejectCashCommand = "finance.manual-receipt.cash.reject";
    public const string CashApprovalPendingCode = "cash_receipt_approval_pending";
    public const string CashNotPendingCode = "cash_receipt_not_pending";
    public const string DeciderIsRecorderCode = "finance_approver_is_recorder";
    public const string RejectionNotBusinessDayCode = "cash_receipt_rejection_not_business_day";
    private const int RejectionReasonMaximumLength = 1000;

    public Task<CommandResult> ApproveAsync(FinanceContext context, CommandMetadata metadata, ApproveCashReceiptRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        return DecideAsync(context, metadata, ApproveCashCommand, request.SourceId, request.ExpectedVersion,
            Hash(request), rejection: null, cancellationToken);
    }

    public Task<CommandResult> RejectAsync(FinanceContext context, CommandMetadata metadata, RejectCashReceiptRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        // The balance guard reads under SERIALIZABLE: the rejection takes money out of the cash book. The authority is fenced
        // once more before the commit (canCommit), so a permission lost during the save rolls the whole decision back: no
        // reversal, no money event and no stored Succeeded answer (FinanceCashAccountService's pattern).
        const FinanceAction action = FinanceAction.ApproveRecordedReceipt;
        return FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            () => DecideAsync(context, metadata, RejectCashCommand, request.SourceId, request.ExpectedVersion, Hash(request),
                request, cancellationToken),
            async () => await FenceAsync(context, action, request.SourceId, cancellationToken)
                ?? Refused(context, CommandOutcome.Unavailable),
            auditOwner, cancellationToken,
            result => result.Outcome == CommandOutcome.Succeeded,
            canCommit: async result => result.Outcome != CommandOutcome.Succeeded
                || await FenceAsync(context, action, request.SourceId, cancellationToken) is null);
    }

    /// <summary>
    /// FNS-D214 (Sinan, 15 December 2026): a rejection decided in Onaylarım books its reversal on the rejection day — today's
    /// company business day (Europe/Istanbul, <see cref="FinanceBusinessDay"/>) at the decision. When the zone cannot be
    /// resolved nothing is guessed: unavailable, nothing written. The date then enters the ordinary rejection (its payload hash
    /// included), so a retry with the same key on a later business day is an idempotency conflict, never a second reversal.
    /// </summary>
    public Task<CommandResult> RejectOnDecisionDayAsync(FinanceContext context, CommandMetadata metadata,
        RejectCashReceiptOnDecisionDayRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        if (!FinanceBusinessDay.TryToday(timeProvider, out var today))
            return Task.FromResult(Refused(context, CommandOutcome.Unavailable,
                Issue("occurredOn", FinanceBusinessDay.BusinessDayUnavailable)));
        return RejectAsync(context, metadata,
            new RejectCashReceiptRequest(request.SourceId, request.ExpectedVersion, today, request.Reason), cancellationToken);
    }

    private async Task<CommandResult> DecideAsync(FinanceContext context, CommandMetadata metadata, string commandName,
        Guid sourceId, string expectedVersion, string payloadHash, RejectCashReceiptRequest? rejection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.ApproveRecordedReceipt;
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        if (await FenceAsync(context, action, sourceId, cancellationToken) is { } denied) return denied;
        var key = metadata.IdempotencyKey;
        if (!IsCanonical(key) || key.Length > IdentityMaximumLength)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("idempotencyKey", "idempotency_key_invalid"));
        if (context.ActorId.Length > IdentityMaximumLength || context.CorrelationId.Length > IdentityMaximumLength)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("context", "finance_value_does_not_fit"));
        if (sourceId == Guid.Empty)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("sourceId", "identity_required"));
        if (rejection is not null && (string.IsNullOrWhiteSpace(rejection.Reason)
            || rejection.Reason.Trim().Length > RejectionReasonMaximumLength))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("reason", "finance_reason_invalid"));

        var keyHash = FinanceCommandKeys.Hash(key);
        if (await PriorAsync(context, commandName, action, keyHash, payloadHash, cancellationToken) is { } prior) return prior;

        var row = await dbContext.ReceiptDrafts.SingleOrDefaultAsync(candidate => candidate.Id == sourceId, cancellationToken);
        if (await FenceAsync(context, action, sourceId, cancellationToken) is { } afterRow) return afterRow;
        if (row is null)
            return await TerminalAsync(context, commandName, action, keyHash, payloadHash, draftId: null,
                Refused(context, CommandOutcome.ValidationFailed, Issue("sourceId", "finance_source_not_found")),
                cancellationToken);
        if (!string.Equals(VersionText(row.Version), expectedVersion, StringComparison.Ordinal))
            return await TerminalAsync(context, commandName, action, keyHash, payloadHash, row.Id,
                Refused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", "version_conflict")),
                cancellationToken);
        if (row.TreasuryKind != TreasuryKinds.Cash || row.Stage != ReceiptStages.Recorded
            || row.ApprovalStatus != ReceiptApprovalStatuses.Pending || string.IsNullOrWhiteSpace(row.RecordedBy))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("sourceId", CashNotPendingCode));
        // FNS-D204 / FNS-D207: the decider is never the recorder (ordinal, as the database's BIN2 check).
        if (string.Equals(row.RecordedBy, context.ActorId, StringComparison.Ordinal))
            return Refused(context, CommandOutcome.Denied, Issue("approval", DeciderIsRecorderCode));

        var now = timeProvider.GetUtcNow();
        var before = DraftAudit(row);
        var versionBefore = row.Version;
        Guid? reversalSourceId = null;
        ReceiptRejectionRow? stored = null;
        if (rejection is null)
        {
            row.ApprovalStatus = ReceiptApprovalStatuses.Approved;
            row.ApprovedBy = context.ActorId;
            row.ApprovedAtUtc = now;
        }
        else
        {
            var reversal = await RejectionReversalAsync(context, row, rejection, now, cancellationToken);
            if (reversal.Refusal is not null) return reversal.Refusal;
            stored = reversal.Rejection;
            reversalSourceId = stored!.ReversalSourceId;
            row.ApprovalStatus = ReceiptApprovalStatuses.Rejected;
        }

        row.Version = checked(row.Version + 1);
        var amountDecision = await permissions.CheckAsync(context, FinanceAction.ReadAmount, row.Id, cancellationToken);
        var result = new CommandResult(CommandOutcome.Succeeded,
            Detail(row, AmountDisclosure.Visible, reversalSourceId, rejection: stored), IsReplay: false,
            context.CorrelationId, []);
        dbContext.Commands.Add(new FinanceCommandRow
        {
            CompanyId = context.CompanyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            ActorId = context.ActorId,
            PayloadHash = payloadHash,
            DraftId = row.Id,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            RecordedAtUtc = now,
        });
        var decision = JsonSerializer.Serialize(new
        {
            rule = "record-then-approve",
            recordedBy = row.RecordedBy,
            decidedBy = context.ActorId,
            decision = rejection is null ? "Approved" : "Rejected",
            treasuryKind = "Cash",
            reversalSourceId,
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Audit(context, metadata, row.Id,
            rejection is null ? "finance.cash-receipt.approved.v1" : "finance.cash-receipt.rejected.v1",
            rejection is null ? "Approve" : "Reject", versionBefore, row.Version, before, decision,
            approvalEnvelope ?? recordEnvelope ?? envelope,
            rejection is null
                ? "Kasa tahsilatı kaydedenden farklı bir kişi tarafından onaylandı"
                : "Kasa tahsilatı reddedildi; ret kendi ters kaydını yazdı");

        // The last fence that can still prevent the write (the amount read above is an await), as Record does.
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } beforeSave)
        {
            dbContext.ChangeTracker.Clear();
            return beforeSave;
        }

        if (await SaveAsync(context, commandName, action, keyHash, payloadHash, cancellationToken) is { } lost) return lost;
        return Disclose(result, amountDecision);
    }

    /// <summary>
    /// FNS-D211/D212/D214: the rejection's own reversal, dated the company business day of the decision. Refused (nothing
    /// written) when the request's date is not that day, when that day is before the receipt or not in an open period, when
    /// the receipt is distributed, or when the cash book cannot cover the outflow on that day.
    /// </summary>
    private async Task<(ReceiptRejectionRow? Rejection, CommandResult? Refusal)> RejectionReversalAsync(FinanceContext context,
        ReceiptDraftRow row, RejectCashReceiptRequest request, DateTimeOffset now, CancellationToken cancellationToken)
    {
        const FinanceAction action = FinanceAction.ApproveRecordedReceipt;
        // FNS-D214: the day is the server's; the request's date only states it (a stale screen or another day is refused,
        // nothing is moved to another date silently). No zone, no guess: unavailable (FNS-D75).
        if (!FinanceBusinessDay.TryDateOf(now, out var today))
            return (null, Refused(context, CommandOutcome.Unavailable,
                Issue("occurredOn", FinanceBusinessDay.BusinessDayUnavailable)));
        if (request.OccurredOn != today)
            return (null, Refused(context, CommandOutcome.ValidationFailed, Issue("occurredOn", RejectionNotBusinessDayCode)));
        try { ReversalProposalPolicy.EnsureNotBeforeReceipt(today, row); }
        catch (ReversalPolicyException)
        {
            return (null, Refused(context, CommandOutcome.ValidationFailed, Issue("occurredOn", "finance_reversal_before_receipt")));
        }

        var period = await _periodRule.CheckAsync(context, today, null, now, cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterPeriod) return (null, afterPeriod);
        if (period.Outcome != RecordPeriodOutcome.Open)
            return (null, Refused(context, CommandOutcome.ValidationFailed,
                Issue("occurredOn", period.Code ?? RecordPeriodAnswer.RuleUnavailableCode)));

        var allocation = allocationGate is null
            ? new ReversalAllocationAnswer(ReversalAllocationOutcome.Unavailable)
            : await allocationGate.CheckAsync(context, row.Id, cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterAllocation) return (null, afterAllocation);
        if (allocation.Outcome != ReversalAllocationOutcome.NoAllocation)
            return (null, allocation.Outcome switch
            {
                ReversalAllocationOutcome.HasAllocation => Refused(context, CommandOutcome.ValidationFailed,
                    Issue("sourceId", allocation.Code ?? "finance_reversal_has_allocations")),
                ReversalAllocationOutcome.Denied => Refused(context, CommandOutcome.Denied),
                _ => Refused(context, CommandOutcome.Unavailable,
                    Issue("allocation", allocation.Code ?? "finance_allocation_gate_unavailable")),
            });

        TreasuryBalanceAnswer? balance;
        try
        {
            // FNS-D214 + FNS-D11: the cash balance of the rejection day (and the latest one) must cover the reversal.
            balance = await (balanceGuard ?? new UnavailableTreasuryBalanceGuard()).CheckOutgoingOnAsync(context,
                ExpensePaymentSourceKind.Cash, row.TreasuryAccountId, new MoneyText(row.AmountText, row.CurrencyId), today,
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException) { balance = null; }
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterBalance) return (null, afterBalance);
        if (balance is null || balance.Outcome == TreasuryBalanceOutcome.Unavailable)
            return (null, Refused(context, CommandOutcome.Unavailable,
                Issue("treasuryAccountId", TreasuryBalanceAnswer.UnavailableCode)));
        if (balance.Outcome != TreasuryBalanceOutcome.Sufficient)
            return (null, Refused(context, CommandOutcome.ValidationFailed,
                Issue("money.amount", TreasuryBalanceAnswer.InsufficientCode)));

        var state = await dbContext.SourceAllocationStates.SingleOrDefaultAsync(found => found.SourceId == row.Id,
            cancellationToken);
        FinanceSourceReversalBarrier barrier;
        try { barrier = FinanceAllocationPolicy.PrepareReversalBarrier(row, state); }
        catch (FinanceAllocationPolicyException exception)
        {
            return (null, Refused(context, CommandOutcome.ValidationFailed, Issue(exception.Field, exception.Code)));
        }

        if (state is null)
        {
            dbContext.SourceAllocationStates.Add(new FinanceSourceAllocationStateRow
            {
                CompanyId = context.CompanyId,
                SourceId = row.Id,
                CurrencyId = row.CurrencyId,
                OriginalAmountText = barrier.OriginalAmount,
                UnallocatedAmountText = barrier.UnallocatedAmount,
                Version = barrier.Version,
                UpdatedBy = context.ActorId,
                UpdatedAtUtc = now,
            });
        }
        else
        {
            state.UnallocatedAmountText = barrier.UnallocatedAmount;
            state.Version = barrier.Version;
            state.UpdatedBy = context.ActorId;
            state.UpdatedAtUtc = now;
        }

        var reason = request.Reason.Trim();
        var rows = ReversalProposalPolicy.ReversalRows(row, Guid.NewGuid(), Guid.NewGuid(), today, reason,
            context.ActorId, context.CorrelationId, now);
        await FinancePartyBalanceAssignment.ClearAsync(dbContext, FinanceBalanceAssignmentKinds.Receipt, row.Id, cancellationToken);
        dbContext.ReceiptDrafts.Add(rows.Source);
        dbContext.MoneyEvents.Add(rows.Event);
        // AG-078 / FNS-D211: the rejection's counter event, in this same save.
        // FNS-D211: a rejection is one person's decision; that person prepared and recorded it.
        var revisers = await FinancePartyMovementOutboxV1.RevisersAsync(dbContext, SaveDraftCommand, row.Id, payment: false,
            row.CreatedBy, row.RecordedBy, cancellationToken);
        FinancePartyMovementOutboxV1.ReceiptReversed(dbContext, context, rows.Source, rows.Event, row, context.ActorId, revisers);
        var rejection = new ReceiptRejectionRow
        {
            Id = Guid.NewGuid(),
            CompanyId = context.CompanyId,
            OriginalSourceId = row.Id,
            ReversalSourceId = rows.Source.Id,
            OccurredOn = today,
            Reason = reason,
            RecordedBy = row.RecordedBy!,
            RejectedBy = context.ActorId,
            RejectedAtUtc = now,
            CorrelationId = context.CorrelationId,
        };
        dbContext.ReceiptRejections.Add(rejection);
        return (rejection, null);
    }

    private static string Hash<T>(T request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, Json)))).ToLowerInvariant();
}
