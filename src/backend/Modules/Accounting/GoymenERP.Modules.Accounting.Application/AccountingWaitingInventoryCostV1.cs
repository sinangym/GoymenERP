using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>What offering one held sales cost gave: its cost proposals, or the reason it still waits for.</summary>
public sealed record AccountingWaitingInventoryCostAnswerV1(bool Proposed, string ReasonCode);

/// <summary>
/// The sales whose stock cost is not known yet. Such a sale is held with its original event, so its delivery ends and the sales behind it
/// are not held back. No amount, zero or current average is written for it.
/// </summary>
public interface IAccountingWaitingInventoryCostStoreV1
{
    /// <summary>Offers the held event again. Null when this id is no sale of the resolved company that waits for its cost.</summary>
    Task<AccountingWaitingInventoryCostAnswerV1?> OfferAsync(Guid sourceDocumentId, CancellationToken cancellationToken = default);
}

/// <summary>The keys Accounting reads of Inventory's event that a shipment's cost is complete (provisional field list, not merged yet).</summary>
public sealed record AccountingShipmentCostCompletedEventV1(Guid EventId, Guid CompanyId, Guid ShipmentId, Guid MovementId);

public static class AccountingWaitingInventoryCostV1
{
    public const string DocumentKind = "sales-cost";
    public const string CostUnavailable = "sales_cost_original_tl_unavailable";
    public const string Proposed = "sales_cost_proposed";

    /// <summary>
    /// Subscribed by the cost consumer. The host refuses to start for an event its source does not declare, so this line and
    /// Inventory's declaration of the event enter in the same merge.
    /// </summary>
    public const string ShipmentCostCompletedEventType = "inventory.shipment-cost.completed.v1";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>One finalised invoice version waits once, whichever delivery brings it.</summary>
    public static Guid DocumentId(Guid invoiceId, long version) => AccountingFinanceMovementVoucherPlanV1.DocumentId(
        DocumentKind, invoiceId, version.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public static string Freeze(WorkInboxEventV1 envelope) => JsonSerializer.Serialize(envelope, Json);

    /// <summary>Null when the held content is unreadable, another company's or not a finalised sale.</summary>
    public static WorkInboxEventV1? Thaw(string? json, Guid companyId)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<WorkInboxEventV1>(json, Json) is { } envelope && envelope.CompanyId == companyId
                && envelope.SourceName == AccountingInventoryCostInboxV1.SalesSourceName
                && envelope.EventType == AccountingInventoryCostInboxV1.SalesEventType ? envelope : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static AccountingSalesInvoiceFinalizedEventV1 ReadSale(WorkInboxEventV1 envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var sale = Read<AccountingSalesInvoiceFinalizedEventV1>(envelope, "sales_cost_source_invalid");
        return sale.CompanyId == envelope.CompanyId && sale.InvoiceId != Guid.Empty && sale.Version > 0
            && Guid.TryParse(sale.FinalizedBy, out var actor) && actor != Guid.Empty ? sale
            : throw AccountingInventoryCostSourceValidationV1.Invalid("sales_cost_source_invalid");
    }

    public static AccountingShipmentCostCompletedEventV1 ReadCompleted(WorkInboxEventV1 envelope, Guid companyId)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.CompanyId != companyId)
        {
            throw AccountingInventoryCostSourceValidationV1.Invalid("company_context_mismatch");
        }

        if (envelope.SourceName != AccountingInventoryCostInboxV1.InventorySourceName || envelope.Version != 1
            || envelope.EventType != ShipmentCostCompletedEventType)
        {
            throw AccountingInventoryCostSourceValidationV1.Invalid("unsupported_event");
        }

        var completed = Read<AccountingShipmentCostCompletedEventV1>(envelope, "shipment_cost_completed_invalid");
        return completed.EventId == envelope.EventId && completed.EventId != Guid.Empty && completed.CompanyId == companyId
            && completed.ShipmentId != Guid.Empty && completed.MovementId != Guid.Empty ? completed
            : throw AccountingInventoryCostSourceValidationV1.Invalid("shipment_cost_completed_invalid");
    }

    private static T Read<T>(WorkInboxEventV1 envelope, string code)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(envelope.PayloadJson, Json) ?? throw AccountingInventoryCostSourceValidationV1.Invalid(code);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw AccountingInventoryCostSourceValidationV1.Invalid(code);
        }
    }
}
