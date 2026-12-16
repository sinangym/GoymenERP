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

    internal static void Transfer(FinanceDbContext database, FinanceContext context, CashTransferView source)
    {
        if (source.Preparation.Kind != CashTransferKind.SameCurrency || !source.TransferConfirmed
            || source.RecordedBy != context.ActorId || source.Preparation.Rate is not null
            || source.Preparation.SourceMoney != source.Preparation.TargetMoney)
            throw new InvalidOperationException("Only a confirmed same-currency transfer is published by this contract.");
        var id = Guid.NewGuid();
        Add(database, context, source.Id, source.CompanyId, source.Version, source.RecordedAtUtc,
            FinanceFinancialMovementEventsV1.CashTransferRecorded, id,
            JsonSerializer.Serialize(new FinanceCashTransferRecordedV1(id, source), Json));
    }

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
