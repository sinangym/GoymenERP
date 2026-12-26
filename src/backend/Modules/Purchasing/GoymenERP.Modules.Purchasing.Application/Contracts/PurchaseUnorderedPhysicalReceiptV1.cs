using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>One entire recorded occurrence line. Quantity and source identities come only from its immutable owner.
/// MeasuredQuantityKg is the separately declared actual measurement, never an inferred conversion or a price.
/// URT-D128: CostClass is the class the user picked, absent when not picked; a receipt outside kilograms takes none.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RecordPurchaseUnorderedPhysicalReceiptV1(Guid ReceiptId, string ExpectedAcceptanceVersion,
    Guid LotId, Guid LabelId, string LabelCode, string? HeatNumber, string? CoilNumber, Guid LocationId,
    Guid MovementId, string? MeasuredQuantityKg, int? PieceCount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BaseQuantity = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CostClass = null);

public sealed record PurchaseUnorderedPhysicalStockResultV1(Guid CompanyId, Guid ReceiptId, Guid AcceptanceId,
    Guid AcceptanceLineId, string AcceptanceVersion, Guid ProductId, string ProductVersion, Guid UnitId,
    Guid UnitProfileId, long UnitProfileVersion, string AcceptedQuantity, DateOnly BusinessDate, DateTimeOffset OccurredAtUtc,
    Guid LotId, Guid LabelId, string LabelVersion, Guid MovementId, string? QuantityKg, int? PieceCount,
    string OriginalCorrelationId, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BaseQuantity = null);

/// <summary>Physical receipt only. Cost remains unvalued/pending; this is no invoice, approval, payable or payment.</summary>
public sealed record PurchaseUnorderedPhysicalReceiptRecordV1(PurchaseUnorderedAcceptanceRecordV1 Occurrence,
    RecordPurchaseUnorderedPhysicalReceiptV1 Physical, PurchaseUnorderedPhysicalStockResultV1 Stock,
    string RecordedBy, DateTimeOffset RecordedAtUtc);
public sealed record PurchaseUnorderedPhysicalReceiptWriteV1(PurchaseUnorderedPhysicalReceiptRecordV1 Record,
    bool IsReplay, string OriginalCorrelationId);

public sealed record PurchaseUnorderedPhysicalBaseUnitV1(Guid UnitId, Guid UnitProfileId, long UnitProfileVersion, int Scale);
public sealed record PurchaseUnorderedPhysicalReceiptOptionsV1(PurchaseUnorderedAcceptanceRecordV1 Occurrence,
    IReadOnlyList<PurchaseReceiptLocationV1> Locations, bool SearchWindowFull,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PurchaseUnorderedPhysicalBaseUnitV1? BaseUnit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PurchaseUnorderedPhysicalReceiptRecordV1? ExistingReceipt = null);

public interface IPurchaseUnorderedPhysicalReceiptServiceV1
{
    Task<PurchaseUnorderedPhysicalReceiptOptionsV1> GetOptionsAsync(Guid acceptanceId, Guid acceptanceLineId, CancellationToken cancellationToken = default);
    Task<PurchaseUnorderedPhysicalReceiptWriteV1> RecordAsync(Guid acceptanceId, Guid acceptanceLineId,
        RecordPurchaseUnorderedPhysicalReceiptV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
}

public static class PurchaseUnorderedPhysicalReceiptContractV1
{
    public const string Command = "purchasing.unordered-physical-receipt.record.v1";
    public const int DownDataGuard = 52371;
    public const int ReceiptDataGuard = 52370;
    public static bool Valid(RecordPurchaseUnorderedPhysicalReceiptV1? value) => value is not null
        && value.ReceiptId != Guid.Empty && Version(value.ExpectedAcceptanceVersion)
        && value.LotId != Guid.Empty && value.LabelId != Guid.Empty && value.LocationId != Guid.Empty && value.MovementId != Guid.Empty
        && Text(value.LabelCode, 64) && Optional(value.HeatNumber) && Optional(value.CoilNumber)
        && (value.BaseQuantity is not null
            ? value.MeasuredQuantityKg is null && value.PieceCount is null && value.CostClass is null
                && PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(value.BaseQuantity, false, out _)
            : PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(value.MeasuredQuantityKg, false, out _)
                && (value.PieceCount is null or > 0) && PurchaseReceiptCostClassV1.Valid(value.CostClass));
    public static string Hash(Guid acceptanceId, Guid acceptanceLineId, RecordPurchaseUnorderedPhysicalReceiptV1 request) =>
        Sha(JsonSerializer.Serialize(new { acceptanceId, acceptanceLineId, request }, PurchasingJson.Options));
    public static string Sha(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    private static bool Version(string? value) => long.TryParse(value, System.Globalization.NumberStyles.None,
        System.Globalization.CultureInfo.InvariantCulture, out var version) && version > 0
        && value == version.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static bool Text(string? value, int maximum) => !string.IsNullOrWhiteSpace(value) && value == value.Trim() && value.Length <= maximum;
    private static bool Optional(string? value) => value is null || Text(value, 64);
}
