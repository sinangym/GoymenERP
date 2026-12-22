using System.Text.Json.Serialization;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// URT-D38 (AG-042): receipt of a customer's own goods for subcontract processing (müşteri malı kabulü).
/// <list type="bullet">
/// <item>The goods stay the customer's: every label is stocked with the customer as owner and the company as keeper, outside
/// the company's stock value. A subcontract order selects only the same customer's goods (the existing ownership guards).</item>
/// <item>The customer's document number and date and the weighing ticket are mandatory by default
/// (<c>CustomerGoodsReceiptEvidenceRule</c>, the one place; relaxing it is Q-20261222-11).</item>
/// <item>A wrong line is undone by one reverse movement of the whole piece, while it still stands where it was received,
/// free and not allocated. Nothing is edited or deleted.</item>
/// </list>
/// </summary>
public static class InventoryCustomerGoodsReceiptApiV1
{
    public const string Path = "/api/v1/inventory/customer-goods-receipts";
    public const string DetailPath = Path + "/{receiptId:guid}";
    public const string ReversalPath = DetailPath + "/lines/{lineId:guid}/reversal";
    public const string RecordOperationId = "RecordInventoryCustomerGoodsReceiptV1";
    public const string ReverseOperationId = "ReverseInventoryCustomerGoodsReceiptLineV1";
    public const string ReadOperationId = "GetInventoryCustomerGoodsReceiptV1";
    public const string ListOperationId = "ListInventoryCustomerGoodsReceiptsV1";
    public const string RecordCommand = "inventory.customer-goods-receipt.record.v1";
    public const string ReverseCommand = "inventory.customer-goods-receipt.reverse.v1";

    /// <summary>The newest receipts the list returns; a fuller history is reported by <c>WindowFull</c>.</summary>
    public const int ListLimit = 50;
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RecordInventoryCustomerGoodsReceiptV1(
    [property: JsonRequired] Guid ReceiptId,
    [property: JsonRequired] Guid OwnerPartyId,
    [property: JsonRequired] Guid OwnerCompanyAccountId,
    [property: JsonRequired] Guid LocationId,
    [property: JsonRequired] DateOnly ReceivedOn,
    [property: JsonRequired] IReadOnlyList<InventoryCustomerGoodsReceiptLineRequestV1> Lines,
    string? DocumentNumber = null,
    DateOnly? DocumentDate = null,
    string? WeighingTicketNumber = null,
    string? Note = null);

/// <summary>One weighed piece with its new label code. The lot, label and line identities are the server's.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InventoryCustomerGoodsReceiptLineRequestV1(
    [property: JsonRequired] string LabelCode,
    [property: JsonRequired] Guid ProductId,
    [property: JsonRequired] string ProductVersion,
    [property: JsonRequired] string QuantityKg,
    string? HeatNumber = null,
    string? CoilNumber = null,
    int? PieceCount = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReverseInventoryCustomerGoodsReceiptLineV1(
    [property: JsonRequired] string ExpectedLabelVersion,
    [property: JsonRequired] string Reason);

/// <summary>The receipt as it stands now. Owner and location names are null when their owner cannot answer; the ids remain.</summary>
public sealed record InventoryCustomerGoodsReceiptViewV1(
    Guid ReceiptId,
    Guid CompanyId,
    Guid OwnerPartyId,
    Guid OwnerCompanyAccountId,
    string? OwnerCode,
    string? OwnerName,
    Guid LocationId,
    string? LocationCode,
    string? LocationName,
    DateOnly ReceivedOn,
    string? DocumentNumber,
    DateOnly? DocumentDate,
    string? WeighingTicketNumber,
    string? Note,
    DateTimeOffset RecordedAtUtc,
    string TotalKg,
    IReadOnlyList<InventoryCustomerGoodsReceiptLineViewV1> Lines);

/// <summary><see cref="ProductCode"/> and <see cref="ProductName"/> are the card's own at the receipt.</summary>
public sealed record InventoryCustomerGoodsReceiptLineViewV1(
    Guid LineId,
    Guid LabelId,
    string LabelCode,
    string LabelVersion,
    Guid ProductId,
    string ProductCode,
    string ProductName,
    string? HeatNumber,
    string? CoilNumber,
    string QuantityKg,
    int? PieceCount,
    InventoryCustomerGoodsReceiptReversalViewV1? Reversal);

public sealed record InventoryCustomerGoodsReceiptReversalViewV1(Guid MovementId, string Reason, DateTimeOffset ReversedAtUtc);

public sealed record InventoryCustomerGoodsReceiptSummaryV1(
    Guid ReceiptId,
    Guid OwnerPartyId,
    string? OwnerCode,
    string? OwnerName,
    DateOnly ReceivedOn,
    string? DocumentNumber,
    int LineCount,
    int ReversedLineCount,
    string TotalKg,
    DateTimeOffset RecordedAtUtc);

/// <summary>The newest receipts first; <see cref="WindowFull"/> says older ones exist.</summary>
public sealed record InventoryCustomerGoodsReceiptListV1(Guid CompanyId,
    IReadOnlyList<InventoryCustomerGoodsReceiptSummaryV1> Items, bool WindowFull);

public sealed record InventoryCustomerGoodsReceiptResultV1(InventoryCustomerGoodsReceiptViewV1 Receipt, bool IsReplay,
    string OriginalCorrelationId);

public interface IInventoryCustomerGoodsReceiptServiceV1
{
    Task<InventoryCustomerGoodsReceiptResultV1> RecordAsync(RecordInventoryCustomerGoodsReceiptV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default);

    Task<InventoryCustomerGoodsReceiptResultV1> ReverseLineAsync(Guid receiptId, Guid lineId,
        ReverseInventoryCustomerGoodsReceiptLineV1 request, InventoryCommandMetadata transport,
        CancellationToken cancellationToken = default);

    Task<InventoryCustomerGoodsReceiptViewV1> ReadAsync(Guid receiptId, CancellationToken cancellationToken = default);

    Task<InventoryCustomerGoodsReceiptListV1> ListAsync(CancellationToken cancellationToken = default);
}

public sealed class InventoryCustomerGoodsReceiptException(int status, string code,
    IReadOnlyList<InventoryFieldIssueV1>? issues = null, Exception? innerException = null) : Exception(code, innerException)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public IReadOnlyList<InventoryFieldIssueV1> Issues { get; } = issues ?? [];
}

public static class InventoryCustomerGoodsReceiptCodesV1
{
    public const string Unauthenticated = "unauthenticated";
    public const string Forbidden = "forbidden";
    public const string NotFound = "not_found";
    public const string ValidationFailed = "validation_failed";
    public const string IdempotencyConflict = "idempotency_conflict";
    public const string ReceiptConflict = "inventory_customer_receipt_conflict";
    public const string LabelCodeTaken = InventoryStoreCodes.LabelCodeTaken;
    public const string AlreadyReversed = "inventory_customer_receipt_line_already_reversed";
    public const string LabelVersionConflict = "inventory_customer_receipt_label_version_conflict";
    public const string StockChanged = "inventory_customer_receipt_stock_changed";
    public const string AllocationConflict = "inventory_customer_receipt_allocation_conflict";
    public const string ConcurrentChange = InventoryStoreCodes.ConcurrentChange;
    public const string OwnerIneligible = InventoryOpeningCodesV1.OwnerAccountIneligible;
    public const string LocationNotFound = InventoryOpeningCodesV1.LocationNotFound;
    public const string LocationInactive = InventoryOpeningCodesV1.LocationInactive;
    public const string LocationExternal = InventoryOpeningCodesV1.LocationExternal;
    public const string ProductIneligible = InventoryOpeningCodesV1.ProductIneligible;
    public const string PermissionUnregistered = InventoryOpeningCodesV1.PermissionUnregistered;
    public const string Unavailable = "inventory_customer_receipt_unavailable";
}

/// <summary>The CLOSED codes per HTTP status; an owner answer outside them is a code-less 503.</summary>
public static class InventoryCustomerGoodsReceiptHttpCodesV1
{
    public static IReadOnlySet<string> Status400Codes { get; } = Set(InventoryCustomerGoodsReceiptCodesV1.ValidationFailed,
        InventoryRuleCodes.InvalidCustomerReceipt, InventoryRuleCodes.CustomerReceiptDocumentRequired,
        InventoryRuleCodes.CustomerReceiptWeighingRequired, InventoryScaleCodes.ScaleExceeded);

    public static IReadOnlySet<string> Record409Codes { get; } = Set(InventoryCustomerGoodsReceiptCodesV1.IdempotencyConflict,
        InventoryCustomerGoodsReceiptCodesV1.ReceiptConflict, InventoryCustomerGoodsReceiptCodesV1.LabelCodeTaken,
        InventoryCustomerGoodsReceiptCodesV1.ConcurrentChange);

    public static IReadOnlySet<string> Record422Codes { get; } = Set(InventoryCustomerGoodsReceiptCodesV1.OwnerIneligible,
        InventoryCustomerGoodsReceiptCodesV1.LocationNotFound, InventoryCustomerGoodsReceiptCodesV1.LocationInactive,
        InventoryCustomerGoodsReceiptCodesV1.LocationExternal, InventoryCustomerGoodsReceiptCodesV1.ProductIneligible);

    public static IReadOnlySet<string> Reverse409Codes { get; } = Set(InventoryCustomerGoodsReceiptCodesV1.IdempotencyConflict,
        InventoryCustomerGoodsReceiptCodesV1.AlreadyReversed, InventoryCustomerGoodsReceiptCodesV1.LabelVersionConflict,
        InventoryCustomerGoodsReceiptCodesV1.StockChanged, InventoryCustomerGoodsReceiptCodesV1.AllocationConflict,
        InventoryCustomerGoodsReceiptCodesV1.ConcurrentChange);

    public static IReadOnlySet<string> Status503Codes { get; } = Set(InventoryCustomerGoodsReceiptCodesV1.PermissionUnregistered,
        InventoryCustomerGoodsReceiptCodesV1.Unavailable, InventoryOpeningCodesV1.LocationUnavailable,
        InventoryOpeningCodesV1.ProductEligibilityUnavailable, InventoryOpeningCodesV1.OwnerAccountUnavailable,
        InventoryScaleCodes.ProfileUnusable, "settings_provider_unavailable", SettingsPrerequisiteCodesV1.UnitProfileNotFound,
        "settings_profile_invalid", "settings_access_denied", "settings_decimal_invalid", "settings_decimal_scale_exceeded");

    private static IReadOnlySet<string> Set(params string[] codes) => codes.ToHashSet(StringComparer.Ordinal);
}
