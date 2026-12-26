using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// İP-15 3b-2 c: cash paid to the employee
/// for an approved advance and cash brought back. The expense payment's record-first order: the record moves the balance at
/// once (FNS-D11 cover at record, never clipped), another person approves or rejects it, and a rejection writes its reversal
/// on the rejection day (FNS-D213/D215 pattern). Rules: a payment is exactly the advance amount and one live payment per
/// advance; a refund is at most the remainder (partial allowed) and needs a live payment; the recorder and the decider are
/// never the employee receiving the advance, and the decider never the recorder. A cash movement is dated on or before the
/// business day and in an open period; it takes a number from the cash voucher / cash receipt series (no series, no
/// record). FNS-D258 (23 December 2026): a bank movement too, under S02 — its movement id is chosen first, the bank number is
/// entered against it with its amount and direction and confirmed by another person than the recorder and than the advance's
/// employee, preparer and approver; only then the record moves the balance, claiming the number once (bank voucher / receipt
/// series). Every record and decision publishes its event; no journal is produced (the mapping waits for the financial advisor).
/// </summary>
public sealed partial class FinanceEmployeeAdvanceServiceV1
{
    internal const string RecordMovementCommand = "finance.employee-advance.movement-record.v1";
    internal const string DecideMovementCommand = "finance.employee-advance.movement-decide.v1";
    private const string MovementEntityType = "Finance.EmployeeAdvanceMovement";
    private const int ApprovedCashAccountStatus = 2;
    private const int CashAccountPassivationChange = 1;
    private const int CashAccountChangePending = 1;
    private const int ApprovedBankAccountStatus = 2;

    public async Task<FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceEmployeeAdvanceMovementViewV1>>> ListMovementsAsync(
        FinanceContext context, Guid? advanceId, CancellationToken cancellationToken)
    {
        var refusal = await ReadRefusalAsync(context, cancellationToken);
        var expense = await CheckAsync(context, FinanceAction.ReadExpensePayments, cancellationToken);
        if (refusal == ReadOutcome.Unavailable || expense == PermissionDecision.Unavailable)
            return new FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceEmployeeAdvanceMovementViewV1>>(ReadOutcome.Unavailable, null);
        if (refusal is not null && expense != PermissionDecision.Allowed)
            return new FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceEmployeeAdvanceMovementViewV1>>(ReadOutcome.Denied, null);
        var rows = await database.EmployeeAdvanceMovements.AsNoTracking()
            .Where(x => advanceId == null || x.AdvanceId == advanceId)
            .OrderByDescending(x => x.RecordedAtUtc).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        // inceleme B5: the bank number a bank movement's claim took stays visible on its row (also after a rejection).
        var ids = rows.Where(x => x.SourceKind == ExpensePaymentSourceKinds.Bank).Select(x => x.Id).ToList();
        var numbers = ids.Count == 0 ? [] : await (
                from claim in database.BankTransactionClaims.AsNoTracking()
                join confirmation in database.BankConfirmations.AsNoTracking() on claim.EvidenceId equals confirmation.Id
                where claim.SourceKind == (int)FinanceBankSourceV1.EmployeeAdvanceMovement && ids.Contains(claim.SourceId)
                select new { claim.SourceId, confirmation.ReferenceNo, confirmation.LineNo })
            .ToListAsync(cancellationToken);
        // inceleme (FNS-D284 package): a movement with several claims shows a fixed one — the lowest number, then line.
        var byMovement = numbers.GroupBy(x => x.SourceId).ToDictionary(x => x.Key, x => x
            .OrderBy(n => n.ReferenceNo, StringComparer.Ordinal).ThenBy(n => n.LineNo).First());
        return new FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceEmployeeAdvanceMovementViewV1>>(ReadOutcome.Found,
            rows.Select(row => byMovement.TryGetValue(row.Id, out var number)
                ? PresentMovement(row) with { BankReferenceNo = number.ReferenceNo, BankLineNo = number.LineNo }
                : PresentMovement(row)).ToArray());
    }

    public async Task<FinanceEmployeeAdvanceMovementResultV1> RecordMovementAsync(FinanceContext context, CommandMetadata metadata,
        RecordFinanceEmployeeAdvanceMovementV1 request, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(context, FinanceAction.RecordExpensePayment, cancellationToken) is { } refusal) return MovementRefused(refusal);
        if (!KeyValid(metadata) || request is null || request.MovementId == Guid.Empty || request.AdvanceId == Guid.Empty
            || request.TreasuryAccountId == Guid.Empty || !TryVersion(request.ExpectedAdvanceVersion, out var expected)
            || request.Kind is not (FinanceEmployeeAdvanceMovementKindV1.Payment or FinanceEmployeeAdvanceMovementKindV1.Refund)
            || !Enum.IsDefined(request.SourceKind) || request.OccurredOn == default || !TryAmount(request.Amount, out var amount))
            return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
        // FNS-D284: only a refund carries a reason (trimmed, bounded, no control characters); a blank one is no reason.
        var recordReason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (recordReason is not null && (request.Kind != FinanceEmployeeAdvanceMovementKindV1.Refund
                || recordReason.Length > FinanceEmployeeAdvanceLimitsV1.ReasonMaximumLength || recordReason.Any(char.IsControl)))
            return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
        var bank = request.SourceKind == ExpensePaymentSourceKind.Bank;
        if (bank && bankEvidence is null)
            return MovementRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
        var payment = request.Kind == FinanceEmployeeAdvanceMovementKindV1.Payment;
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        // FNS-D284: a reason enters the hash only when given, so a key used before it still replays.
        var payload = recordReason is null
            ? Hash(new
            {
                Command = RecordMovementCommand, request.MovementId, request.AdvanceId, Expected = expected, Kind = request.Kind.ToString(),
                Source = request.SourceKind.ToString(), request.TreasuryAccountId, Amount = amount, request.OccurredOn,
            })
            : Hash(new
            {
                Command = RecordMovementCommand, request.MovementId, request.AdvanceId, Expected = expected, Kind = request.Kind.ToString(),
                Source = request.SourceKind.ToString(), request.TreasuryAccountId, Amount = amount, request.OccurredOn, Reason = recordReason,
            });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            if (await MovementReplayAsync(context, RecordMovementCommand, keyHash, payload, FinanceAction.RecordExpensePayment,
                    cancellationToken) is { } replay) return replay;
            if (await database.EmployeeAdvanceMovements.AsNoTracking().AnyAsync(x => x.Id == request.MovementId, cancellationToken))
                return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
            var advance = await database.EmployeeAdvances.SingleOrDefaultAsync(x => x.Id == request.AdvanceId, cancellationToken);
            if (advance is null) return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.NotFound);
            if (advance.Version != expected) return MovementRefused(CommandOutcome.VersionConflict);
            if (await EmployeeActorRefusalAsync(context, advance, cancellationToken) is { } employeeRefusal) return employeeRefusal;
            if (advance.Status != FinanceEmployeeAdvanceStatuses.Approved)
                return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.PaymentStateInvalid);
            var livePayment = await LivePaymentAsync(advance.Id, cancellationToken);
            // A refund follows an APPROVED payment only: a pending payment may still be rejected, and its reversal must not
            // meet a refund of the same cash.
            // FNS-D284: a payment rejected with its money kept stands as paid — the advance is not paid again and is refunded.
            if (payment ? livePayment is not null : livePayment is null || !FinanceEmployeeAdvanceMovementStatuses.IsPaid(livePayment.Status))
                return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.PaymentStateInvalid);
            // FNS-D284: after a payment rejected with its money kept, the money comes back only through a refund with
            // its reason (e.g. "para verilmedi"), approved by an independent second person who checks the till or the bank.
            if (!payment && livePayment!.Status == FinanceEmployeeAdvanceMovementStatuses.MoneyKept && recordReason is null)
                return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RefundReasonRequired);
            // kural: a refund waiting for its approval is reserved — a second refund takes
            // at most the remainder less the refunds still waiting.
            if (payment ? Value(amount) != Value(advance.AmountText)
                    : Value(amount) > Value(advance.RemainingText) - await PendingRefundsAsync(advance.Id, cancellationToken))
                return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.MovementAmountInvalid);

            if (bank)
            {
                var account = await database.BankAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.TreasuryAccountId, cancellationToken);
                if (account is null || account.Status != ApprovedBankAccountStatus || account.CurrencyId != advance.CurrencyId
                    || account.MoneyMovementEligible != true)
                    return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.TreasuryAccountInvalid);
                // inceleme: no foreign-currency bank advance until its TL facts are recorded with it (6A).
                if (advance.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira)
                    return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ForeignBankClosed);
            }
            else
            {
                var cash = await database.CashAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.TreasuryAccountId, cancellationToken);
                if (cash is null || cash.Status != ApprovedCashAccountStatus || cash.CurrencyId != advance.CurrencyId
                    || (cash.ChangeKind == CashAccountPassivationChange && cash.ChangeStatus == CashAccountChangePending))
                    return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.TreasuryAccountInvalid);
            }
            if (await ScaleRefusalAsync(context, advance.CurrencyId, amount, cancellationToken) is { } scale)
                return MovementRefused(scale.Outcome, scale.Code);

            var now = clock.GetUtcNow();
            if (FinanceCashMovementDate.Refusal(request.OccurredOn, now) is { } date)
                return MovementRefused(date.Outcome, date.Issue.Code);
            var period = await periodRule.CheckAsync(context, request.OccurredOn, null, now, cancellationToken);
            if (period.Outcome != RecordPeriodOutcome.Open)
                return MovementRefused(period.Outcome == RecordPeriodOutcome.Unavailable ? CommandOutcome.Unavailable : CommandOutcome.ValidationFailed,
                    period.Code ?? RecordPeriodAnswer.PeriodNotOpenCode);
            if (payment)
            {
                // FNS-D11: the current balance covers the payment at record time; never clipped.
                TreasuryBalanceAnswer? balance;
                try
                {
                    balance = await balanceGuard.CheckOutgoingAsync(context, request.SourceKind, request.TreasuryAccountId,
                        new MoneyText(amount, advance.CurrencyId), cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    balance = null;
                }

                if (balance is null || balance.Outcome == TreasuryBalanceOutcome.Unavailable)
                    return MovementRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
                if (balance.Outcome != TreasuryBalanceOutcome.Sufficient)
                    return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.BalanceInsufficient);
            }

            if (bank)
            {
                // FNS-D258 with S02: the confirmed number of exactly this leg; its confirmer is nobody on the advance's side.
                var facts = new FinanceBankTransactionRequestV1(context.CompanyId, request.TreasuryAccountId, advance.CurrencyId, amount,
                    request.OccurredOn, payment ? FinanceBankDirectionV1.Outgoing : FinanceBankDirectionV1.Incoming,
                    FinanceBankSourceV1.EmployeeAdvanceMovement, request.MovementId);
                var proof = await bankEvidence!.ReadVerifiedAsync(context, facts, cancellationToken);
                // inceleme / N1 (FNS-D258): no confirmed number for exactly this leg (never entered, waiting for the second
                // person, rejected, or other facts) is a rule refusal the person can act on — 422 with its code, not a code-less 503.
                if (proof is null)
                    return MovementRefused(CommandOutcome.ValidationFailed, FinanceBankTransactionClaimV1.UnavailableCode);
                if (proof.ConfirmedBy is { } confirmer && await AdvanceSideAsync(context, advance, confirmer, cancellationToken) is { } side)
                    return side;
                var claim = await FinanceBankTransactionClaimV1.VerifyAndStageAsync(database, bankEvidence, context, facts,
                    async () => await RefusalAsync(context, FinanceAction.RecordExpensePayment, cancellationToken) is null, cancellationToken);
                if (claim != FinanceBankClaimOutcomeV1.Staged)
                    return MovementRefused(FinanceBankTransactionClaimV1.OutcomeOf(claim), FinanceBankTransactionClaimV1.CodeOf(claim));
            }

            var envelope = Envelope(FinancePermissionNames.ExpensePaymentRecord, FinanceAction.RecordExpensePayment);
            var numbering = await FinanceDocumentNumbering.ReserveAsync(database, documentNumbers, context, metadata, envelope,
                (payment, bank) switch
                {
                    (true, false) => SettingsFinanceDocumentPurposeV1.EmployeeAdvanceCashPaymentRecord,
                    (false, false) => SettingsFinanceDocumentPurposeV1.EmployeeAdvanceCashRefundRecord,
                    (true, true) => SettingsFinanceDocumentPurposeV1.EmployeeAdvanceBankPaymentRecord,
                    (false, true) => SettingsFinanceDocumentPurposeV1.EmployeeAdvanceBankRefundRecord,
                },
                request.MovementId, request.OccurredOn, cancellationToken);
            if (numbering.Number is not { } number)
                return MovementRefused(numbering.Denied ? CommandOutcome.Denied : CommandOutcome.Unavailable,
                    numbering.Code ?? SettingsDocumentNumberSeriesProblemCodesV1.Unavailable);
            if (await RefusalAsync(context, FinanceAction.RecordExpensePayment, cancellationToken) is { } late) return MovementRefused(late);

            var movement = new FinanceEmployeeAdvanceMovementRow
            {
                Id = request.MovementId, CompanyId = context.CompanyId, AdvanceId = advance.Id, Version = 1,
                Kind = payment ? FinanceEmployeeAdvanceMovementKinds.Payment : FinanceEmployeeAdvanceMovementKinds.Refund,
                SourceKind = bank ? ExpensePaymentSourceKinds.Bank : ExpensePaymentSourceKinds.Cash, TreasuryAccountId = request.TreasuryAccountId,
                CurrencyId = advance.CurrencyId,
                AmountText = amount, OccurredOn = request.OccurredOn, DocumentNumber = number.Number,
                DocumentNumberFormatVersion = number.FormatVersion, Status = FinanceEmployeeAdvanceMovementStatuses.Pending,
                RecordedBy = context.ActorId, RecordedAtUtc = now, RecordReason = recordReason,
            };
            database.EmployeeAdvanceMovements.Add(movement);
            var before = JsonSerializer.Serialize(Image(advance), Json);
            // The advance's version moves with every movement: two refunds of one advance never both pass the remainder.
            advance.Version = checked(advance.Version + 1);
            // kural: a refund's record moves nothing — not the cash or the bank, not the remainder, no accounting event;
            // all three happen at its independent approval.
            if (payment)
                FinanceFinancialMovementOutboxV1.EmployeeAdvanceMovement(database, context, advance.EmployeeId, PresentMovement(movement),
                    FinanceFinancialMovementEventsV1.EmployeeAdvancePaymentRecorded, now);
            return await CompleteMovementAsync(context, metadata, RecordMovementCommand, keyHash, payload, movement, advance, envelope,
                payment ? "finance.employee-advance.payment-recorded.v1" : "finance.employee-advance.refund-recorded.v1",
                payment ? "RecordPayment" : "RecordRefund", before, payment ? "Avans ödemesi kaydedildi." : recordReason ?? "Avans iadesi kaydedildi.",
                cancellationToken);
        }, () => Task.FromResult(MovementRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable)),
            auditOwner, cancellationToken, successful: result => result.Outcome == CommandOutcome.Succeeded);
    }

    public async Task<FinanceEmployeeAdvanceMovementResultV1> DecideMovementAsync(FinanceContext context, CommandMetadata metadata,
        DecideFinanceEmployeeAdvanceMovementV1 request, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(context, FinanceAction.ApproveExpensePayment, cancellationToken) is { } refusal) return MovementRefused(refusal);
        var reason = request?.Reason?.Trim();
        if (!KeyValid(metadata) || request is null || request.MovementId == Guid.Empty || !TryVersion(request.ExpectedVersion, out var expected)
            || (request.Approve ? request.Reason is not null
                : reason is null || reason.Length is 0 or > FinanceEmployeeAdvanceLimitsV1.ReasonMaximumLength || reason.Any(char.IsControl)))
            return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new { Command = DecideMovementCommand, request.MovementId, Expected = expected, request.Approve, Reason = reason });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            if (await MovementReplayAsync(context, DecideMovementCommand, keyHash, payload, FinanceAction.ApproveExpensePayment,
                    cancellationToken) is { } replay) return replay;
            var movement = await database.EmployeeAdvanceMovements.SingleOrDefaultAsync(x => x.Id == request.MovementId, cancellationToken);
            if (movement is null) return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.NotFound);
            if (movement.Version != expected) return MovementRefused(CommandOutcome.VersionConflict);
            if (movement.Status != FinanceEmployeeAdvanceMovementStatuses.Pending)
                return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.StatusInvalid);
            var advance = await database.EmployeeAdvances.SingleAsync(x => x.Id == movement.AdvanceId, cancellationToken);
            if (WorkInboxRulesV1.SameUser(movement.RecordedBy, context.ActorId))
                return MovementRefused(CommandOutcome.Denied, FinanceEmployeeAdvanceCodesV1.ActorExcluded);
            if (await EmployeeActorRefusalAsync(context, advance, cancellationToken) is { } employeeRefusal) return employeeRefusal;
            // kural FNS-D282 (2): the return of a paid advance (a refund, cash or bank) is decided by someone other than the advance's
            // preparer, every reviser of its draft and its approver — besides the refund's recorder and the employee above.
            if (movement.Kind == FinanceEmployeeAdvanceMovementKinds.Refund && SecondPersonRule.AdvancePreparerAndApproverMayNotReturn)
            {
                var people = await employees.GetAsync(context.CompanyId, advance.EmployeeId, cancellationToken);
                if (people.Employee is null || people.Employee.Id != advance.EmployeeId)
                    return MovementRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
                var workers = new List<string?>(await ExcludedDecidersAsync(database, advance, people.Employee.UserId, cancellationToken))
                    { advance.ApprovedBy, movement.RecordedBy };
                if (!GoymenERP.BuildingBlocks.Security.IndependentPersonV1.MayDecide(context.ActorId, workers.Where(x => x is not null)))
                    return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.EarlierHandlerExcluded);
            }
            var payment = movement.Kind == FinanceEmployeeAdvanceMovementKinds.Payment;
            DateOnly? reversalOn = null;
            // kural FNS-D284 (FNS-D249's rule): a rejected payment whose money left keeps it with the employee — a cash payment
            // always (no "given / not given" choice), a bank payment once its number was confirmed.
            var moneyKept = !request.Approve && payment && (movement.SourceKind == ExpensePaymentSourceKinds.Cash
                || await BankNumberConfirmedAsync(movement.Id, cancellationToken));
            if (!request.Approve && payment)
            {
                // A payment whose remainder already moved (a refund or an offset) is not rejected: undo those first.
                if (Value(advance.RemainingText) != Value(advance.AmountText))
                    return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.PaymentInUse);
                if (!FinanceBusinessDay.TryToday(clock, out var today))
                    return MovementRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
                reversalOn = today < movement.OccurredOn ? movement.OccurredOn : today;
                var period = await periodRule.CheckAsync(context, reversalOn.Value, null, clock.GetUtcNow(), cancellationToken);
                if (period.Outcome != RecordPeriodOutcome.Open)
                    return MovementRefused(period.Outcome == RecordPeriodOutcome.Unavailable ? CommandOutcome.Unavailable : CommandOutcome.ValidationFailed,
                        period.Code ?? RecordPeriodAnswer.PeriodNotOpenCode);
            }
            // kural: a refund enters the cash or the bank only at its independent approval,
            // on the day the money was received (its OccurredOn; a closed period refuses as any record does). Its rejection moves
            // nothing (it never entered): no reversal, no event; its reservation is released.
            if (request.Approve && !payment)
            {
                if (Value(movement.AmountText) > Value(advance.RemainingText))
                    return MovementRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.MovementAmountInvalid);
                var period = await periodRule.CheckAsync(context, movement.OccurredOn, null, clock.GetUtcNow(), cancellationToken);
                if (period.Outcome != RecordPeriodOutcome.Open)
                    return MovementRefused(period.Outcome == RecordPeriodOutcome.Unavailable ? CommandOutcome.Unavailable : CommandOutcome.ValidationFailed,
                        period.Code ?? RecordPeriodAnswer.PeriodNotOpenCode);
            }

            if (await RefusalAsync(context, FinanceAction.ApproveExpensePayment, cancellationToken) is { } late) return MovementRefused(late);
            var now = clock.GetUtcNow();
            var before = JsonSerializer.Serialize(Image(advance), Json);
            movement.Version = 2;
            movement.Status = request.Approve ? FinanceEmployeeAdvanceMovementStatuses.Approved
                : moneyKept ? FinanceEmployeeAdvanceMovementStatuses.MoneyKept : FinanceEmployeeAdvanceMovementStatuses.Rejected;
            movement.DecidedBy = context.ActorId;
            movement.DecidedAtUtc = now;
            movement.RejectionReason = request.Approve ? null : reason;
            // FNS-D284: the money stayed with the employee — nothing comes back (no reversal day), the rejection day is kept apart.
            movement.ReversalOn = moneyKept ? null : reversalOn;
            movement.MoneyKeptOn = moneyKept ? reversalOn : null;
            advance.Version = checked(advance.Version + 1);
            // The advance's remainder is unchanged by a payment's rejection: the money kept stays open once, on the advance itself.
            // kural: an approved refund lowers it now, with its accounting event in this same save.
            if (request.Approve && !payment)
            {
                advance.RemainingText = Canonical(Value(advance.RemainingText) - Value(movement.AmountText));
                FinanceFinancialMovementOutboxV1.EmployeeAdvanceMovement(database, context, advance.EmployeeId, PresentMovement(movement),
                    FinanceFinancialMovementEventsV1.EmployeeAdvanceRefundRecorded, now, ClosingSourceOf(advance));
            }
            if (!request.Approve && payment)
                FinanceFinancialMovementOutboxV1.EmployeeAdvanceMovement(database, context, advance.EmployeeId, PresentMovement(movement),
                    moneyKept ? FinanceFinancialMovementEventsV1.EmployeeAdvancePaymentRejectedMoneyKept
                        : FinanceFinancialMovementEventsV1.EmployeeAdvanceMovementRejectionReversed, now);
            var envelope = Envelope(FinancePermissionNames.ExpensePaymentApprove, FinanceAction.ApproveExpensePayment);
            return await CompleteMovementAsync(context, metadata, DecideMovementCommand, keyHash, payload, movement, advance, envelope,
                request.Approve ? "finance.employee-advance.movement-approved.v1"
                    : moneyKept ? "finance.employee-advance.payment-rejected-money-kept.v1" : "finance.employee-advance.movement-rejected.v1",
                request.Approve ? "ApproveMovement" : "RejectMovement", before, reason ?? "Onaylandı.", cancellationToken);
        }, () => Task.FromResult(MovementRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    /// <summary>kural: the refunds of an advance still waiting for their approval (reserved, not yet money back).</summary>
    private async Task<decimal> PendingRefundsAsync(Guid advanceId, CancellationToken cancellationToken) =>
        (await database.EmployeeAdvanceMovements.AsNoTracking()
            .Where(x => x.AdvanceId == advanceId && x.Kind == FinanceEmployeeAdvanceMovementKinds.Refund
                && x.Status == FinanceEmployeeAdvanceMovementStatuses.Pending)
            .Select(x => x.AmountText).ToListAsync(cancellationToken)).Sum(Value);

    /// <summary>
    /// The advance's payment that is not rejected (at most one), or null. FNS-D249: a receivable's opening (approved when written)
    /// stands for it, so a receivable takes no payment and is refunded like a paid advance.
    /// </summary>
    private Task<FinanceEmployeeAdvanceMovementRow?> LivePaymentAsync(Guid advanceId, CancellationToken cancellationToken) =>
        database.EmployeeAdvanceMovements.AsNoTracking()
            .Where(x => x.AdvanceId == advanceId && (x.Kind == FinanceEmployeeAdvanceMovementKinds.Payment
                    || x.Kind == FinanceEmployeeAdvanceMovementKinds.Receivable)
                && x.Status != FinanceEmployeeAdvanceMovementStatuses.Rejected && x.Status != FinanceEmployeeAdvanceMovementStatuses.Reversed)
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// FNS-D258 with S02: the person who confirmed the bank number is not the advance's preparer, any reviser of its draft or its
    /// approver, nor the employee receiving it (stored link and link now). The claim then refuses the recorder as the confirmer.
    /// </summary>
    private async Task<FinanceEmployeeAdvanceMovementResultV1?> AdvanceSideAsync(FinanceContext context, FinanceEmployeeAdvanceRow advance,
        string confirmer, CancellationToken cancellationToken)
    {
        var employee = await employees.GetAsync(context.CompanyId, advance.EmployeeId, cancellationToken);
        if (employee.Employee is null || employee.Employee.Id != advance.EmployeeId)
            return MovementRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
        // inceleme (FNS-D118): everyone whose save of the draft succeeded is on the preparer's side too.
        var savers = await FinanceBankSourceFactsV1.AdvanceSaversAsync(database, context.CompanyId, advance.Id, cancellationToken);
        if (savers is null) return MovementRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
        string?[] side = [advance.PreparedBy, advance.ApprovedBy, advance.EmployeeUserId?.ToString("D"), employee.Employee.UserId?.ToString("D"),
            .. savers];
        return side.Any(person => person is not null && WorkInboxRulesV1.SameUser(person, confirmer))
            // inceleme: a rule refusal, not a missing permission — 422 with its code, as the bank claim answers it.
            ? MovementRefused(CommandOutcome.ValidationFailed, FinanceBankTransactionClaimV1.ConfirmerCode)
            : null;
    }

    /// <summary>The employee receiving the advance never records or decides its money (stored link and link now).</summary>
    private async Task<FinanceEmployeeAdvanceMovementResultV1?> EmployeeActorRefusalAsync(FinanceContext context, FinanceEmployeeAdvanceRow advance,
        CancellationToken cancellationToken)
    {
        var employee = await employees.GetAsync(context.CompanyId, advance.EmployeeId, cancellationToken);
        if (employee.Employee is null || employee.Employee.Id != advance.EmployeeId)
            return MovementRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
        var users = new[] { advance.EmployeeUserId, employee.Employee.UserId };
        return users.Any(user => user is { } id && WorkInboxRulesV1.SameUser(id.ToString("D"), context.ActorId))
            ? MovementRefused(CommandOutcome.Denied, FinanceEmployeeAdvanceCodesV1.ActorExcluded)
            : null;
    }

    private FinanceAuditEnvelope Envelope(string permission, FinanceAction action) =>
        new FinanceAuditEnvelope(permission, permissions.RoleCodesOf(action), correlation.SourceChannel ?? "Web",
            correlation.ClientIpAddress, correlation.UserAgent);

    private async Task<FinanceEmployeeAdvanceMovementResultV1> CompleteMovementAsync(FinanceContext context, CommandMetadata metadata,
        string command, string keyHash, string payload, FinanceEmployeeAdvanceMovementRow movement, FinanceEmployeeAdvanceRow advance,
        FinanceAuditEnvelope envelope, string eventName, string auditAction, string before, string reason, CancellationToken cancellationToken)
    {
        var result = new FinanceEmployeeAdvanceMovementResultV1(CommandOutcome.Succeeded, PresentMovement(movement), Present(advance), null,
            false, context.CorrelationId);
        database.EmployeeAdvanceCommands.Add(new FinanceEmployeeAdvanceCommandRow
        {
            Id = Guid.NewGuid(), CompanyId = context.CompanyId, CommandName = command, IdempotencyKeyHash = keyHash,
            ActorId = context.ActorId, PayloadHash = payload, AdvanceId = advance.Id, ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId, RecordedAtUtc = clock.GetUtcNow(),
        });
        audit.Enqueue(new AuditEventDraft(context.CompanyId, eventName, MovementEntityType, movement.Id.ToString("D"), auditAction,
            advance.Version - 1, advance.Version, AuditActorTypes.User, context.ActorId, envelope.PermissionCode, envelope.RoleCodes, before,
            JsonSerializer.Serialize(new { Advance = Image(advance), Movement = PresentMovement(movement) }, Json), reason, null,
            AuditAiInvolvement.None, null, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent,
            context.CorrelationId, context.CausationId, metadata.IdempotencyKey));
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException) when (!FinanceTreasuryTransaction.RequiresFullRollback(database))
        {
            database.ChangeTracker.Clear();
            return MovementRefused(CommandOutcome.VersionConflict);
        }

        return result;
    }

    private async Task<FinanceEmployeeAdvanceMovementResultV1?> MovementReplayAsync(FinanceContext context, string command, string keyHash,
        string payload, FinanceAction action, CancellationToken cancellationToken)
    {
        var prior = await database.EmployeeAdvanceCommands.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CommandName == command && x.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is null) return null;
        if (await RefusalAsync(context, action, cancellationToken) is { } refusal) return MovementRefused(refusal);
        if (prior.ActorId != context.ActorId || prior.PayloadHash != payload) return MovementRefused(CommandOutcome.IdempotencyConflict);
        try
        {
            var stored = JsonSerializer.Deserialize<FinanceEmployeeAdvanceMovementResultV1>(prior.ResultJson, Json) ?? throw new JsonException();
            return stored with { Replayed = true };
        }
        catch (JsonException)
        {
            return MovementRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
        }
    }

    internal static FinanceEmployeeAdvanceMovementViewV1 PresentMovement(FinanceEmployeeAdvanceMovementRow row) =>
        new FinanceEmployeeAdvanceMovementViewV1(row.Id, row.AdvanceId, Text(row.Version),
            row.Kind switch
            {
                FinanceEmployeeAdvanceMovementKinds.Payment => FinanceEmployeeAdvanceMovementKindV1.Payment,
                FinanceEmployeeAdvanceMovementKinds.Refund => FinanceEmployeeAdvanceMovementKindV1.Refund,
                FinanceEmployeeAdvanceMovementKinds.Receivable => FinanceEmployeeAdvanceMovementKindV1.Receivable,
                _ => throw new InvalidOperationException("İş avansı hareket türü tanınmıyor."),
            },
            row.SourceKind == ExpensePaymentSourceKinds.Cash ? ExpensePaymentSourceKind.Cash : ExpensePaymentSourceKind.Bank,
            row.TreasuryAccountId, row.CurrencyId, row.AmountText, row.OccurredOn, row.DocumentNumber,
            row.Status switch
            {
                FinanceEmployeeAdvanceMovementStatuses.Pending => FinanceEmployeeAdvanceMovementStatusV1.Pending,
                FinanceEmployeeAdvanceMovementStatuses.Approved => FinanceEmployeeAdvanceMovementStatusV1.Approved,
                FinanceEmployeeAdvanceMovementStatuses.Rejected => FinanceEmployeeAdvanceMovementStatusV1.Rejected,
                FinanceEmployeeAdvanceMovementStatuses.Reversed => FinanceEmployeeAdvanceMovementStatusV1.Reversed,
                // FNS-D284: rejected, its money kept by the employee (MoneyKept below says so).
                FinanceEmployeeAdvanceMovementStatuses.MoneyKept => FinanceEmployeeAdvanceMovementStatusV1.Rejected,
                _ => throw new InvalidOperationException("İş avansı hareket durumu tanınmıyor."),
            },
            row.RecordedBy, row.RecordedAtUtc, row.DecidedBy, row.DecidedAtUtc, row.RejectionReason, row.ReversalOn, AccountingPending: true,
            row is { ReversedBy: { } reversedBy, ReversedAtUtc: { } reversedAt, ReversalReason: { } reversalReason }
                ? new FinanceEmployeeAdvancePaymentReversalV1(reversedBy, reversedAt, reversalReason) : null,
            MoneyKept: row is { Status: FinanceEmployeeAdvanceMovementStatuses.MoneyKept, MoneyKeptOn: { } keptOn }
                ? new FinanceEmployeeAdvanceMoneyKeptV1(keptOn, row.SourceKind == ExpensePaymentSourceKinds.Cash
                    ? FinanceEmployeeAdvanceMoneyKeptBasisV1.CashPaymentRecorded : FinanceEmployeeAdvanceMoneyKeptBasisV1.BankNumberConfirmed) : null,
            RecordReason: row.RecordReason);

    /// <summary>
    /// kural FNS-D284: a bank payment's money left once its bank number was confirmed — the number this movement claimed
    /// still stands confirmed. Without it (never the case for a recorded bank payment under FNS-D258, kept fail-closed) nothing
    /// is final and the rejection drops the record as before.
    /// </summary>
    private Task<bool> BankNumberConfirmedAsync(Guid movementId, CancellationToken cancellationToken) =>
        (from claim in database.BankTransactionClaims.AsNoTracking()
         join confirmation in database.BankConfirmations.AsNoTracking() on claim.EvidenceId equals confirmation.Id
         where claim.SourceKind == (int)FinanceBankSourceV1.EmployeeAdvanceMovement && claim.SourceId == movementId
             && confirmation.Status == FinanceBankConfirmationStatuses.Confirmed
         select claim.SourceId).AnyAsync(cancellationToken);

    /// <summary>FNS-D249 (e): what a refund or an offset part of this advance closes (always named; agreed with #1441).</summary>
    internal static FinanceEmployeeAdvanceClosingSourceV1 ClosingSourceOf(FinanceEmployeeAdvanceRow advance) => advance.ReceivableSourceKind switch
    {
        null => new(FinanceEmployeeAdvanceClosingSourceKindV1.EmployeeAdvance, null),
        FinanceEmployeeReceivableSources.ClaimPayment => new(FinanceEmployeeAdvanceClosingSourceKindV1.ClaimPayment, advance.ReceivableSourceId!.Value),
        FinanceEmployeeReceivableSources.ExpensePayment => new(FinanceEmployeeAdvanceClosingSourceKindV1.ExpensePayment, advance.ReceivableSourceId!.Value),
        _ => throw new InvalidOperationException("Çalışan alacağının kaynağı tanınmıyor."),
    };

    private static FinanceEmployeeAdvanceMovementResultV1 MovementRefused(CommandOutcome outcome, string? code = null) =>
        new FinanceEmployeeAdvanceMovementResultV1(outcome, null, null, code);
}
