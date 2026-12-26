using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// AG-078 extension: stages a company card event (<see cref="FinanceCompanyCardEventsV1"/>) in the card command's own unit of
/// work, so its one SaveChanges writes the spend and the event or neither. A replayed command returns before reaching this
/// writer, and the outbox key (company, event type, spend id, spend version) refuses a second row for the same fact.
/// </summary>
internal static class FinanceCompanyCardOutboxV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>A recorded spend (an expense slip or, with <paramref name="payable"/>, a supplier invoice paid by card).</summary>
    internal static void SpendRecorded(FinanceDbContext database, FinanceContext context, FinanceCompanyCardRow card,
        FinanceCompanyCardSpendRow spend, FinanceOpenItemRow? payable)
    {
        if (spend.Version != 1 || spend.Status != FinanceCompanyCardStates.SpendRecorded || spend.CardId != card.Id
            || spend.CreatedBy != context.ActorId || (spend.PayableOpenItemId is null) != (payable is null)
            || (payable is not null && payable.Id != spend.PayableOpenItemId))
            throw new InvalidOperationException("Only a card's own newly recorded spend is published.");
        Add(database, context, payable is null ? FinanceCompanyCardEventsV1.SpendRecorded : FinanceCompanyCardEventsV1.PayableSpendRecorded,
            card, spend, payable, spend.SpentOn, spend.CreatedAtUtc, null);
    }

    /// <summary>The counter of a spend: its cancellation on <paramref name="cancelledOn"/>, naming the version it cancelled.</summary>
    internal static void SpendCancelled(FinanceDbContext database, FinanceContext context, FinanceCompanyCardRow card,
        FinanceCompanyCardSpendRow spend, FinanceOpenItemRow? payable, long cancelledVersion, DateOnly cancelledOn)
    {
        if (spend.Status != FinanceCompanyCardStates.SpendCancelled || spend.Version != cancelledVersion + 1
            || spend.CardId != card.Id || spend.ClosedBy != context.ActorId || spend.ClosedAtUtc is null
            || (spend.PayableOpenItemId is null) != (payable is null) || (payable is not null && payable.Id != spend.PayableOpenItemId))
            throw new InvalidOperationException("Only a card spend's own cancellation is published as its counter.");
        Add(database, context, FinanceCompanyCardEventsV1.SpendCancelled, card, spend, payable, cancelledOn, spend.ClosedAtUtc.Value,
            Version(cancelledVersion));
    }

    private static void Add(FinanceDbContext database, FinanceContext context, string eventType, FinanceCompanyCardRow card,
        FinanceCompanyCardSpendRow spend, FinanceOpenItemRow? payable, DateOnly economicDay, DateTimeOffset recordedAtUtc,
        string? cancelsVersion)
    {
        if (spend.Id == Guid.Empty || spend.Version < 1 || context.CompanyId == Guid.Empty || spend.CompanyId != context.CompanyId
            || card.CompanyId != context.CompanyId || recordedAtUtc == default)
            throw new InvalidOperationException("A Finance event must name its exact recorded company and source version.");
        var eventId = Guid.NewGuid();
        var body = new FinanceCompanyCardSpendEventV1(eventId, context.CompanyId, FinanceCompanyCardEventsV1.SpendSourceKind, spend.Id,
            Version(spend.Version), card.Id, card.BankPartyId, card.BankCompanyAccountId,
            payable is null ? FinanceCompanyCardSpendKindV1.Expense : FinanceCompanyCardSpendKindV1.SupplierPayable,
            spend.ExpenseItemId,
            payable is null ? null : new FinanceCompanyCardPayableV1(payable.Id, payable.SourceKind, payable.SourceId, payable.PartyId,
                payable.CompanyAccountId, Version(payable.Version)),
            new MoneyText(spend.AmountText, card.CurrencyId), FinancePartyMovementOutboxV1.Tl(card.CurrencyId, spend.AmountText),
            economicDay, recordedAtUtc, context.ActorId, cancelsVersion);
        database.OutboxMessages.Add(new FinanceOutboxRow
        {
            Id = eventId, CompanyId = body.CompanyId, AggregateId = spend.Id, AggregateVersion = spend.Version,
            EventType = eventType, SchemaVersion = FinanceCompanyCardEventsV1.SchemaVersion,
            PayloadJson = JsonSerializer.Serialize(body, Json), OccurredAtUtc = recordedAtUtc,
            CorrelationId = context.CorrelationId, CausationId = context.CausationId,
        });
    }

    private static string Version(long version) => version.ToString(CultureInfo.InvariantCulture);
}
