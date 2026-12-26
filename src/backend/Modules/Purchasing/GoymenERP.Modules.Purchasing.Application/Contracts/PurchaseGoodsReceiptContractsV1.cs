using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// Two measured facts, never a client conversion. Company, unit, owner, custodian, documents and block are server facts. AG-177:
/// <see cref="DeliverySliceId"/> and <see cref="DeliveryScheduleVersion"/> are the delivery slice the user chose, both or neither; a
/// receipt without them is measured against the order line's open remainder. AG-020 / KIM-D128: <see cref="PieceCount"/> is the
/// count the user made of a KILOGRAM line's delivery, needed when the product card has the ADET unit and never derived from the
/// kilograms; a piece line's <see cref="AcceptedQuantity"/> already is its count, so it sends none. URT-D128:
/// <see cref="CostClass"/> is the class the user picked (<see cref="PurchaseReceiptCostClassV1"/>), absent when not picked.
/// </summary>
public sealed record RecordPurchaseGoodsReceiptV1(
    string ExpectedPurchaseOrderVersion, string ExpectedProductVersion, Guid AcceptanceId,
    string AcceptedQuantity, string MeasuredQuantityKg, Guid LocationId,
    Guid LotId, Guid LabelId, string LabelCode, string? HeatNumber, string? CoilNumber,
    Guid MovementId, DateTimeOffset OccurredAtUtc,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Guid? DeliverySliceId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? DeliveryScheduleVersion = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    int? PieceCount = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? CostClass = null);

public sealed record PurchaseGoodsReceiptViewV1(
    Guid CompanyId, Guid AcceptanceId, Guid PurchaseOrderId, Guid PurchaseOrderLineId, string PurchaseOrderVersion,
    Guid ProductId, string ProductVersion, Guid UnitId, string AcceptedQuantity, string RemainingQuantity,
    Guid LotId, Guid LabelId, string LabelCode, string LabelVersion, Guid MovementId, Guid LocationId,
    string MeasuredQuantityKg, string InitialBlock, DateTimeOffset OccurredAtUtc)
{
    /// <summary>
    /// AG-020 / KIM-D128: the counted pieces a KILOGRAM line's label was received with, as Inventory's original receipt row holds
    /// them; absent for a receipt without a count (a card without the ADET unit, or a receipt older than the count) and on a piece
    /// line, whose accepted quantity is its count.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PieceCount { get; init; }

    /// <summary>URT-D128: the class picked at this receipt; absent when none was. A later correction of the class is Inventory's.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CostClass { get; init; }
}

public sealed record PurchaseGoodsReceiptResponseV1(PurchaseGoodsReceiptViewV1 Receipt, bool IsReplay, string OriginalCorrelationId)
{
    /// <summary>
    /// KLN-D94 (SINAN-CEVAP 34): future supply allocations of the received line that this receipt could not link to its label
    /// and that Inventory therefore released in full (<c>acceptance-link-failed</c>). The receipt itself stands; this list only
    /// tells the receiving user which Sales reservations were dropped. KLN-D110 (2): after a link failure every allocation still
    /// Active on the received line is released whole too and listed with the same failure code. A replay answers Inventory's
    /// stored conversion list (the KLN-D110 sweep is not repeated or re-listed on replay). Empty when nothing was released.
    /// </summary>
    public IReadOnlyList<PurchaseReceiptFutureSupplyReleaseV1> FutureSupplyReleases { get; init; } = [];

    /// <summary>
    /// AK-3 (BS-16/BS-17, golden TA4): on a piece-unit line, how the weighed kilograms compare with the theoretical kilograms
    /// (accepted pieces × the line's recorded kg per piece). Information and warning only — the receipt stands and its cost is
    /// computed from the weighed kilograms. AG-020 / KIM-D128: a kilogram line whose pieces were counted carries it too, with the
    /// Product owner's kg per piece at the receipt; null when no count was taken or the card gives no kg per piece.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PurchaseGoodsReceiptPieceKilogramsV1? PieceKilograms { get; init; }

    /// <summary>
    /// AG-177 (ALS-D114): the receipt against what was expected, as recorded with it; <c>Warning</c> is shown to the user, the receipt
    /// stands. Absent for a receipt older than AG-177.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PurchaseReceiptOverdeliveryV1? Overdelivery { get; init; }
}

/// <summary>
/// AK-3: one piece receipt's kilograms. <see cref="TheoreticalQuantityKg"/> = <see cref="PieceCount"/> × <see cref="KilogramsPerUnit"/>
/// (three decimals, URN-D9); <see cref="DifferenceKg"/> = weighed − theoretical (signed); <see cref="VarianceOutcome"/> is
/// <c>GoodsReceiptKgVarianceOutcome</c>'s name against the Ayarlar tolerance (<see cref="TolerancePercent"/>, null = not set).
/// </summary>
public sealed record PurchaseGoodsReceiptPieceKilogramsV1(int PieceCount, string KilogramsPerUnit, string TheoreticalQuantityKg,
    string MeasuredQuantityKg, string DifferenceKg, string VarianceOutcome, string? TolerancePercent);

/// <summary>
/// KLN-D94: one future supply allocation released at goods receipt because its label link failed. <see cref="ReleasedQuantity"/>
/// is the WHOLE remainder Inventory released (purchase unit), not only this receipt's share (Q34.8). <see cref="FailureCode"/>
/// is one of <see cref="PurchaseReceiptFutureSupplyReleaseCodesV1"/>; the user text is localized by the client.
/// </summary>
public sealed record PurchaseReceiptFutureSupplyReleaseV1(Guid FutureAllocationId, string ReleasedQuantity, string FailureCode);

/// <summary>The link failure codes Inventory reports for a released future allocation (F-017 STOK §3.5).</summary>
public static class PurchaseReceiptFutureSupplyReleaseCodesV1
{
    public const string LabelBlocked = "label-blocked";
    public const string UnitConversionUnavailable = "unit-conversion-unavailable";
    public const string DemandNotApproved = "demand-not-approved";
    public const string ProductMismatch = "product-mismatch";
    public const string InsufficientLabelQuantity = "insufficient-label-quantity";
    public const string OwnerNotCompany = "owner-not-company";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        LabelBlocked, UnitConversionUnavailable, DemandNotApproved, ProductMismatch, InsufficientLabelQuantity, OwnerNotCompany,
    };
}
public sealed record PurchaseGoodsReceiptDetailV1(PurchaseGoodsReceiptViewV1 Receipt);
public sealed record PurchaseGoodsReceiptPageV1(IReadOnlyList<PurchaseGoodsReceiptViewV1> Items, bool SearchWindowFull);
public sealed record PurchaseReceiptLocationV1(Guid LocationId, string LocationCode, string LocationName, string SiteName);
public sealed record PurchaseReceiptSourceV1(Guid CompanyId, Guid PurchaseOrderId, Guid PurchaseOrderLineId,
    string PurchaseOrderVersion, Guid ProductId, string ProductVersion, Guid UnitId, DateOnly EffectiveOn)
{
    /// <summary>Purchasing-owned internal routing fact; resolved from the order aggregate, never from browser input.</summary>
    [JsonIgnore]
    public Guid PurchaseOrderGeneralLineId { get; init; }
}
public sealed record PurchaseGoodsReceiptOptionsV1(PurchaseReceiptSourceV1 Source,
    IReadOnlyList<PurchaseReceiptLocationV1> Locations, bool SearchWindowFull)
{
    /// <summary>STK-S18: advisory Inventory owner measurement, not a reservation or a promise of receipt conversion.</summary>
    public PurchaseReceiptFutureSupplySummaryV1? FutureSupply { get; init; }

    /// <summary>AG-177: the current schedule's slices the user may link the receipt to; none is ever preselected. Absent without a schedule.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PurchaseReceiptDeliverySliceOptionV1>? DeliverySlices { get; init; }

    /// <summary>
    /// AG-177: the kind of the order line's unit — <c>Kilogram</c>, <c>Piece</c> or <c>Measure</c> — so a delivery that needs the
    /// overdelivery approval is sent on as a one-label bulk receipt in the right shape and the screen never guesses the unit.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LineUnitKind { get; init; }

    /// <summary>
    /// AG-020 / KIM-D128: on a kilogram line, whether the receipt must also name its pieces (the product card has the ADET unit).
    /// Absent on every other line.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? PieceCountRequired { get; init; }
}

public sealed record PurchaseReceiptFutureSupplySummaryV1(Guid CompanyId, Guid PurchaseOrderId,
    Guid PurchaseOrderGeneralLineId, Guid UnitId, string ActiveAllocatedQuantity);

public interface IPurchaseGoodsReceiptServiceV1
{
    Task<PurchaseGoodsReceiptResponseV1> RecordGoodsReceiptAsync(Guid orderId, Guid lineId, RecordPurchaseGoodsReceiptV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<PurchaseGoodsReceiptOptionsV1> GetGoodsReceiptOptionsAsync(Guid orderId, Guid lineId, CancellationToken cancellationToken = default);
    Task<PurchaseGoodsReceiptDetailV1> GetGoodsReceiptAsync(Guid orderId, Guid acceptanceId,
        CancellationToken cancellationToken = default);
    Task<PurchaseGoodsReceiptPageV1> GetGoodsReceiptsAsync(Guid orderId, int limit = 100, CancellationToken cancellationToken = default);
}

public static class PurchaseGoodsReceiptApiV1
{
    public const string RecordPath = PurchasingApiV1.OrderDetailPath + "/lines/{lineId}/goods-receipts";
    public const string OptionsPath = PurchasingApiV1.OrderDetailPath + "/lines/{lineId}/goods-receipt-options";
    public const string ReceiptsPath = PurchasingApiV1.OrderDetailPath + "/goods-receipts";
    public const string ReceiptDetailPath = ReceiptsPath + "/{acceptanceId}";
    public const string InitialBlock = "Free";
}

public static class PurchaseGoodsReceiptCodesV1
{
    /// <summary>AK-3 (SAT-D437, fail-closed): a piece line has no recorded theoretical kg per piece, so it takes no receipt (409).</summary>
    public const string TheoreticalKilogramsMissing = "purchasing_receipt_theoretical_kilograms_missing";

    /// <summary>AK-3 (KLN-D119): a piece line's accepted quantity is not a whole piece count Inventory can hold (400).</summary>
    public const string PieceCountInvalid = "purchasing_receipt_piece_count_invalid";

    /// <summary>AG-020 / KIM-D128: the card has the ADET unit, so a kilogram line's delivery names its counted pieces (400).</summary>
    public const string PieceCountRequired = "purchasing_receipt_piece_count_required";

    /// <summary>AG-020 / KIM-D128: a separate piece count on a line or card that takes none (400); it is never silently dropped.</summary>
    public const string PieceCountNotExpected = "purchasing_receipt_piece_count_not_expected";

    /// <summary>URT-D128: a class was picked but this installation cannot store it yet, so nothing is received (422).</summary>
    public const string CostClassUnavailable = "purchasing_receipt_cost_class_unavailable";

    public const string Unavailable = "purchasing_goods_receipt_unavailable";
    public const string DocumentSourceUnavailable = "purchasing_receipt_document_source_unavailable";
    public const string SourceInvalid = "purchasing_goods_receipt_source_invalid";
}

/// <summary>
/// Sinan #66/5829412526 explicitly defers mandatory receipt documents. This is an accepted
/// NEW-receipt policy, not a fallback for an unavailable source. Delivery-note/weighbridge-ticket
/// images or PDFs are optional; attachment storage/security remains with its existing owner.
/// Future activation needs an accepted policy/source change, never a rewrite of stored receipts.
/// </summary>
public static class PurchaseGoodsReceiptDocumentPolicyV1
{
    public const bool MandatoryDocumentsEnabled = false;
    public static IReadOnlyList<string> RequiredForNewReceipt { get; } = Array.Empty<string>();
}

/// <summary>
/// Host owns ONE transaction/connection. Both existing participants borrow it, Purchasing first, Inventory
/// second with Purchasing's returned post-stage order version. Invoke beforeCommit AFTER every stage/read,
/// immediately before sole commit. Any throw rolls back all rows/audits/outbox and disposes participants,
/// clears pending tracked/audit state; no implicit callback retry and no local DB provisioning.
/// </summary>
public interface IPurchaseGoodsReceiptTransactionV1
{
    Task<T> ExecuteAsync<T>(Guid companyId, PurchaseGoodsReceiptTargetV1 target, Guid acceptanceId,
        PurchasingWriteEnvelope envelope, Func<IPurchaseGoodsReceiptParticipantsV1, CancellationToken, Task<T>> operation,
        Func<CancellationToken, Task> beforeCommit, CancellationToken cancellationToken = default);
}

/// <summary>
/// Server-authorized receipt intent. The host resolves its general line from Purchasing's owner participant, pre-reads its
/// active Inventory demand set, locks every Sales line ascending and then every purchase general line ascending, and re-reads
/// the set before invoking the business callback ONCE. An expanding set retries only this read/lock preparation in a fresh
/// transaction. The expected version is checked by the existing acceptance stage, never used to block an immutable replay.
/// </summary>
public sealed record PurchaseGoodsReceiptTargetV1(Guid PurchaseOrderId, Guid PurchaseOrderLineId,
    string ExpectedPurchaseOrderVersion);

public interface IPurchaseGoodsReceiptParticipantsV1
{
    /// <summary>
    /// Inventory-owned same-key/actor/acceptance lookup in THIS borrowed transaction; null only for a new
    /// attempt. Reconstruct from immutable original rows, never mutable Product/Settings/location masters.
    /// Different actor/target under the key is a non-disclosing idempotency conflict. This read grants nothing.
    /// </summary>
    Task<PurchaseReceiptStockRequestV1?> ReadOriginalAsync(Guid acceptanceId, PurchasingWriteEnvelope envelope, CancellationToken cancellationToken);

    /// <summary>
    /// First attempts only. Resolve authorized location/owner/custodian from ACCEPTED owner sources.
    /// Under Sinan #66/5829412526, mandatory documents are deferred: do not query an unavailable document
    /// policy or throw DocumentSourceUnavailable for that deferral. The service supplies the accepted
    /// new-receipt document policy. Missing position facts still refuse and roll back both participants.
    /// </summary>
    Task<PurchaseReceiptFactsV1> ResolveFirstAsync(PurchaseReceiptSourceV1 source, Guid locationId, CancellationToken cancellationToken);

    Task<PurchaseAcceptanceStageResultV1> StagePurchaseAsync(PurchaseAcceptanceStageRequestV1 request,
        PurchasingWriteEnvelope envelope, CancellationToken cancellationToken);
    Task<PurchaseReceiptStockResultV1> StageInventoryAsync(PurchaseReceiptStockRequestV1 request,
        PurchasingWriteEnvelope envelope, CancellationToken cancellationToken);
}

/// <summary>Owner reads only; central adapts Organization's named location selector and Inventory's immutable receipt projection.</summary>
public interface IPurchaseGoodsReceiptReadsV1
{
    Task<PurchaseGoodsReceiptOptionsV1> GetOptionsAsync(PurchaseReceiptSourceV1 source, CancellationToken cancellationToken);
    Task<PurchaseGoodsReceiptViewV1?> GetReceiptAsync(Guid orderId, Guid acceptanceId, CancellationToken cancellationToken);
}

// The optional legacy member preserves adapter source compatibility. It does not override the
// accepted new-receipt policy; only ReadOriginalAsync supplies immutable historical requirements.
public sealed record PurchaseReceiptFactsV1(Guid CompanyId, Guid ProductId, string ProductVersion, Guid LocationId,
    string OwnerKind, Guid OwnerId, string CustodianKind, Guid CustodianId, IReadOnlyList<string>? RequiredDocuments = null);

/// <summary>Server-only Inventory adapter DTO. New receipts default to Free; replay adapters preserve the immutable original block.</summary>
public sealed record PurchaseReceiptStockRequestV1(Guid CompanyId, Guid AcceptanceId, Guid PurchaseOrderId, Guid PurchaseOrderLineId,
    string PurchaseOrderVersionAfter, Guid ProductId, string ExpectedProductVersion, Guid PurchaseUnitId,
    Guid LotId, Guid LabelId, string LabelCode, string? HeatNumber, string? CoilNumber, IReadOnlyList<string> RequiredDocuments,
    string OwnerKind, Guid OwnerId, string CustodianKind, Guid CustodianId, Guid LocationId,
    Guid MovementId, string QuantityKg, DateTimeOffset OccurredAtUtc)
{
    // Sinan #66/5829087145 supersedes mandatory quality quarantine for NEW receipts only.
    // ReadOriginalAsync must copy Inventory's stored value, never apply today's default to history.
    // This DTO is not the public request: callers cannot submit block/document/ownership facts.
    public string InitialBlock { get; init; } = PurchaseGoodsReceiptApiV1.InitialBlock;

    /// <summary>
    /// AK-3 (KLN-D119): the received piece count of a piece-unit line (its whole accepted quantity), handed to Inventory's
    /// <c>PieceCount</c>. AG-020 / KIM-D128: on a kilogram line the count the user entered; null when the card has no ADET unit.
    /// </summary>
    public int? PieceCount { get; init; }

    /// <summary>URT-D128: the class the user picked for the label, null when not picked; a replay carries the original request's.</summary>
    public string? CostClass { get; init; }
}

public sealed record PurchaseReceiptStockResultV1(Guid CompanyId, Guid AcceptanceId, Guid PurchaseOrderId, Guid PurchaseOrderLineId,
    string PurchaseOrderVersion, Guid ProductId, string ProductVersion, Guid PurchaseUnitId, Guid LotId, Guid LabelId,
    string LabelVersion, Guid MovementId, string QuantityKg, bool IsReplay, string OriginalCorrelationId)
{
    /// <summary>KLN-D94: the future allocations the same transaction released because their label link failed (host-supplied).</summary>
    public IReadOnlyList<PurchaseReceiptFutureSupplyReleaseV1> FutureSupplyReleases { get; init; } = [];
}

public static class PurchaseGoodsReceiptJsonV1
{
    private static readonly Regex Quantity = new("\\A(?:0|[1-9][0-9]{0,14})(?:\\.[0-9]{0,2}[1-9])?\\z", RegexOptions.CultureInvariant);
    public static RecordPurchaseGoodsReceiptV1 Read(string json)
    {
        var request = JsonSerializer.Deserialize<RecordPurchaseGoodsReceiptV1>(json, PurchasingJson.Options)
            ?? throw new JsonException("Receipt body is required.");
        Validate(request);
        return request;
    }

    public static void Validate(RecordPurchaseGoodsReceiptV1 request)
    {
        if (!long.TryParse(request.ExpectedPurchaseOrderVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            || version < 1 || version.ToString(CultureInfo.InvariantCulture) != request.ExpectedPurchaseOrderVersion
            || !Token(request.ExpectedProductVersion) || request.AcceptanceId == Guid.Empty || request.LocationId == Guid.Empty
            || request.LotId == Guid.Empty || request.LabelId == Guid.Empty || request.MovementId == Guid.Empty
            || !Token(request.LabelCode) || request.HeatNumber is not null && !Token(request.HeatNumber)
            || request.CoilNumber is not null && !Token(request.CoilNumber)
            || !SliceLink(request.DeliverySliceId, request.DeliveryScheduleVersion)
            || !Positive(request.AcceptedQuantity) || !Positive(request.MeasuredQuantityKg) || request.PieceCount is < 1
            || !PurchaseReceiptCostClassV1.Valid(request.CostClass)
            || request.OccurredAtUtc == default || request.OccurredAtUtc.Offset != TimeSpan.Zero)
        {
            throw new JsonException("Invalid receipt shape; exact quantities, identities, versions and UTC time are required.");
        }
    }

    /// <summary>AG-177: the slice and its schedule version come together, the version in its canonical form.</summary>
    internal static bool SliceLink(Guid? sliceId, string? scheduleVersion) => (sliceId, scheduleVersion) switch
    {
        (null, null) => true,
        ({ } id, { } text) => id != Guid.Empty && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            && version >= 1 && version.ToString(CultureInfo.InvariantCulture) == text,
        _ => false,
    };

    private static bool Token(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 64
        && value == value.Trim() && !value.Any(char.IsControl);
    private static bool Positive(string? value) => value is not null && Quantity.IsMatch(value) && value != "0";
}
