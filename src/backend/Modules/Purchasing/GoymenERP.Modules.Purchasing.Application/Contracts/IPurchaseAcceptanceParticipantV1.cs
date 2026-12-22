using System.Globalization;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// Purchasing-owned participant used by a host transaction to durably record one goods-acceptance share.
/// The host owns commit/rollback and the open connection; the participant only stages Purchasing rows and audit.
/// </summary>
public interface IPurchaseAcceptanceParticipantV1 : IAsyncDisposable
{
    /// <summary>
    /// Read-only receipt lock target on the borrowed connection, before any stage. No order-state or expected-version
    /// decision is made here: immutable receipt replays remain valid after a later order revision or cancellation.
    /// </summary>
    Task<PurchaseAcceptanceReceiptTargetV1?> ResolveReceiptTargetAsync(Guid purchaseOrderId, Guid purchaseOrderLineId,
        CancellationToken cancellationToken = default);

    Task<PurchaseAcceptanceStageResultV1> StageAsync(
        PurchaseAcceptanceStageRequestV1 request,
        PurchasingWriteEnvelope envelope,
        CancellationToken cancellationToken = default);
}

/// <summary>Purchasing-owned identities and current version; a technical receipt names its owning general line.</summary>
public sealed record PurchaseAcceptanceReceiptTargetV1(Guid CompanyId, Guid PurchaseOrderId,
    Guid PurchaseOrderLineId, Guid PurchaseOrderGeneralLineId, string ObservedOrderVersion);

public sealed record PurchaseAcceptanceStageRequestV1(
    Guid CompanyId,
    Guid AcceptanceId,
    Guid PurchaseOrderId,
    Guid PurchaseOrderLineId,
    string ExpectedPurchaseOrderVersion,
    Guid ProductId,
    string ExpectedProductVersion,
    Guid UnitId,
    string AcceptedQuantity,
    DateTimeOffset OccurredAtUtc,
    string? MeasuredQuantityKg = null)
{
    /// <summary>
    /// AK-3b (BS-16/BS-17): the theoretical/weighed comparison of a piece-line receipt as the service evaluated it on the FIRST
    /// attempt (the Ayarlar tolerance in force then). The participant records it with the acceptance and answers the recorded
    /// value on a replay; it is a derived server fact, so it is not part of the request hash. Null on a kilogram line and for a
    /// bulk-receipt label (the batch keeps its own comparison).
    /// </summary>
    public PurchaseGoodsReceiptPieceKilogramsV1? PieceKilograms { get; init; }

    /// <summary>
    /// AG-177 (R18 decision 5): the delivery slice the user chose for this receipt and the schedule version it was taken from; both
    /// or neither. A user fact, so it is part of the request hash (only when present: earlier keys hash as before).
    /// </summary>
    public GoodsReceiptSliceLink? SliceLink { get; init; }

    /// <summary>
    /// AG-177 (ALS-D114): how the service judged the whole receipt on its FIRST attempt; recorded with the acceptance and answered
    /// on a replay. A derived server fact, not hashed; null on a replay.
    /// </summary>
    public GoodsReceiptOverdeliveryJudgement? Overdelivery { get; init; }

    /// <summary>
    /// AG-177: the quantity this share may still pass the line's remainder by (what the rule or the approver let through, less what
    /// earlier labels of the same receipt used). Zero: the share never passes the remainder.
    /// </summary>
    public decimal PermittedLineExcess { get; init; }
}

/// <summary>
/// The staged acceptance share. F-017 F17-1 (ALIS_F017 v1 §3.4/§5): <see cref="PurchaseOrderGeneralLineId"/> is the purchase GENERAL
/// line whose serialization lock the participant took — the accepted line itself, or its general line when a technical slice was
/// accepted — so the host's Inventory side converts the future allocations of that general line in the same transaction. The field
/// is additive and trailing (a result recorded before F17-1 deserializes it as null and the participant resolves it from the line).
/// </summary>
public sealed record PurchaseAcceptanceStageResultV1(
    Guid CompanyId,
    Guid AcceptanceId,
    Guid PurchaseOrderId,
    Guid PurchaseOrderLineId,
    string PurchaseOrderVersion,
    string AcceptedQuantity,
    string RemainingQuantity,
    bool IsReplay,
    string OriginalCorrelationId,
    Guid? PurchaseOrderGeneralLineId = null)
{
    /// <summary>
    /// AK-3b: the piece-line comparison recorded with the acceptance on its first attempt (see
    /// <see cref="PurchaseAcceptanceStageRequestV1.PieceKilograms"/>). A replay answers this stored value, never a comparison
    /// recomputed with today's Ayarlar tolerance; null on a kilogram line and for an acceptance recorded before AK-3b.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PurchaseGoodsReceiptPieceKilogramsV1? PieceKilograms { get; init; }

    /// <summary>AG-177: the recorded overdelivery judgement; null for an acceptance recorded before it (unknown, never inferred).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PurchaseReceiptOverdeliveryV1? Overdelivery { get; init; }
}

/// <summary>
/// AK-3 (ALS-D119/ALS-D121): <see cref="MeasuredQuantityKg"/> is the weighed kilograms of a piece-line acceptance (required there,
/// refused on a kilogram line); null for every kilogram line, so their request hash is unchanged.
/// </summary>
public sealed record ValidatedPurchaseAcceptanceV1(
    long ExpectedPurchaseOrderVersion,
    decimal AcceptedQuantity,
    decimal? MeasuredQuantityKg = null);

public static class PurchaseAcceptanceParticipantContractV1
{
    public const int ProductVersionMaximumLength = 64;

    /// <summary>AK-3: weighed kilograms keep three decimals (Ö2, BS-13).</summary>
    public const int MeasuredKilogramScale = 3;

    public static ValidatedPurchaseAcceptanceV1 Validate(PurchaseAcceptanceStageRequestV1 request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.CompanyId == Guid.Empty || request.AcceptanceId == Guid.Empty || request.PurchaseOrderId == Guid.Empty
            || request.PurchaseOrderLineId == Guid.Empty || request.ProductId == Guid.Empty || request.UnitId == Guid.Empty)
        {
            throw new PurchaseAcceptanceParticipantException(
                PurchaseAcceptanceParticipantCodes.InvalidRequest,
                400,
                "Kabul isteğinin şirket, kabul, sipariş, satır, ürün ve birim kimlikleri dolu olmalıdır.");
        }

        if (!long.TryParse(request.ExpectedPurchaseOrderVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var expectedVersion)
            || expectedVersion < 1
            || !string.Equals(expectedVersion.ToString(CultureInfo.InvariantCulture), request.ExpectedPurchaseOrderVersion, StringComparison.Ordinal))
        {
            throw new PurchaseAcceptanceParticipantException(
                PurchaseAcceptanceParticipantCodes.InvalidVersion,
                400,
                "Sipariş sürümü kanonik pozitif tam sayı olmalıdır.");
        }

        if (string.IsNullOrWhiteSpace(request.ExpectedProductVersion)
            || !string.Equals(request.ExpectedProductVersion, request.ExpectedProductVersion.Trim(), StringComparison.Ordinal)
            || request.ExpectedProductVersion.Length > ProductVersionMaximumLength)
        {
            throw new PurchaseAcceptanceParticipantException(
                PurchaseAcceptanceParticipantCodes.InvalidRequest,
                400,
                "Ürün sürümü kanonik ve en fazla 64 karakter olmalıdır.");
        }

        if (!decimal.TryParse(request.AcceptedQuantity, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var accepted)
            || accepted <= 0m
            || !string.Equals(FormatQuantity(accepted), request.AcceptedQuantity, StringComparison.Ordinal))
        {
            throw new PurchaseAcceptanceParticipantException(
                PurchaseAcceptanceParticipantCodes.InvalidQuantity,
                400,
                "Kabul miktarı kanonik ve pozitif ondalık olmalıdır.");
        }

        if (request.OccurredAtUtc.Offset != TimeSpan.Zero)
        {
            throw new PurchaseAcceptanceParticipantException(
                PurchaseAcceptanceParticipantCodes.InvalidRequest,
                400,
                "Kabul zamanı UTC olmalıdır.");
        }

        decimal? measured = null;
        if (request.MeasuredQuantityKg is { } measuredText)
        {
            if (!decimal.TryParse(measuredText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var kilograms)
                || kilograms <= 0m || decimal.Round(kilograms, MeasuredKilogramScale) != kilograms
                || !string.Equals(FormatQuantity(kilograms), measuredText, StringComparison.Ordinal))
            {
                throw new PurchaseAcceptanceParticipantException(
                    PurchaseAcceptanceParticipantCodes.InvalidQuantity,
                    400,
                    "Tartılan kg kanonik, pozitif ve en fazla üç ondalıklı olmalıdır.");
            }

            measured = kilograms;
        }

        return new ValidatedPurchaseAcceptanceV1(expectedVersion, accepted, measured);
    }

    public static string FormatQuantity(decimal value) =>
        value.ToString("0.#############################", CultureInfo.InvariantCulture);
}

public static class PurchaseAcceptanceParticipantCodes
{
    public const string InvalidRequest = "purchasing_acceptance_invalid_request";
    public const string InvalidVersion = "purchasing_acceptance_invalid_version";
    public const string InvalidQuantity = "purchasing_acceptance_invalid_quantity";
    public const string InvalidReference = "purchasing_acceptance_invalid_reference";
    public const string OrderVersionConflict = "purchasing_acceptance_order_version_conflict";
    public const string ProductVersionConflict = "purchasing_acceptance_product_version_conflict";
    public const string UnitConflict = "purchasing_acceptance_unit_conflict";
    public const string OrderStateConflict = "purchasing_acceptance_order_state_conflict";
    public const string QuantityExceedsRemaining = "purchasing_acceptance_quantity_exceeds_remaining";
    public const string IdempotencyConflict = "purchasing_acceptance_idempotency_conflict";
    public const string ConcurrentChange = "purchasing_acceptance_concurrent_change";
    public const string Unavailable = "purchasing_acceptance_unavailable";

    /// <summary>AK-3 (ALS-D119): a piece-line acceptance needs its weighed kilograms; a kilogram line takes none (400).</summary>
    public const string MeasuredKilogramsMismatch = "purchasing_acceptance_measured_kg_mismatch";

    /// <summary>
    /// F-017 §3.4: the purchase general line's serialization lock was not granted in time; nothing was staged (409). The same
    /// code as <c>PurchaseLineSerializationLockContractV1.BusyCode</c>.
    /// </summary>
    public const string LineBusy = "purchasing_line_busy";
}

public sealed class PurchaseAcceptanceParticipantException(
    string code,
    int statusCode,
    string message,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;

    public int StatusCode { get; } = statusCode;
}
