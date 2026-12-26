using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

/// <summary>
/// SAT-D319/SAT-D323: the keys Accounting reads of Inventory's valued weighing-difference entry (provisional field list, 52662 is not
/// merged yet). The event exists only once the value is known. The exact ratio is the money; its display amounts may be null and are not read.
/// </summary>
public sealed record AccountingWeighingDifferenceValuedEventV1(Guid EventId, Guid CompanyId, Guid EntryMovementId, int EntryMovementLineNumber,
    long EntryVersion, Guid ShipmentId, Guid ProductId, Guid LabelId, decimal QuantityKg, AccountingInventoryCostRatioV1? UnitCostRatio,
    AccountingInventoryCostRatioV1? AmountRatio, Guid CurrencyId, DateOnly SaleDate, string? RecordedBy);

/// <summary>The same entry taken back with its shipment, on its own day. It never carries an amount to post: the original voucher does.</summary>
public sealed record AccountingWeighingDifferenceReversedEventV1(Guid EventId, Guid CompanyId, Guid EntryMovementId, int EntryMovementLineNumber,
    long EntryVersion, Guid OriginalEventId, Guid ReversalMovementId, Guid ShipmentId, decimal QuantityKg, Guid CurrencyId, DateOnly ReversedOn,
    string? ReversedBy);

/// <summary>Validates the envelope and decodes the payload; every refusal is permanent and nothing missing is guessed.</summary>
public static class AccountingWeighingDifferenceEventsV1
{
    public const string SourceName = AccountingInventoryCostInboxV1.InventorySourceName;
    public const string Valued = "inventory.weighing-difference-entry.valued.v1";
    public const string Reversed = "inventory.weighing-difference-entry.reversed.v1";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public static AccountingWeighingDifferenceValuedEventV1 ReadValued(WorkInboxEventV1 inboxEvent, ICompanyContext companyContext)
    {
        var entry = Decode<AccountingWeighingDifferenceValuedEventV1>(inboxEvent, companyContext, Valued);
        if (!IsEntry(entry.EventId, entry.CompanyId, entry.EntryMovementId, entry.EntryMovementLineNumber, entry.EntryVersion, entry.ShipmentId,
                entry.QuantityKg, entry.CurrencyId, inboxEvent)
            || entry.ProductId == Guid.Empty || entry.LabelId == Guid.Empty || entry.SaleDate == default || !IsUser(entry.RecordedBy)
            || !AccountingInventoryCostAmountsV1.TryRead(entry.UnitCostRatio, out var unit, out _) || unit.Sign <= 0
            || !AccountingInventoryCostAmountsV1.TryRead(entry.AmountRatio, out _, out _)
            || AccountingInventoryCostAmountsV1.Multiply(entry.UnitCostRatio!, AccountingInventoryCostAmountsV1.FromDecimal(entry.QuantityKg))
                != entry.AmountRatio)
        {
            throw Poison("invalid_payload", "Kantar farkı olayı kimlik, satır, miktar, satış günü ve kesin değerini tutarlı taşımalıdır.");
        }

        return entry;
    }

    public static AccountingWeighingDifferenceReversedEventV1 ReadReversed(WorkInboxEventV1 inboxEvent, ICompanyContext companyContext)
    {
        var entry = Decode<AccountingWeighingDifferenceReversedEventV1>(inboxEvent, companyContext, Reversed);
        if (!IsEntry(entry.EventId, entry.CompanyId, entry.EntryMovementId, entry.EntryMovementLineNumber, entry.EntryVersion, entry.ShipmentId,
                entry.QuantityKg, entry.CurrencyId, inboxEvent)
            || entry.OriginalEventId == Guid.Empty || entry.OriginalEventId == entry.EventId || entry.ReversalMovementId == Guid.Empty
            || entry.ReversalMovementId == entry.EntryMovementId || entry.ReversedOn == default || !IsUser(entry.ReversedBy))
        {
            throw Poison("invalid_payload", "Kantar farkı ters olayı asıl olayını, ters hareketini ve gününü tutarlı taşımalıdır.");
        }

        return entry;
    }

    private static T Decode<T>(WorkInboxEventV1 inboxEvent, ICompanyContext companyContext, string eventType)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(inboxEvent);
        ArgumentNullException.ThrowIfNull(companyContext);
        if (inboxEvent.SourceName != SourceName || inboxEvent.EventType != eventType || inboxEvent.Version != 1)
        {
            throw Poison("unsupported_event", "Muhasebe bu kaynağın bu olay türünü ya da sürümünü dinlemiyor.");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || inboxEvent.CompanyId != companyContext.CompanyId)
        {
            throw Poison("company_context_mismatch", "Olayın şirketi etkin şirket bağlamıyla aynı değil.");
        }

        try
        {
            return JsonSerializer.Deserialize<T>(inboxEvent.PayloadJson, Json) ?? throw Poison("invalid_payload", "Olay içeriği boş.");
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw Poison("invalid_payload", "Olay içeriği okunamadı.");
        }
    }

    private static bool IsEntry(Guid eventId, Guid companyId, Guid movementId, int line, long version, Guid shipmentId, decimal quantityKg,
        Guid currencyId, WorkInboxEventV1 inboxEvent) =>
        eventId != Guid.Empty && eventId == inboxEvent.EventId && companyId == inboxEvent.CompanyId && movementId != Guid.Empty && line > 0
        && version > 0 && shipmentId != Guid.Empty && quantityKg > 0m && currencyId != Guid.Empty;

    /// <summary>Inventory writes the session's user id as text and promises no format, so only a missing one is refused.</summary>
    private static bool IsUser(string? text) => !string.IsNullOrWhiteSpace(text);

    private static OutboxPermanentFailureException Poison(string code, string message) => new(code, message);
}
