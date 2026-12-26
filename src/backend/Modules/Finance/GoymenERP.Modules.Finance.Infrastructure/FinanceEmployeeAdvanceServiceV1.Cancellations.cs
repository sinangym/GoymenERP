using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D252 (karar FNS-D252, FNS-D258 satırı): an approved advance that was never paid is cancelled by a second person with a
/// reason; an approved cash payment made from the wrong account is reversed by a second person while nothing of it was used.
/// Neither deletes anything: the advance and the movement keep their history with who, when and why.
/// </summary>
public sealed partial class FinanceEmployeeAdvanceServiceV1
{
    internal const string CancelCommand = "finance.employee-advance.cancel.v1";

    /// <summary>
    /// kural FNS-D282 (ASSUMPTION-FNSD252-1): the advance's approver MAY cancel an approved,
    /// never paid advance; its preparer, every reviser of its draft and the employee may not. A paid advance's return (a
    /// payment's reversal, a refund's decision) is decided by someone other than the advance's preparer and approver. The person
    /// rule is the shared <see cref="GoymenERP.BuildingBlocks.Security.IndependentPersonV1"/> (people, never roles).
    /// </summary>
    internal static class SecondPersonRule
    {
        internal static readonly bool AdvanceApproverMayCancel = true;
        internal static readonly bool AdvancePreparerAndApproverMayNotReturn = true;
    }
    internal const string ReversePaymentCommand = "finance.employee-advance.payment-reverse.v1";

    public async Task<FinanceEmployeeAdvanceCommandResultV1> CancelAsync(FinanceContext context, CommandMetadata metadata,
        CancelFinanceEmployeeAdvanceV1 request, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(context, FinanceAction.ApproveExpenseClaim, cancellationToken) is { } refusal) return Refused(refusal);
        var reason = request?.Reason?.Trim() ?? string.Empty;
        if (!KeyValid(metadata) || request is null || request.AdvanceId == Guid.Empty || !TryVersion(request.ExpectedVersion, out var expected)
            || reason.Length is 0 or > FinanceEmployeeAdvanceLimitsV1.ReasonMaximumLength || reason.Any(char.IsControl))
            return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new { Command = CancelCommand, request.AdvanceId, Expected = expected, Reason = reason });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            if (await ReplayAsync(context, CancelCommand, keyHash, payload, FinanceAction.ApproveExpenseClaim, cancellationToken) is { } replay)
                return replay;
            var row = await database.EmployeeAdvances.SingleOrDefaultAsync(x => x.Id == request.AdvanceId, cancellationToken);
            if (row is null) return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.NotFound);
            if (row.Version != expected) return Refused(CommandOutcome.VersionConflict);
            // Only an approved advance of the policy (never an employee receivable, whose amount is owed) is cancelled.
            if (row.Status != FinanceEmployeeAdvanceStatuses.Approved || row.ReceivableSourceKind is not null)
                return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.StatusInvalid);

            // The canceller (FNS-D282), read inside this transaction: never the preparer, a reviser of the draft, the employee
            // (stored link and link now) or anyone who reversed a payment of this advance; the approver may (SecondPersonRule).
            var employee = await employees.GetAsync(context.CompanyId, row.EmployeeId, cancellationToken);
            if (employee.Employee is null || employee.Employee.Id != row.EmployeeId)
                return Refused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
            var workers = new List<string?>(await ExcludedDecidersAsync(database, row, employee.Employee.UserId, cancellationToken));
            workers.AddRange(await database.EmployeeAdvanceMovements.Where(x => x.AdvanceId == row.Id && x.ReversedBy != null)
                .Select(x => x.ReversedBy).ToListAsync(cancellationToken));
            if (!SecondPersonRule.AdvanceApproverMayCancel) workers.Add(row.ApprovedBy);
            if (!GoymenERP.BuildingBlocks.Security.IndependentPersonV1.MayDecide(context.ActorId, workers))
                return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.EarlierHandlerExcluded);

            // Never paid: no pending or approved payment and nothing settled (a rejected or reversed payment is history).
            if (await database.EmployeeAdvanceMovements.AnyAsync(x => x.AdvanceId == row.Id
                    && x.Status != FinanceEmployeeAdvanceMovementStatuses.Rejected
                    && x.Status != FinanceEmployeeAdvanceMovementStatuses.Reversed, cancellationToken)
                || await database.EmployeeAdvanceOffsets.AnyAsync(x => x.AdvanceId == row.Id, cancellationToken)
                || Value(row.RemainingText) != Value(row.AmountText))
                return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.CancelPaymentLive);
            // FNS-D282 (1): a bank payment instruction already taken up — a standing bank number for an advance payment not yet
            // recorded — means the payment may have started; its real state is checked first (the number is rejected or revoked).
            // ASSUMPTION-FNSD282-1 (reversible): such a number is matched by its facts (an outgoing standing number of an advance
            // movement not recorded yet, in the advance's currency, for its whole amount), so the refusal errs on the safe side.
            if (await BankPaymentNumberPendingAsync(row, cancellationToken))
                return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.CancelPaymentLive);

            if (await RefusalAsync(context, FinanceAction.ApproveExpenseClaim, cancellationToken) is { } late) return Refused(late);
            var before = JsonSerializer.Serialize(Image(row), Json);
            row.Version = checked(row.Version + 1);
            row.Status = FinanceEmployeeAdvanceStatuses.Cancelled;
            row.CancelledBy = context.ActorId;
            row.CancelledAtUtc = clock.GetUtcNow();
            row.CancelReason = reason;
            return await CompleteAsync(context, FinanceExpenseClaimPermissionsV1.Approve, FinanceAction.ApproveExpenseClaim, metadata,
                CancelCommand, keyHash, payload, row, "finance.employee-advance.cancelled.v1", "Cancel", row.Version - 1, before,
                reason, cancellationToken);
        }, () => Task.FromResult(Refused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    public async Task<FinanceEmployeeAdvanceMovementResultV1> ReversePaymentAsync(FinanceContext context, CommandMetadata metadata,
        ReverseFinanceEmployeeAdvancePaymentV1 request, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(context, FinanceAction.ApproveExpensePayment, cancellationToken) is { } refusal) return MovementRefused(refusal);
        var reason = request?.Reason?.Trim() ?? string.Empty;
        if (!KeyValid(metadata) || request is null || request.MovementId == Guid.Empty || !TryVersion(request.ExpectedVersion, out var expected)
            || reason.Length is 0 or > FinanceEmployeeAdvanceLimitsV1.ReasonMaximumLength || reason.Any(char.IsControl))
            return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new { Command = ReversePaymentCommand, request.MovementId, Expected = expected, Reason = reason });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            if (await MovementReplayAsync(context, ReversePaymentCommand, keyHash, payload, FinanceAction.ApproveExpensePayment,
                    cancellationToken) is { } replay) return replay;
            var movement = await database.EmployeeAdvanceMovements.SingleOrDefaultAsync(x => x.Id == request.MovementId, cancellationToken);
            if (movement is null) return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.NotFound);
            // kural: the reversal no longer moves money — it put the cash back in the same
            // save, before any money really came back. A paid advance's money comes back only by a refund that an independent
            // person approves (partial allowed); nothing is written here.
            return MovementRefused(CommandOutcome.ValidationFailed,
                movement.Kind == FinanceEmployeeAdvanceMovementKinds.Payment && FinanceEmployeeAdvanceMovementStatuses.IsPaid(movement.Status)
                    ? FinanceEmployeeAdvanceCodesV1.ReversalUseRefund : FinanceEmployeeAdvanceCodesV1.ReversalNotAllowed);
        }, () => Task.FromResult(MovementRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    /// <summary>FNS-D282 (1) / ASSUMPTION-FNSD282-1: a standing bank number that can only be this advance's coming payment.</summary>
    private async Task<bool> BankPaymentNumberPendingAsync(FinanceEmployeeAdvanceRow row, CancellationToken cancellationToken) =>
        await (from number in database.BankConfirmations.AsNoTracking()
               join account in database.BankAccounts.AsNoTracking() on number.BankAccountId equals account.Id
               where number.SourceKind == (int)FinanceBankSourceV1.EmployeeAdvanceMovement
                   && (number.Status == FinanceBankConfirmationStatuses.Recorded || number.Status == FinanceBankConfirmationStatuses.Confirmed)
                   && number.Direction == (int)FinanceBankDirectionV1.Outgoing && account.CurrencyId == row.CurrencyId
                   && !database.EmployeeAdvanceMovements.Any(movement => movement.Id == number.SourceId)
               select number.AmountText).ToListAsync(cancellationToken) is var amounts
            && amounts.Any(amount => TryAmount(amount, out var canonical) && Value(canonical) == Value(row.AmountText));
}
