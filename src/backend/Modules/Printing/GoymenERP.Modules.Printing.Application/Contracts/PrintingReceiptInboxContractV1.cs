using GoymenERP.BuildingBlocks.Messaging;

namespace GoymenERP.Modules.Printing.Application.Contracts;

/// <summary>
/// AG-113: the consumer's own copy of the Finance event it reads (the modules do not reference each other's code; the
/// Accounting consumers do the same). A contract test pins this copy to Finance's producer constants and payload shape.
/// The event says: a preparer successfully sent a finance record to approval and the record names its ORIGINAL bank
/// receipt (dekont) document in the vault. Nothing else — no amount, no IBAN, no party — leaves Finance.
/// </summary>
public static class PrintingReceiptInboxContractV1
{
    public const string SourceName = "finance.outbox.v1";
    public const string EventType = "finance.receipt-document.submitted-for-approval.v1";
    public const int Version = 1;
    public const string ConsumerName = "printing.receipt-auto-print";

    /// <summary>The Finance record kinds whose submission may carry a dekont. Anything else is refused as poison.</summary>
    public static readonly IReadOnlySet<string> SourceKinds = new HashSet<string>(StringComparer.Ordinal)
    {
        "finance.manual-bank-payment",
    };

    public static readonly IReadOnlyList<WorkInboxSubscriptionV1> Subscriptions =
        [new WorkInboxSubscriptionV1(SourceName, EventType, Version)];
}

/// <summary>The payload, field for field as Finance writes it (<c>FinanceReceiptDocumentSubmittedV1</c>).</summary>
public sealed record PrintingReceiptSubmittedPayloadV1(
    Guid EventId,
    Guid CompanyId,
    string SourceKind,
    Guid SourceId,
    string SourceVersion,
    Guid DocumentId,
    string DocumentVersion,
    string SubmittedBy,
    DateTimeOffset SubmittedAtUtc);
