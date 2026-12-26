using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

// AG-067 (KLN-D6, D8, D10, D14, D17; SAT-D288..D294): the Accounting side of a finalised customer return invoice. It is its own
// source document with its own kind and key, never a new version of the original sales invoice, so a partial return yields one
// draft for the returned amounts and leaves the original voucher untouched.
// The host composes the subscription (dispatch itself stays closed); until Sales publishes the lines every event waits visibly.

/// <summary>The Accounting side of <c>sales.return-invoice.finalized.v1</c> (consumer name, source, event type, document identity).</summary>
public static class AccountingSalesReturnInvoiceFinalizedInboxV1
{
    public const string ConsumerName = "accounting.sales-return-invoice-journal";

    /// <summary>The Sales outbox source name; must equal SalesOutboxContractV1.SourceName.</summary>
    public const string SourceName = "sales";
    public const string EventType = "sales.return-invoice.finalized.v1";
    public const int Version = 1;

    public static IReadOnlyList<WorkInboxSubscriptionV1> Subscriptions { get; } =
    [
        new(SourceName, EventType, Version),
    ];

    /// <summary>The consumer's own caller identity; not a grantable permission name.</summary>
    public const string ActorId = "inbox." + ConsumerName;

    /// <summary>The audit envelope's permission field for this caller; it names the consumer, outside the grantable names.</summary>
    public const string AuditPermissionCode = ActorId;

    /// <summary>The source document kind of a finalised customer return invoice.</summary>
    public const string DocumentKind = AccountingSourceDocumentKindsV1.SalesReturnInvoice;

    /// <summary>One finalised return version has one key, so a second delivery can only replay the first answer.</summary>
    public static string DocumentKey(Guid customerReturnId, long finalizedVersion) =>
        AccountingSourceDocumentKindsV1.SalesReturnInvoiceKey(customerReturnId, finalizedVersion);
}

/// <summary>
/// One return line with the return calculator's frozen amounts (SAT-D289, SAT-D292). Sales publishes no export scenario today, so
/// <paramref name="IsExport"/> is unknown (null); an explicit export is never booked as a domestic return.
/// </summary>
public sealed record AccountingSalesReturnInvoiceFinalizedLineV1(
    int LineNo,
    string? ItemType,
    decimal? VatPercent,
    decimal? Net,
    decimal? Vat,
    decimal? Withholding,
    decimal? FunctionalNet,
    decimal? FunctionalVat,
    decimal? FunctionalWithholding,
    bool? IsExport = null);

/// <summary>
/// The keys of <c>sales.return-invoice.finalized.v1</c> Accounting reads. <see cref="Lines"/> is not published by Sales yet: without
/// the VAT rate of each line the VAT account cannot be selected, so such an event waits visibly and is never posted from totals.
/// </summary>
public sealed record AccountingSalesReturnInvoiceFinalizedEventV1(
    Guid CustomerReturnId,
    Guid CompanyId,
    long Version,
    Guid OriginalInvoiceId,
    string? CustomerDocumentNo,
    DateOnly? CustomerDocumentDate,
    Guid PartyId,
    Guid CurrencyId,
    decimal? Rate,
    decimal? Net,
    decimal? Vat,
    decimal? Withholding,
    decimal? LineTotal,
    decimal? FunctionalNet,
    decimal? FunctionalVat,
    decimal? FunctionalWithholding,
    decimal? FunctionalLineTotal,
    string? FinalizedBy,
    IReadOnlyList<AccountingSalesReturnInvoiceFinalizedLineV1?>? Lines = null);
