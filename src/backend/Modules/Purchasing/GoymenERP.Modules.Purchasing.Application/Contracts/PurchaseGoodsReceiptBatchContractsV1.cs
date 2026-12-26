using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

// ALC-S16 (F-027; KLN-D41, KLN-D43, KLN-D45): bulk goods receipt — one receipt of one order line holds many labels.
// Each label row is a label number + kg (typed or scanned). The total kg is compared with the line's remaining kg under the
// Ayarlar tolerance: inside = a warning the user acknowledges, then posted; outside or not set = an approver decides.
// The existing single-label receipt (PurchaseGoodsReceiptContractsV1) and its participants are reused per label, unchanged.

/// <summary>
/// One label row of a bulk receipt. Ids are client-made (idempotent posting); kg is the measured fact, never a conversion.
/// AK-3b (KLN-D119): on a piece-unit order line every row also carries <see cref="AcceptedQuantity"/>, its whole piece count; a
/// kilogram line sends none (the member is then absent from the request hash, so earlier kilogram requests hash as before).
/// AG-020 / KIM-D128: on a kilogram line <see cref="PieceCount"/> is the label's counted pieces, under the single receipt's rule.
/// URT-D128: <see cref="CostClass"/> is picked per label (<see cref="PurchaseReceiptCostClassV1"/>), absent when not picked.
/// </summary>
public sealed record PurchaseGoodsReceiptBatchLabelInputV1(
    Guid AcceptanceId, Guid LotId, Guid LabelId, Guid MovementId,
    string? SupplierLabelNumber, string? LabelCode, string MeasuredQuantityKg, string? HeatNumber, string? CoilNumber,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? AcceptedQuantity = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    int? PieceCount = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? CostClass = null);

/// <summary>
/// KLN-D43: the bulk receipt request. <see cref="VarianceAcknowledged"/> is the user's answer to the inside-tolerance warning;
/// it never lets an outside-tolerance difference pass without an approver. AG-177: <see cref="DeliverySliceId"/> and
/// <see cref="DeliveryScheduleVersion"/> are the delivery slice the user chose, both or neither; absent, the request hashes as before.
/// </summary>
public sealed record SubmitPurchaseGoodsReceiptBatchV1(
    string ExpectedPurchaseOrderVersion, string ExpectedProductVersion, Guid BatchId, Guid LocationId,
    DateTimeOffset OccurredAtUtc, bool VarianceAcknowledged, IReadOnlyList<PurchaseGoodsReceiptBatchLabelInputV1> Labels,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Guid? DeliverySliceId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? DeliveryScheduleVersion = null);

/// <summary>An approval or a rejection of a pending bulk receipt; a rejection needs a reason.</summary>
public sealed record DecidePurchaseGoodsReceiptBatchV1(string ExpectedVersion, string? Reason);

public sealed record PurchaseGoodsReceiptBatchLabelViewV1(
    int LineNo, Guid AcceptanceId, Guid LotId, Guid LabelId, Guid MovementId, string LabelCode, string LabelCodeSource,
    string? SupplierLabelNumber, string MeasuredQuantityKg, string? HeatNumber, string? CoilNumber)
{
    /// <summary>AK-3b (KLN-D119), KIM-D128: the label's whole piece count; absent when a kilogram line's card has no ADET unit.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? PieceCount { get; init; }

    /// <summary>URT-D128: the class picked for the label, shown to the approver too; absent when not picked.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CostClass { get; init; }
}

/// <summary>
/// The bulk receipt as stored. On a kilogram line <c>ExpectedQuantityKg</c> is the line's remaining kg at submission (KLN-D43).
/// AK-3b: on a piece-unit line it is the THEORETICAL kg of the received pieces (Σ pieces × the kg per piece recorded at approval),
/// <c>ReceivedQuantityKg</c> the Σ weighed kg, and the comparison is the single receipt's warning (BS-16/BS-17): the batch posts
/// whatever the outcome and never waits for an approver; <see cref="PieceKilograms"/> then carries the same comparison in the
/// single receipt's shape.
/// </summary>
public sealed record PurchaseGoodsReceiptBatchViewV1(
    Guid CompanyId, Guid BatchId, Guid PurchaseOrderId, Guid PurchaseOrderLineId, string Status, string Version,
    string ExpectedQuantityKg, string ReceivedQuantityKg, string DifferenceKg, string VarianceOutcome, string? TolerancePercent,
    bool VarianceAcknowledged, Guid LocationId, DateTimeOffset OccurredAtUtc, string PreparedBy, DateTimeOffset PreparedAtUtc,
    string? DecidedBy, DateTimeOffset? DecidedAtUtc, string? DecisionReason, IReadOnlyList<PurchaseGoodsReceiptBatchLabelViewV1> Labels)
{
    /// <summary>AK-3b: the piece batch's theoretical/weighed comparison as recorded at submission; absent on a kilogram line.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PurchaseGoodsReceiptPieceKilogramsV1? PieceKilograms { get; init; }

    /// <summary>AG-177 (ALS-D114): the whole receipt against what was expected, as judged at submission; absent on an older batch.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PurchaseReceiptOverdeliveryV1? Overdelivery { get; init; }

    /// <summary>
    /// AG-177 (ALS-D116/ALS-D117): the decisions still missing while the batch waits — <c>Variance</c> (KLN-D45) and/or
    /// <c>Overdelivery</c>. They are separate permissions; the batch posts, once, with the last one. Absent when nothing is pending.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? PendingDecisions { get; init; }

    /// <summary>AG-177: the overdelivery decision; <c>DecidedBy</c> and its members stay the kg variance decision.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PurchaseGoodsReceiptOverdeliveryDecisionV1? OverdeliveryDecision { get; init; }
}

public sealed record PurchaseGoodsReceiptOverdeliveryDecisionV1(string DecidedBy, DateTimeOffset DecidedAtUtc, string? Reason);

public sealed record PurchaseGoodsReceiptBatchResponseV1(PurchaseGoodsReceiptBatchViewV1 Batch, bool IsReplay, string OriginalCorrelationId)
{
    /// <summary>
    /// KLN-D94 (ALC-SC34): future supply allocations of the received line that a posted label could not link and that Inventory
    /// therefore released in full (<c>acceptance-link-failed</c>), collected over every label of the batch. Same item and code
    /// list as the single receipt (<see cref="PurchaseReceiptFutureSupplyReleaseCodesV1.All"/>). The receipt stands; the list only
    /// tells the receiving user which Sales reservations were dropped. Empty when nothing was released, for a batch that waits
    /// for approval, for a rejection and for a replay (the batch row does not store the list; Inventory's audit and
    /// <c>inventory.future-allocation.released.v1</c> events stay the durable record).
    /// </summary>
    public IReadOnlyList<PurchaseReceiptFutureSupplyReleaseV1> FutureSupplyReleases { get; init; } = [];

    /// <summary>
    /// AG-020 / KIM-D128: on a kilogram line with counted pieces, the total weighed kilograms against the counted pieces × the
    /// Product owner's kg per piece. A warning to the person entering the receipt, in this first answer only: the batch keeps the
    /// pieces and kilograms, not this comparison. Absent on a replay, on a decision and when the card gives no kg per piece.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PurchaseGoodsReceiptPieceKilogramsV1? PieceKilograms { get; init; }
}
public sealed record PurchaseGoodsReceiptBatchDetailV1(PurchaseGoodsReceiptBatchViewV1 Batch);
public sealed record PurchaseGoodsReceiptBatchPageV1(IReadOnlyList<PurchaseGoodsReceiptBatchViewV1> Items, bool SearchWindowFull);

/// <summary>
/// KLN-D41: whether a label code is free. <see cref="Suggestion"/> is the first free code with the Ayarlar suffix format (null when
/// no format is set or none fits); the user confirms it, it is never applied silently. <see cref="StockChecked"/> is false when
/// Inventory's label register could not be asked, so only Purchasing's reservations were checked.
/// </summary>
public sealed record PurchaseGoodsReceiptLabelCodeAvailabilityV1(string Code, bool Available, string? Suggestion);
public sealed record PurchaseGoodsReceiptLabelCodeCheckV1(IReadOnlyList<PurchaseGoodsReceiptLabelCodeAvailabilityV1> Items, bool StockChecked);

/// <summary>KLN-D41: a bulk receipt label found by our code or by the supplier's original label number.</summary>
public sealed record PurchaseGoodsReceiptLabelMatchV1(
    Guid BatchId, Guid PurchaseOrderId, Guid PurchaseOrderLineId, string BatchStatus, Guid LabelId, string LabelCode,
    string? SupplierLabelNumber, string MeasuredQuantityKg, DateTimeOffset OccurredAtUtc);
public sealed record PurchaseGoodsReceiptLabelSearchPageV1(IReadOnlyList<PurchaseGoodsReceiptLabelMatchV1> Items, bool SearchWindowFull);

public interface IPurchaseGoodsReceiptBatchServiceV1
{
    Task<PurchaseGoodsReceiptBatchResponseV1> SubmitGoodsReceiptBatchAsync(Guid orderId, Guid lineId, SubmitPurchaseGoodsReceiptBatchV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<PurchaseGoodsReceiptBatchResponseV1> ApproveGoodsReceiptBatchAsync(Guid orderId, Guid batchId, DecidePurchaseGoodsReceiptBatchV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<PurchaseGoodsReceiptBatchResponseV1> RejectGoodsReceiptBatchAsync(Guid orderId, Guid batchId, DecidePurchaseGoodsReceiptBatchV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
    /// <summary>AG-177 (ALS-D116): the separate overdelivery approval, with its own permission; never by the preparer.</summary>
    Task<PurchaseGoodsReceiptBatchResponseV1> ApproveGoodsReceiptBatchOverdeliveryAsync(Guid orderId, Guid batchId, DecidePurchaseGoodsReceiptBatchV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<PurchaseGoodsReceiptBatchResponseV1> RejectGoodsReceiptBatchOverdeliveryAsync(Guid orderId, Guid batchId, DecidePurchaseGoodsReceiptBatchV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<PurchaseGoodsReceiptBatchDetailV1> GetGoodsReceiptBatchAsync(Guid orderId, Guid batchId, CancellationToken cancellationToken = default);
    Task<PurchaseGoodsReceiptBatchPageV1> GetGoodsReceiptBatchesAsync(Guid orderId, int limit = 50, CancellationToken cancellationToken = default);
    Task<PurchaseGoodsReceiptLabelCodeCheckV1> CheckGoodsReceiptLabelCodesAsync(IReadOnlyList<string> codes, CancellationToken cancellationToken = default);
    Task<PurchaseGoodsReceiptLabelSearchPageV1> SearchGoodsReceiptLabelsAsync(string text, int limit = 50, CancellationToken cancellationToken = default);
}

public static class PurchaseGoodsReceiptBatchApiV1
{
    public const string SubmitPath = PurchasingApiV1.OrderDetailPath + "/lines/{lineId}/goods-receipt-batches";
    public const string BatchesPath = PurchasingApiV1.OrderDetailPath + "/goods-receipt-batches";
    public const string BatchDetailPath = BatchesPath + "/{batchId}";
    public const string ApprovalPath = BatchDetailPath + "/approval";
    public const string RejectionPath = BatchDetailPath + "/rejection";
    public const string OverdeliveryApprovalPath = BatchDetailPath + "/overdelivery-approval";
    public const string OverdeliveryRejectionPath = BatchDetailPath + "/overdelivery-rejection";
    public const string LabelCodeAvailabilityPath = "/api/v1/purchasing/goods-receipt-label-codes/availability";
    public const string LabelSearchPath = "/api/v1/purchasing/goods-receipt-labels";

    /// <summary>The largest number of labels in one bulk receipt (one request, one transaction).</summary>
    public const int MaximumLabels = 200;

    /// <summary>The largest number of codes one availability check answers.</summary>
    public const int MaximumCheckedCodes = 100;

    /// <summary>The shortest search text (a one-character scan over every label is refused).</summary>
    public const int MinimumSearchLength = 2;
}

public static class PurchaseGoodsReceiptBatchCommandsV1
{
    public const string SubmitV1 = "purchasing.goods-receipt-batch.submit.v1";
    public const string ApproveV1 = "purchasing.goods-receipt-batch.approve.v1";
    public const string RejectV1 = "purchasing.goods-receipt-batch.reject.v1";

    /// <summary>AG-177 (ALS-D116): the separate overdelivery decision; never answered by the kg variance commands.</summary>
    public const string ApproveOverdeliveryV1 = "purchasing.goods-receipt-batch.approve-overdelivery.v1";
    public const string RejectOverdeliveryV1 = "purchasing.goods-receipt-batch.reject-overdelivery.v1";
}

public static class PurchaseGoodsReceiptBatchCodesV1
{
    /// <summary>The batch flow is not wired (no store, no transaction host); 503, nothing recorded.</summary>
    public const string Unavailable = "purchasing_goods_receipt_batch_unavailable";

    /// <summary>The Ayarlar receipt policy answered an unusable value (tolerance outside 0..100 or a malformed format); 503, fail-closed.</summary>
    public const string PolicyInvalid = "purchasing_goods_receipt_batch_policy_invalid";

    /// <summary>
    /// KLN-D43: the bulk receipt is defined for kilogram and (AK-3b) piece order lines only; any other unit is refused (409).
    /// </summary>
    public const string UnitUnsupported = "purchasing_goods_receipt_batch_unit_unsupported";

    /// <summary>The existing acceptance rule holds: the total never exceeds the line's remaining quantity.</summary>
    public const string ExceedsRemaining = "purchasing_goods_receipt_batch_exceeds_remaining";

    /// <summary>KLN-D45: the difference is inside the tolerance; the warning must be acknowledged before the receipt posts.</summary>
    public const string VarianceAcknowledgementRequired = "purchasing_goods_receipt_batch_variance_acknowledgement_required";

    /// <summary>KLN-D41: the label code is already used in the company; a suffix suggestion is read from the availability check.</summary>
    public const string LabelCodeConflict = "purchasing_goods_receipt_label_code_conflict";

    /// <summary>KLN-D41: no supplier number, no entered code and no generated-code format in Ayarlar.</summary>
    public const string LabelCodeRequired = "purchasing_goods_receipt_label_code_required";

    /// <summary>The same code, acceptance, lot, label or movement id twice in one batch.</summary>
    public const string DuplicateLabel = "purchasing_goods_receipt_batch_duplicate_label";

    /// <summary>The batch id is already used by another batch.</summary>
    public const string BatchIdTaken = "purchasing_goods_receipt_batch_id_taken";

    /// <summary>409: the order moved to another supplier after the receipt was entered; it can only be refused.</summary>
    public const string SupplierChanged = "purchasing_goods_receipt_batch_supplier_changed";
}

/// <summary>
/// KLN-D41/KLN-D45: the Ayarlar values the bulk receipt reads. Every member is nullable: null means "not entered in Ayarlar".
/// A null tolerance sends every difference to an approver; a null suffix format gives no suggestion; a null generated-code format
/// means a label without a supplier number needs an entered code. Purchasing never picks a default.
/// </summary>
public sealed record PurchaseGoodsReceiptPolicyV1(decimal? KgTolerancePercent, string? LabelCodeSuffixFormat, string? GeneratedLabelCodeFormat)
{
    public static PurchaseGoodsReceiptPolicyV1 NotSet { get; } = new(null, null, null);
}

/// <summary>
/// The Ayarlar owner's read of the receipt policy for one company (draft port; the Settings provider is requested from the
/// Settings owner). Until it is registered the module's default answers <see cref="PurchaseGoodsReceiptPolicyV1.NotSet"/>.
/// </summary>
public interface IPurchaseGoodsReceiptPolicyReadPortV1
{
    Task<PurchaseGoodsReceiptPolicyV1> ReadAsync(Guid companyId, CancellationToken cancellationToken);
}

/// <summary>
/// Optional Inventory read: which of these label codes are already registered as stock labels in the company (draft port; requested
/// from the Inventory owner). Without it only Purchasing's own reservations are checked and the posting participant stays the
/// final guard.
/// </summary>
public interface IPurchaseLabelCodeRegisterReadPortV1
{
    Task<IReadOnlySet<string>> RegisteredAsync(Guid companyId, IReadOnlyCollection<string> codes, CancellationToken cancellationToken);
}

/// <summary>
/// The bulk receipt host owns ONE transaction/connection for the batch row and every label. Each label borrows a FRESH pair of the
/// existing single-use receipt participants (<see cref="EnlistLabelAsync"/>), in label order; the order version moves by one per
/// label. beforeCommit runs after every stage, immediately before the sole commit; any throw rolls everything back.
/// </summary>
public interface IPurchaseGoodsReceiptBatchTransactionV1
{
    Task<T> ExecuteAsync<T>(Guid companyId, PurchaseGoodsReceiptTargetV1 target,
        Func<IPurchaseGoodsReceiptBatchParticipantsV1, CancellationToken, Task<T>> operation,
        Func<CancellationToken, Task> beforeCommit, CancellationToken cancellationToken = default);
}

public interface IPurchaseGoodsReceiptBatchParticipantsV1
{
    /// <summary>Enlists the receipt participants of label <paramref name="labelIndex"/> (0-based) in the open transaction.</summary>
    Task<IPurchaseGoodsReceiptParticipantsV1> EnlistLabelAsync(int labelIndex, CancellationToken cancellationToken);
}

/// <summary>One stored label of a bulk receipt.</summary>
public sealed record PurchaseGoodsReceiptBatchLabelRecord(
    int LineNo, Guid AcceptanceId, Guid LotId, Guid LabelId, Guid MovementId, string LabelCode, GoodsReceiptLabelCodeSource CodeSource,
    long? GeneratedNumber, string? SupplierLabelNumber, decimal MeasuredQuantityKg, string? HeatNumber, string? CoilNumber,
    int? PieceCount = null, string? CostClass = null);

/// <summary>
/// A new bulk receipt as the service decided it (status, variance and tolerance snapshot included). AK-3b: a piece batch carries
/// <see cref="KilogramsPerUnit"/> (the kg per piece recorded on the order line at approval) and a piece count on every label; a
/// kilogram batch has no kg per piece, and its labels carry counted pieces all together or not at all (KIM-D128).
/// </summary>
public sealed record PurchaseGoodsReceiptBatchDraft(
    Guid BatchId, Guid PurchaseOrderId, Guid PurchaseOrderLineId, Guid ProductId, string ProductVersion, Guid UnitId, Guid LocationId,
    DateTimeOffset OccurredAtUtc, PurchaseGoodsReceiptBatchStatus Status, decimal ExpectedQuantityKg, decimal ReceivedQuantityKg,
    GoodsReceiptKgVarianceOutcome VarianceOutcome, decimal? TolerancePercent, bool VarianceAcknowledged,
    IReadOnlyList<PurchaseGoodsReceiptBatchLabelRecord> Labels, decimal? KilogramsPerUnit = null)
{
    /// <summary>AK-3b: true for a bulk receipt of a piece-unit order line.</summary>
    public bool IsPieceBatch => KilogramsPerUnit is not null;

    /// <summary>At submission only: the supplier of the order the receipt was entered on. Not stored; the write checks it is still the one.</summary>
    public Guid? SupplierPartyId { get; init; }

    /// <summary>At submission only: the order version the receipt was entered on. Not stored; the write refuses a line closed after it.</summary>
    public long? OrderVersion { get; init; }

    /// <summary>AG-177 (ALS-D114): how the whole receipt was judged at submission; null for a batch older than AG-177.</summary>
    public GoodsReceiptOverdeliveryJudgement? Overdelivery { get; init; }

    /// <summary>KLN-D45: the kg difference itself needs an approver (a piece batch's comparison is only a warning).</summary>
    public bool VarianceApprovalRequired => !IsPieceBatch && !GoodsReceiptKgVariance.PostsWithoutApproval(VarianceOutcome);

    /// <summary>AG-177 (ALS-D116): the separate overdelivery approval is needed.</summary>
    public bool OverdeliveryApprovalRequired => Overdelivery is { ApprovalRequired: true };
}

public sealed record StoredPurchaseGoodsReceiptBatch(
    Guid CompanyId, PurchaseGoodsReceiptBatchDraft Batch, long Version, string PreparedBy, DateTimeOffset PreparedAtUtc,
    string? DecidedBy, DateTimeOffset? DecidedAtUtc, string? DecisionReason)
{
    /// <summary>AG-177 (ALS-D116): the separate overdelivery decision; <see cref="DecidedBy"/> stays the KLN-D45 variance decision.</summary>
    public string? OverdeliveryDecidedBy { get; init; }
    public DateTimeOffset? OverdeliveryDecidedAtUtc { get; init; }
    public string? OverdeliveryDecisionReason { get; init; }

    public bool VarianceApprovalPending => Batch.Status == PurchaseGoodsReceiptBatchStatus.PendingApproval && Batch.VarianceApprovalRequired && DecidedBy is null;
    public bool OverdeliveryApprovalPending => Batch.Status == PurchaseGoodsReceiptBatchStatus.PendingApproval && Batch.OverdeliveryApprovalRequired && OverdeliveryDecidedBy is null;
}

/// <summary>A same-key attempt already stored: the batch it recorded, or its terminal refusal.</summary>
public sealed record PurchaseGoodsReceiptBatchReplay(Guid? BatchId, PurchasingTerminalRefusal? Refusal, string OriginalCorrelationId);

/// <summary>
/// KLN-D94 (ALC-SC34): the batch answer collects each posted label's released future supply allocations in label order. An
/// allocation is released at most once (a released allocation is no longer Active for a later label), so the same allocation
/// arriving twice is an inconsistent answer: <see cref="TryAppend"/> reports it and the caller fails the whole batch closed.
/// </summary>
public static class PurchaseGoodsReceiptBatchFutureSupplyReleasesV1
{
    public static bool TryAppend(List<PurchaseReceiptFutureSupplyReleaseV1> batch, IReadOnlyList<PurchaseReceiptFutureSupplyReleaseV1> label)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(label);
        var seen = new HashSet<Guid>(batch.Select(release => release.FutureAllocationId));
        if (label.Any(release => release is null || !seen.Add(release.FutureAllocationId)))
        {
            return false;
        }

        batch.AddRange(label);
        return true;
    }
}

/// <summary>
/// The bulk receipt's own records (batch, labels, attempts, audit). Every write is ONE SaveChanges: the batch change, its attempt and its
/// audit event commit together or not at all, inside the host transaction when one is open. Another company's batch is null.
/// </summary>
public interface IPurchaseGoodsReceiptBatchStore
{
    /// <summary>The native rejection owns a clean transaction through its last read, save, audit and fresh authority fence.
    /// Legacy stores without that boundary fail closed; this never falls back to an unguarded save.</summary>
    Task<T> ExecuteRejectionGuardedAsync<T>(Func<CancellationToken, Task<T>> operation,
        Func<CancellationToken, Task> freshDecisionFence, CancellationToken cancellationToken = default) =>
        throw new PurchasingServiceException(503, PurchaseGoodsReceiptBatchCodesV1.Unavailable);

    Task<PurchaseGoodsReceiptBatchReplay?> FindReplayAsync(PurchasingWriteEnvelope envelope, string requestHash, string commandName,
        CancellationToken cancellationToken = default);
    Task<StoredPurchaseGoodsReceiptBatch?> FindAsync(Guid orderId, Guid batchId, CancellationToken cancellationToken = default);
    Task<bool> BatchIdExistsAsync(Guid batchId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StoredPurchaseGoodsReceiptBatch>> ListForOrderAsync(Guid orderId, int take, CancellationToken cancellationToken = default);

    /// <summary>The codes among <paramref name="codes"/> that an unreleased label of the company already holds.</summary>
    Task<IReadOnlySet<string>> TakenLabelCodesAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken = default);

    /// <summary>The unreleased codes of the company that start with <paramref name="prefix"/> (for a suffix suggestion), at most <paramref name="take"/>.</summary>
    Task<IReadOnlySet<string>> TakenLabelCodesStartingWithAsync(string prefix, int take, CancellationToken cancellationToken = default);

    /// <summary>The next generated-code number of the company (the largest one used + 1, released ones included).</summary>
    Task<long> NextGeneratedNumberAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseGoodsReceiptLabelMatchV1>> SearchLabelsAsync(string text, int take, RecordVisibilityV1 visibility, CancellationToken cancellationToken = default);

    Task<StoredPurchaseGoodsReceiptBatch> SaveNewAsync(PurchaseGoodsReceiptBatchDraft draft, PurchasingWriteEnvelope envelope, string requestHash, string commandName,
        CancellationToken cancellationToken = default);
    Task<StoredPurchaseGoodsReceiptBatch> SaveDecisionAsync(Guid orderId, PurchaseGoodsReceiptBatch decided, long expectedVersion, PurchasingWriteEnvelope envelope,
        string requestHash, string commandName, CancellationToken cancellationToken = default);
    Task RecordRefusalAsync(PurchasingWriteEnvelope envelope, string requestHash, string commandName, PurchasingTerminalRefusal refusal,
        CancellationToken cancellationToken = default);
}

public static class PurchaseGoodsReceiptBatchJsonV1
{
    private static readonly Regex Quantity = new("\\A(?:0|[1-9][0-9]{0,14})(?:\\.[0-9]{0,2}[1-9])?\\z", RegexOptions.CultureInvariant);

    public static SubmitPurchaseGoodsReceiptBatchV1 ReadSubmit(string json)
    {
        var request = JsonSerializer.Deserialize<SubmitPurchaseGoodsReceiptBatchV1>(json, PurchasingJson.Options)
            ?? throw new JsonException("Batch body is required.");
        ValidateSubmit(request);
        return request;
    }

    public static DecidePurchaseGoodsReceiptBatchV1 ReadDecision(string json)
    {
        var request = JsonSerializer.Deserialize<DecidePurchaseGoodsReceiptBatchV1>(json, PurchasingJson.Options)
            ?? throw new JsonException("Decision body is required.");
        ValidateDecision(request);
        return request;
    }

    public static void ValidateSubmit(SubmitPurchaseGoodsReceiptBatchV1 request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Version(request.ExpectedPurchaseOrderVersion) || !Token(request.ExpectedProductVersion) || request.BatchId == Guid.Empty
            || request.LocationId == Guid.Empty || request.OccurredAtUtc == default || request.OccurredAtUtc.Offset != TimeSpan.Zero
            || !PurchaseGoodsReceiptJsonV1.SliceLink(request.DeliverySliceId, request.DeliveryScheduleVersion)
            || request.Labels is null || request.Labels.Count is 0 or > PurchaseGoodsReceiptBatchApiV1.MaximumLabels)
        {
            throw new JsonException("Invalid batch shape; versions, identities, UTC time and 1..200 labels are required.");
        }

        foreach (var label in request.Labels)
        {
            if (label is null || label.AcceptanceId == Guid.Empty || label.LotId == Guid.Empty || label.LabelId == Guid.Empty
                || label.MovementId == Guid.Empty || !OptionalToken(label.SupplierLabelNumber) || !OptionalToken(label.LabelCode)
                || !OptionalToken(label.HeatNumber) || !OptionalToken(label.CoilNumber) || !Positive(label.MeasuredQuantityKg)
                || label.AcceptedQuantity is not null && !Positive(label.AcceptedQuantity) || label.PieceCount is < 1
                || !PurchaseReceiptCostClassV1.Valid(label.CostClass))
            {
                throw new JsonException("Invalid label row; identities, a positive exact kg and bounded texts are required.");
            }
        }
    }

    public static void ValidateDecision(DecidePurchaseGoodsReceiptBatchV1 request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Version(request.ExpectedVersion)
            || request.Reason is not null && (request.Reason.Length > PurchaseGoodsReceiptBatch.MaximumReasonLength || request.Reason.Any(IsForbiddenControl)))
        {
            throw new JsonException("Invalid decision shape; a canonical version and a bounded reason are required.");
        }
    }

    /// <summary>True when the text is a bounded, trimmed label/heat/coil token.</summary>
    public static bool Token(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= GoodsReceiptLabelCodes.MaximumCodeLength
        && value == value.Trim() && !value.Any(char.IsControl);

    private static bool OptionalToken(string? value) => value is null || Token(value);

    private static bool Positive(string? value) => value is not null && Quantity.IsMatch(value) && value != "0";

    private static bool Version(string? value) => long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
        && version >= 1 && version.ToString(CultureInfo.InvariantCulture) == value;

    private static bool IsForbiddenControl(char value) => char.IsControl(value) && value is not ('\n' or '\r' or '\t');
}
