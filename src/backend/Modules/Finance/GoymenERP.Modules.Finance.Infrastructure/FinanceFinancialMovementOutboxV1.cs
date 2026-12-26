using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// Stages the source event in the producer's existing save/treasury transaction. A failed command,
/// audit or save rolls this row back as well. Replayed commands return before reaching this writer.
/// </summary>
internal static class FinanceFinancialMovementOutboxV1
{
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    /// <summary>A claim's cash payment is recorded at version 1 and decided at version 2 (CK_ExpenseClaimCashPayments_Decision).</summary>
    private const string RecordedClaimPaymentVersion = "1";

    internal static void Expense(FinanceDbContext database, FinanceContext context, ExpensePaymentView source)
    {
        // Legacy order: approved by another person before the record. FNS-D208/D224 record-first: published at the record,
        // before another person's approval (pending, no approver yet).
        var approvedFirst = source.RecordApproval is null && !string.IsNullOrWhiteSpace(source.ApprovedBy)
            && source.PreparedBy != source.ApprovedBy && source.ApprovedAtUtc is not null;
        var recordedFirst = source.RecordApproval is { Status: ExpensePaymentRecordApprovalStatusV1.Pending, DecidedBy: null }
            && source.ApprovedBy is null && source.ApprovedAtUtc is null;
        if (source.Status != ExpensePaymentStatus.Recorded || !source.PaymentConfirmed
            || string.IsNullOrWhiteSpace(source.PreparedBy) || !(approvedFirst || recordedFirst)
            || source.RecordedAtUtc is null || source.RecordedBy != context.ActorId)
            throw new InvalidOperationException("Only a confirmed, separately approved or record-first pending expense is published.");
        var id = Guid.NewGuid();
        Add(database, context, source.Id, source.CompanyId, source.Version, source.RecordedAtUtc.Value,
            FinanceFinancialMovementEventsV1.ExpensePaymentRecorded, id,
            JsonSerializer.Serialize(new FinanceExpensePaymentRecordedV1(id, source), Json));
    }

    /// <summary>FNS-D224: the rejection's counter event, by the rejecter, at the rejection time (its reversal day inside).</summary>
    internal static void ExpenseRejectionReversal(FinanceDbContext database, FinanceContext context, ExpensePaymentView source)
    {
        if (source.Status != ExpensePaymentStatus.Recorded || !source.PaymentConfirmed || source.ApprovedBy is not null
            || source.RecordApproval is not { Status: ExpensePaymentRecordApprovalStatusV1.Rejected } decision
            || decision.DecidedBy != context.ActorId || decision.DecidedAtUtc is not { } decidedAt
            || decision.ReversalOn is null || string.IsNullOrWhiteSpace(decision.RejectionReason)
            || string.IsNullOrWhiteSpace(source.RecordedBy) || source.RecordedBy == context.ActorId)
            throw new InvalidOperationException("Only another person's rejection of a recorded expense is published as its counter.");
        var id = Guid.NewGuid();
        Add(database, context, source.Id, source.CompanyId, source.Version, decidedAt,
            FinanceFinancialMovementEventsV1.ExpensePaymentRejectionReversed, id,
            JsonSerializer.Serialize(new FinanceExpensePaymentRejectionReversedV1(id, source), Json));
    }

    /// <summary>
    /// FNS-D249 (2a): another person's rejection of a recorded direct expense payment into its payee's receivable, by the
    /// rejecter, at the decision instant (the receivable day inside). Never together with the earlier reversal counter event:
    /// a payment has one rejection row, and its disposition decides which event its save stages.
    /// </summary>
    internal static void ExpenseRejectedToReceivable(FinanceDbContext database, FinanceContext context, ExpensePaymentView source,
        Guid? receivableAdvanceId)
    {
        if (source.Status != ExpensePaymentStatus.Recorded || !source.PaymentConfirmed || source.ApprovedBy is not null
            || source.RecordApproval is not { Status: ExpensePaymentRecordApprovalStatusV1.Rejected } decision
            || decision.DecidedBy != context.ActorId || decision.DecidedAtUtc is not { } decidedAt
            || decision.ReversalOn is not null || decision.ReceivableOn is not { } receivableOn
            || string.IsNullOrWhiteSpace(decision.RejectionReason)
            || string.IsNullOrWhiteSpace(source.RecordedBy) || source.RecordedBy == context.ActorId
            || source.Preparation.Payee is not { } payee
            || (payee.Kind == ExpensePaymentPayeeKindV1.Employee) != receivableAdvanceId is not null)
            throw new InvalidOperationException("Only another person's rejection of a recorded expense into its payee's receivable is published.");
        var id = Guid.NewGuid();
        var money = source.Preparation.Money;
        Add(database, context, source.Id, source.CompanyId, source.Version, decidedAt,
            FinanceFinancialMovementEventsV1.ExpensePaymentRejectedToReceivable, id,
            JsonSerializer.Serialize(new FinanceExpensePaymentRejectedToReceivableV1(id, source.CompanyId, source.Id, source.Version,
                payee, receivableAdvanceId, money.CurrencyId, money.Amount,
                FinanceEmployeeReceivables.TlEquivalent(money.CurrencyId, money.Amount), receivableOn, context.ActorId,
                decision.RejectionReason!, new FinanceReceivableTreasuryV1(source.Preparation.SourceKind, source.Preparation.TreasuryAccountId),
                source.Preparation.ExpenseItemId, null, null, null), Json));
    }

    /// <summary>
    /// FNS-D249 (1): another person's rejection of a claim's cash payment into the employee's receivable, with the lines frozen
    /// at the record (S49). Never together with the earlier rejection-reversed event of the same payment.
    /// </summary>
    internal static void ExpenseClaimPaymentRejectedToReceivable(FinanceDbContext database, FinanceContext context,
        FinanceExpenseClaimPaymentViewV1 source, Guid receivableAdvanceId, DateTimeOffset occurredAt)
    {
        if (source.Lines.Count == 0 || !source.AccountingPending || receivableAdvanceId == Guid.Empty
            || source.Status != FinanceEmployeeAdvanceMovementStatusV1.Rejected || source.DecidedBy != context.ActorId
            || source.ReversalOn is not null || source.ReceivableOn is not { } receivableOn
            || string.IsNullOrWhiteSpace(source.RejectionReason) || source.RecordedBy == context.ActorId)
            throw new InvalidOperationException("Only another person's rejection of a claim payment into the employee's receivable is published.");
        var id = Guid.NewGuid();
        // The decided payment is the aggregate's second fact (version 2); the voucher Accounting reverses names the recorded one (1).
        Add(database, context, source.Id, context.CompanyId, source.Version, occurredAt,
            FinanceFinancialMovementEventsV1.ExpenseClaimPaymentRejectedToReceivable, id,
            JsonSerializer.Serialize(new FinanceExpenseClaimPaymentRejectedToReceivableV1(id, context.CompanyId, source.Id, RecordedClaimPaymentVersion,
                source.ClaimId, source.EmployeeId, receivableAdvanceId, source.CurrencyId, source.Amount,
                FinanceEmployeeReceivables.TlEquivalent(source.CurrencyId, source.Amount), receivableOn, context.ActorId,
                source.RejectionReason!, new FinanceReceivableTreasuryV1(ExpensePaymentSourceKind.Cash, source.TreasuryAccountId),
                source.Lines), Json));
    }

    internal static void Transfer(FinanceDbContext database, FinanceContext context, CashTransferView source)
    {
        // FNS-D220: published by its recorder when the virman is recorded, whether or not it then waits for approval.
        if (source.Preparation.Kind != CashTransferKind.SameCurrency || !source.TransferConfirmed
            || source.RecordedBy != context.ActorId || source.Preparation.Rate is not null
            || source.Preparation.SourceMoney != source.Preparation.TargetMoney
            || source.Approval is { Status: not CashTransferApprovalStatusV1.Pending })
            throw new InvalidOperationException("Only a confirmed same-currency transfer is published by this contract.");
        var id = Guid.NewGuid();
        Add(database, context, source.Id, source.CompanyId, source.Version, source.RecordedAtUtc,
            FinanceFinancialMovementEventsV1.CashTransferRecorded, id,
            JsonSerializer.Serialize(new FinanceCashTransferRecordedV1(id, source), Json));
    }

    /// <summary>
    /// FNS-D220: the counter event of a rejected same-currency virman, staged in the save that books its reversal. The
    /// rejecter publishes it at the decision instant; it is the aggregate's second fact (version 2) and carries the recorded
    /// legs unchanged, so the consumer turns exactly the recorded amounts around.
    /// </summary>
    internal static void TransferRejectionReversed(FinanceDbContext database, FinanceContext context, CashTransferView source)
    {
        RequireRejected(context, source);
        if (source.Preparation.Kind != CashTransferKind.SameCurrency || source.Preparation.Rate is not null
            || source.Preparation.SourceMoney != source.Preparation.TargetMoney || source.Exchange is not null)
            throw new InvalidOperationException("Only a rejected same-currency virman's own reversal is published by this contract.");
        var id = Guid.NewGuid();
        Add(database, context, source.Id, source.CompanyId, RejectionReversalVersion, source.Approval!.DecidedAtUtc!.Value,
            FinanceFinancialMovementEventsV1.CashTransferRejectionReversed, id,
            JsonSerializer.Serialize(new FinanceCashTransferRejectionReversedV1(id, source), Json));
    }

    /// <summary>
    /// FNS-D221/D223: the counter event of a rejected currency exchange, staged in the save that books its reversal (both
    /// legs at the recorded rate and TL references, no exchange difference). An approved book value of the exchange rides
    /// along, so the consumer can turn the book value's journal around as well.
    /// </summary>
    internal static void ExchangeRejectionReversed(FinanceDbContext database, FinanceContext context, CashTransferView source,
        CashExchangeBookValueViewV1? reversedBookValue)
    {
        RequireRejected(context, source);
        if (source.Preparation.Kind != CashTransferKind.CurrencyExchange || source.Exchange is not { } exchange
            || source.Preparation.SourceMoney != exchange.SourceMoney || source.Preparation.TargetMoney != exchange.TargetMoney
            || source.Preparation.SourceMoney.CurrencyId == source.Preparation.TargetMoney.CurrencyId
            || !CashTransferExchangeCalculatorV1.HasValidTlReferences(exchange)
            || reversedBookValue is not null && (reversedBookValue.CompanyId != source.CompanyId
                || reversedBookValue.TransferId != source.Id || reversedBookValue.TransferVersion != source.Version
                || reversedBookValue.Status != CashExchangeBookValueStatusV1.Approved))
            throw new InvalidOperationException("Only a rejected exchange's own reversal is published by this contract.");
        var id = Guid.NewGuid();
        Add(database, context, source.Id, source.CompanyId, RejectionReversalVersion, source.Approval!.DecidedAtUtc!.Value,
            FinanceFinancialMovementEventsV1.CashExchangeRejectionReversed, id,
            JsonSerializer.Serialize(new FinanceCashExchangeRejectionReversedV1(id, source, reversedBookValue), Json));
    }

    private static void RequireRejected(FinanceContext context, CashTransferView source)
    {
        if (!source.TransferConfirmed || source.Approval is not
            {
                Status: CashTransferApprovalStatusV1.Rejected, DecidedBy: { } decider, DecidedAtUtc: { } decidedAt,
                RejectionReason: not null, ReversalOccurredOn: { } reversedOn,
            }
            || decider != context.ActorId || decider == source.RecordedBy || reversedOn < source.Preparation.OccurredOn)
            throw new InvalidOperationException("Only a rejected virman's own reversal is published by this contract.");
    }

    private const string RejectionReversalVersion = "2";

    internal static void Exchange(FinanceDbContext database, FinanceContext context, CashTransferView source)
    {
        RequireExchange(context, source);
        var id = Guid.NewGuid();
        Add(database, context, source.Id, source.CompanyId, source.Version, source.RecordedAtUtc,
            FinanceFinancialMovementEventsV1.CashExchangeRecorded, id,
            JsonSerializer.Serialize(new FinanceCashExchangeRecordedV1(id, source), Json));
    }

    internal static void ExchangeBookValue(FinanceDbContext database, FinanceContext context, CashTransferView source,
        CashExchangeBookValueViewV1 value)
    {
        // The checker need not be the original treasurer. The source keeps that original actor unchanged.
        RequireExchange(context with { ActorId = source.RecordedBy }, source);
        if (value.CompanyId != source.CompanyId || value.TransferId != source.Id || value.TransferVersion != source.Version
            || value.TransferSourceHash != CashExchangeBookValueServiceV1.Hash(JsonSerializer.Serialize(source, FinanceJson.CreateOptions()))
            || value.Status != CashExchangeBookValueStatusV1.Approved || value.Version != "2"
            || !CashExchangeBookValueServiceV1.TargetMatchesSource(source, value.TargetFunctionalValueTl)
            || value.DecidedBy != context.ActorId || value.PreparedBy == value.DecidedBy || value.DecidedAtUtc is null)
            throw new InvalidOperationException("An exchange book value needs its exact source and a distinct checker.");
        var id = Guid.NewGuid();
        Add(database, context, value.Id, value.CompanyId, value.Version, value.DecidedAtUtc.Value,
            FinanceFinancialMovementEventsV1.CashExchangeBookValueApproved, id,
            JsonSerializer.Serialize(new FinanceCashExchangeBookValueApprovedV1(id, source, value), Json));
    }

    private static void RequireExchange(FinanceContext context, CashTransferView source)
    {
        if (source.Preparation.Kind != CashTransferKind.CurrencyExchange || !source.TransferConfirmed
            || source.RecordedBy != context.ActorId || source.Exchange is not { } exchange
            || source.Preparation.SourceMoney != exchange.SourceMoney || source.Preparation.TargetMoney != exchange.TargetMoney
            || source.Preparation.SourceMoney.CurrencyId == source.Preparation.TargetMoney.CurrencyId
            || !CashTransferExchangeCalculatorV1.HasValidTlReferences(exchange))
            throw new InvalidOperationException("Only an actual, bound two-leg exchange is published by this contract.");
    }

    /// <summary>
    /// İP-15 3b-2 c: an employee advance cash payment, refund or the counter of a rejected one, by the recorder or the
    /// rejecter, in the same save. No journal consumer exists yet; the dispatcher counts it unrouted (visible).
    /// </summary>
    internal static void EmployeeAdvanceMovement(FinanceDbContext database, FinanceContext context, Guid employeeId,
        FinanceEmployeeAdvanceMovementViewV1 source, string eventType, DateTimeOffset occurredAt,
        FinanceEmployeeAdvanceClosingSourceV1? closingSource = null)
    {
        // FNS-D249 (e): a refund (closing) names its source, valid by kind; a payment never does.
        if (source.Kind == FinanceEmployeeAdvanceMovementKindV1.Refund ? !ClosingSourceValid(closingSource) : closingSource is not null)
            throw new InvalidOperationException("A closing employee advance event names exactly its source; a payment event names none.");
        var rejection = eventType == FinanceFinancialMovementEventsV1.EmployeeAdvanceMovementRejectionReversed;
        // FNS-D284: a payment rejected with its money kept (rejected by its decider, no reversal day; its basis names the source).
        var kept = eventType == FinanceFinancialMovementEventsV1.EmployeeAdvancePaymentRejectedMoneyKept;
        // FNS-D258: a bank movement too (its sourceKind says Bank; the event has no consumer outside Finance yet).
        if (employeeId == Guid.Empty || source.SourceKind is not (ExpensePaymentSourceKind.Cash or ExpensePaymentSourceKind.Bank)
            || (kept ? source.Status != FinanceEmployeeAdvanceMovementStatusV1.Rejected || source.Kind != FinanceEmployeeAdvanceMovementKindV1.Payment
                    || source.ReversalOn is not null || source.MoneyKept is null
                    || source.MoneyKept.Basis != (source.SourceKind == ExpensePaymentSourceKind.Cash
                        ? FinanceEmployeeAdvanceMoneyKeptBasisV1.CashPaymentRecorded : FinanceEmployeeAdvanceMoneyKeptBasisV1.BankNumberConfirmed)
                    || source.DecidedBy != context.ActorId
                : rejection ? source.Status != FinanceEmployeeAdvanceMovementStatusV1.Rejected || source.DecidedBy != context.ActorId
                    || source.ReversalOn is null || source.MoneyKept is not null || source.Kind != FinanceEmployeeAdvanceMovementKindV1.Payment
                // kural: a refund's event is written at its independent approval, by its approver.
                : source.Kind == FinanceEmployeeAdvanceMovementKindV1.Refund
                    ? eventType != FinanceFinancialMovementEventsV1.EmployeeAdvanceRefundRecorded
                        || source.Status != FinanceEmployeeAdvanceMovementStatusV1.Approved || source.DecidedBy != context.ActorId
                    : eventType != FinanceFinancialMovementEventsV1.EmployeeAdvancePaymentRecorded
                        || source.Status != FinanceEmployeeAdvanceMovementStatusV1.Pending || source.RecordedBy != context.ActorId))
            throw new InvalidOperationException("Only a recorded or rejected employee advance movement is published.");
        var id = Guid.NewGuid();
        Add(database, context, source.Id, context.CompanyId, source.Version, occurredAt, eventType, id,
            JsonSerializer.Serialize(new FinanceEmployeeAdvanceMovementEventV1(id, employeeId, source, closingSource), Json));
    }

    internal static bool ClosingSourceValid(FinanceEmployeeAdvanceClosingSourceV1? source) => source switch
    {
        { Kind: FinanceEmployeeAdvanceClosingSourceKindV1.EmployeeAdvance, PaymentId: null } => true,
        { Kind: FinanceEmployeeAdvanceClosingSourceKindV1.ClaimPayment or FinanceEmployeeAdvanceClosingSourceKindV1.ExpensePayment,
            PaymentId: { } id } => id != Guid.Empty,
        _ => false,
    };

    /// <summary>FNS-D142: a claim's cash payment by its recorder, or the counter of its rejection by the rejecter.</summary>
    internal static void ExpenseClaimPayment(FinanceDbContext database, FinanceContext context, FinanceExpenseClaimPaymentViewV1 source,
        string eventType, DateTimeOffset occurredAt)
    {
        var rejection = eventType == FinanceFinancialMovementEventsV1.ExpenseClaimPaymentRejectionReversed;
        if (source.Lines.Count == 0 || !source.AccountingPending
            || (rejection ? source.Status != FinanceEmployeeAdvanceMovementStatusV1.Rejected || source.DecidedBy != context.ActorId
                    || source.ReversalOn is null
                : eventType != FinanceFinancialMovementEventsV1.ExpenseClaimPaymentRecorded
                    || source.Status != FinanceEmployeeAdvanceMovementStatusV1.Pending || source.RecordedBy != context.ActorId))
            throw new InvalidOperationException("Only a recorded or rejected claim cash payment with its lines is published.");
        var id = Guid.NewGuid();
        Add(database, context, source.Id, context.CompanyId, source.Version, occurredAt, eventType, id,
            JsonSerializer.Serialize(new FinanceExpenseClaimPaymentEventV1(id, source), Json));
    }

    /// <summary>İP-15 3b-2 d: one claim's offset against paid advances, by its recorder (no money movement).</summary>
    internal static void EmployeeAdvanceOffset(FinanceDbContext database, FinanceContext context, FinanceEmployeeAdvanceOffsetViewV1 source,
        string sourceVersion = "1" /* FinanceEmployeeAdvanceOffsetVersions.General */)
    {
        if (source.Parts.Count == 0 || source.RecordedBy != context.ActorId || !source.AccountingPending
            || source.Parts.Any(part => !ClosingSourceValid(part.ReceivableSource)))
            throw new InvalidOperationException("Only a recorded claim offset with its parts is published.");
        var id = Guid.NewGuid();
        // FNS-D285 / inceleme (FinanceEmployeeAdvanceOffsetVersions): the general offset is the claim's version 1; its offsets
        // against the receivables of its own rejected payments are 2, 3, ... in their order.
        Add(database, context, source.ClaimId, context.CompanyId, sourceVersion, source.RecordedAtUtc,
            FinanceFinancialMovementEventsV1.EmployeeAdvanceClaimOffset, id,
            JsonSerializer.Serialize(new FinanceEmployeeAdvanceOffsetEventV1(id, source), Json));
    }

    private static void Add(FinanceDbContext database, FinanceContext context, Guid sourceId, Guid companyId,
        string sourceVersion, DateTimeOffset recordedAt, string eventType, Guid eventId, string payload)
    {
        if (sourceId == Guid.Empty || companyId == Guid.Empty || companyId != context.CompanyId
            || recordedAt == default || !long.TryParse(sourceVersion, NumberStyles.None, CultureInfo.InvariantCulture,
                out var version) || version < 1)
            throw new InvalidOperationException("A Finance event must name its exact recorded company and source version.");
        database.OutboxMessages.Add(new FinanceOutboxRow
        {
            Id = eventId, CompanyId = companyId, AggregateId = sourceId, AggregateVersion = version,
            EventType = eventType, SchemaVersion = FinanceFinancialMovementEventsV1.SchemaVersion,
            PayloadJson = payload, OccurredAtUtc = recordedAt,
            CorrelationId = context.CorrelationId, CausationId = context.CausationId
        });
    }
}
