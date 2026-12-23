using System.Globalization;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// A single-use Inventory participant enlisted in Manufacturing's already-open transaction.
/// Manufacturing stages its fact first and supplies the returned post-stage order version. Inventory
/// stages exactly one input issue, unused-input return or output receipt and never owns commit,
/// rollback, connection lifetime or Manufacturing state.
/// </summary>
public interface IInventoryManufacturingRealizationParticipantV1 : IAsyncDisposable
{
    Task<InventoryManufacturingInputIssueResultV1> StageInputIssueAsync(
        InventoryManufacturingInputIssueRequestV1 request,
        InventoryCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    Task<InventoryManufacturingInputReturnResultV1> StageInputReturnAsync(
        InventoryManufacturingInputReturnRequestV1 request,
        InventoryCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    Task<InventoryManufacturingOutputResultV1> StageOutputAsync(
        InventoryManufacturingOutputRequestV1 request,
        InventoryCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Inventory consumes the exact, already-authorized parent label. The host must preserve the
/// label version captured when the Manufacturing order was created; Inventory revalidates it at
/// effect time and advances it with the movement.
/// <para>
/// B-01 / API-21: with <see cref="AllocationId"/> the issue consumes that plan-input allocation (never more than its
/// remaining kg, never more than the physical stock) and the allocation's own kg count as available to it. The
/// allocation must belong to <see cref="PlanId"/>, which is required with it, so an order can never consume another
/// plan's allocation on the same label. Without an allocation the issue may take only the unreserved kg, as before.
/// </para>
/// <para>
/// KLN-D119 (AK-2b; Manufacturing sends it from AK-7): <c>PieceCount</c> is the number of pieces issued from a
/// piece-tracking label, required for such a label and refused on a kg-only label (400 invalid quantity); a partial
/// issue leaves at least one piece, a whole issue takes every piece. The same field on the input return brings pieces
/// back to a label issued with pieces (never more than issued; the last kilograms bring the last pieces), and on the
/// output declaration starts a piece-tracking output label (at least one piece, URT-D112).
/// </para>
/// </summary>
public sealed record InventoryManufacturingInputIssueRequestV1(
    Guid CompanyId,
    Guid ManufacturingOrderId,
    Guid IssueId,
    string ManufacturingOrderVersionAfter,
    Guid ParentLabelId,
    string ExpectedParentLabelVersion,
    Guid MovementId,
    string QuantityKg,
    DateTimeOffset OccurredAtUtc,
    Guid? AllocationId = null,
    Guid? PlanId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? PieceCount = null);

public sealed record InventoryManufacturingInputIssueResultV1(
    Guid CompanyId,
    Guid ManufacturingOrderId,
    Guid IssueId,
    string ManufacturingOrderVersion,
    Guid ParentLabelId,
    string ParentLabelVersion,
    Guid MovementId,
    string QuantityKg,
    InventoryManufacturingPositionSnapshotV1 ParentPosition,
    bool IsReplay,
    string OriginalCorrelationId);

/// <summary>
/// Inventory-owned physical context captured from the issued parent label. Callers cannot choose
/// these values for an issue. A return uses the complete position; an output must inherit the
/// owner and custodian while its explicit output location remains owner-validated by the host.
/// </summary>
public sealed record InventoryManufacturingPositionSnapshotV1(
    StockPartyKind OwnerKind,
    Guid OwnerId,
    StockPartyKind CustodianKind,
    Guid CustodianId,
    Guid LocationId);

/// <summary>
/// An unused-input return adds stock to the same physical position and label that
/// production consumed. It does not create a receipt, a new label, a reservation or a transfer.
/// </summary>
public sealed record InventoryManufacturingInputReturnRequestV1(
    Guid CompanyId,
    Guid ManufacturingOrderId,
    Guid ReturnId,
    string ManufacturingOrderVersionAfter,
    Guid ParentLabelId,
    string ExpectedParentLabelVersion,
    Guid MovementId,
    string QuantityKg,
    DateTimeOffset OccurredAtUtc,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Guid? SourceIssueMovementId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? PieceCount = null);

public sealed record InventoryManufacturingInputReturnResultV1(
    Guid CompanyId,
    Guid ManufacturingOrderId,
    Guid ReturnId,
    string ManufacturingOrderVersion,
    Guid ParentLabelId,
    string ParentLabelVersion,
    Guid MovementId,
    string QuantityKg,
    bool IsReplay,
    string OriginalCorrelationId);

/// <summary>
/// Explicit physical identity for one Manufacturing output. Inventory deliberately does not infer
/// product, lot, location, block state or required documents from the parent roll or output class.
/// The host supplies an explicit physical snapshot, and Inventory revalidates owner and custodian
/// against the issued parent trace before recording the output.
/// </summary>
public sealed record InventoryManufacturingOutputRequestV1(
    Guid CompanyId,
    Guid ManufacturingOrderId,
    Guid OutputId,
    string ManufacturingOrderVersionAfter,
    Guid ParentLabelId,
    string ExpectedParentLabelVersion,
    string OutputClass,
    Guid ProductId,
    string ExpectedProductVersion,
    Guid LotId,
    Guid LabelId,
    string LabelCode,
    string? HeatNumber,
    string? CoilNumber,
    IReadOnlyList<string> RequiredDocuments,
    StockPartyKind OwnerKind,
    Guid OwnerId,
    StockPartyKind CustodianKind,
    Guid CustodianId,
    Guid LocationId,
    BlockState InitialBlock,
    Guid MovementId,
    string QuantityKg,
    DateTimeOffset OccurredAtUtc,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? PieceCount = null);

public sealed record InventoryManufacturingOutputResultV1(
    Guid CompanyId,
    Guid ManufacturingOrderId,
    Guid OutputId,
    string ManufacturingOrderVersion,
    Guid ParentLabelId,
    string ParentLabelVersion,
    string OutputClass,
    Guid ProductId,
    string ProductVersion,
    Guid LotId,
    Guid LabelId,
    string LabelVersion,
    Guid MovementId,
    string QuantityKg,
    bool IsReplay,
    string OriginalCorrelationId);

public static class InventoryManufacturingRealizationCodesV1
{
    public const string InvalidRequest = "inventory_manufacturing_realization_invalid_request";
    public const string InvalidVersion = "inventory_manufacturing_realization_version_invalid";
    public const string InvalidQuantity = "inventory_manufacturing_realization_quantity_invalid";
    public const string InvalidReference = "inventory_manufacturing_realization_invalid_reference";
    public const string LabelVersionConflict = "inventory_manufacturing_parent_label_version_conflict";
    public const string ParentLabelNotReleasable = "inventory_manufacturing_parent_label_not_releasable";
    public const string ParentLabelContextConflict = "inventory_manufacturing_parent_label_context_conflict";
    public const string PhysicalStockInsufficient = "inventory_manufacturing_physical_stock_insufficient";
    public const string ParentInputNotIssued = "inventory_manufacturing_parent_input_not_issued";
    public const string ReturnExceedsIssued = "inventory_manufacturing_input_return_exceeds_issued";
    public const string OutputLabelAlreadyRegistered = "inventory_manufacturing_output_label_already_registered";
    public const string OutputLotOrLabelConflict = "inventory_manufacturing_output_lot_or_label_conflict";
    public const string IdempotencyConflict = "inventory_manufacturing_realization_idempotency_conflict";
    public const string ConcurrentChange = "inventory_manufacturing_realization_concurrent_change";
    public const string QuantityProfileUnavailable = "inventory_manufacturing_quantity_profile_unavailable";
    public const string Unavailable = "inventory_manufacturing_realization_unavailable";

    /// <summary>B-01: the plan input asks for more than the label's Free kg left after every active allocation.</summary>
    public const string AllocationInsufficientFreeStock = "inventory_manufacturing_allocation_insufficient_free_stock";

    /// <summary>
    /// URT-D22: the stock owner is not the one the plan input names (company stock, or that customer's). URT-D122: or it is not the
    /// owner of the order's other parent rolls; one order takes in the material of one owner only.
    /// </summary>
    public const string AllocationOwnerMismatch = "inventory_manufacturing_allocation_owner_mismatch";

    /// <summary>The named allocation is not an active plan input of this label.</summary>
    public const string AllocationNotUsable = "inventory_manufacturing_allocation_not_usable";

    /// <summary>API-21: an input issue may not take more than the remaining kg of its own allocation.</summary>
    public const string AllocationExceeded = "inventory_manufacturing_allocation_exceeded";

    public static bool IsDefined(int status, string code) => status switch
    {
        400 => code is InvalidRequest or InvalidVersion or InvalidQuantity,
        404 => code == InvalidReference,
        409 => code is LabelVersionConflict or ParentLabelNotReleasable or ParentLabelContextConflict
            or PhysicalStockInsufficient or ParentInputNotIssued or ReturnExceedsIssued or OutputLabelAlreadyRegistered
            or OutputLotOrLabelConflict or IdempotencyConflict or ConcurrentChange or AllocationInsufficientFreeStock
            or AllocationOwnerMismatch or AllocationNotUsable or AllocationExceeded,
        503 => code is QuantityProfileUnavailable or Unavailable,
        _ => false,
    };
}

public sealed class InventoryManufacturingRealizationException : Exception
{
    private InventoryManufacturingRealizationException(int status, string code,
        InventoryManufacturingStockShortfallV1? stockShortfall,
        InventoryManufacturingPlanAllocationShortfallV1? planAllocationShortfall = null, Exception? innerException = null) : base(code, innerException)
    {
        Status = status;
        Code = code;
        StockShortfall = stockShortfall;
        PlanAllocationShortfall = planAllocationShortfall;
    }

    public int Status { get; }
    public string Code { get; }

    /// <summary>
    /// SAT-D318: set only on a <see cref="InventoryManufacturingRealizationCodesV1.PhysicalStockInsufficient"/> refusal
    /// of an input issue, naming the refused issue and the stock it would have taken below zero. Null on every other
    /// refusal, and on this one when the detail could not be built; the code alone stays the stable reason.
    /// </summary>
    public InventoryManufacturingStockShortfallV1? StockShortfall { get; }

    /// <summary>Only a verified single-position plan-allocation insufficient-free-stock refusal carries this measurement.</summary>
    public InventoryManufacturingPlanAllocationShortfallV1? PlanAllocationShortfall { get; }

    public static InventoryManufacturingRealizationException RefusedPlanAllocation(int status, string code,
        InventoryManufacturingPlanAllocationShortfallV1 shortfall)
    {
        ArgumentNullException.ThrowIfNull(shortfall);
        return status == 409 && code == InventoryManufacturingRealizationCodesV1.AllocationInsufficientFreeStock
            ? new(status, code, stockShortfall: null, planAllocationShortfall: shortfall)
            : throw new InvalidOperationException("Only the plan-allocation free-stock refusal carries this shortfall.");
    }

    public static InventoryManufacturingRealizationException Refused(int status, string code, Exception? innerException = null) =>
        InventoryManufacturingRealizationCodesV1.IsDefined(status, code)
            ? new(status, code, stockShortfall: null, innerException: innerException)
            : throw new InvalidOperationException(
                "Inventory manufacturing-realization refusal is outside its closed contract.");

    /// <summary>
    /// The physical-stock refusal with its detail. The detail belongs to exactly that refusal, so any other status or
    /// code is outside the closed contract.
    /// </summary>
    public static InventoryManufacturingRealizationException Refused(int status, string code,
        InventoryManufacturingStockShortfallV1 stockShortfall, Exception? innerException = null)
    {
        ArgumentNullException.ThrowIfNull(stockShortfall);
        return status == 409 && code == InventoryManufacturingRealizationCodesV1.PhysicalStockInsufficient
            ? new(status, code, stockShortfall, innerException: innerException)
            : throw new InvalidOperationException(
                "Only the physical-stock refusal of the manufacturing-realization contract carries a stock shortfall.");
    }

    /// <summary>
    /// B-03: a V2 participant refusal. The V2 code set is the V1 set plus the V2-only codes; the V1 closed set and
    /// <see cref="Refused"/> stay unchanged, so a V1 caller can never observe a V2-only code.
    /// </summary>
    public static InventoryManufacturingRealizationException RefusedV2(int status, string code, Exception? innerException = null) =>
        InventoryManufacturingRealizationCodesV2.IsDefined(status, code)
            ? new(status, code, stockShortfall: null, innerException: innerException)
            : throw new InvalidOperationException(
                "Inventory manufacturing-realization V2 refusal is outside its closed contract.");

    /// <summary>
    /// F-009 D1: an output-reversal participant refusal. Its code set is the V1 set plus the reversal-only codes; the
    /// V1 and V2 closed sets stay unchanged, so neither caller can observe a reversal-only code.
    /// </summary>
    public static InventoryManufacturingRealizationException RefusedOutputReversal(int status, string code, Exception? innerException = null) =>
        InventoryManufacturingOutputReversalCodesV1.IsDefined(status, code)
            ? new(status, code, stockShortfall: null, innerException: innerException)
            : throw new InvalidOperationException(
                "Inventory manufacturing output-reversal refusal is outside its closed contract.");
}

/// <summary>
/// The refused movement and the stock it would have taken below zero (owner decision of 2026-11-13, SAT-D318: no
/// operation takes physical stock below zero, and the refusal says which operation and where). It names the causing
/// source and its line, the label with its product, and the stored location when the label still has one.
/// <para>
/// <see cref="FreePhysicalKg"/> is the physical kg of the bucket the line would take from, just before it.
/// <see cref="ReservedKg"/> is set only when the refusing check counted other demands' active reservations against
/// that bucket (zero when it found none); a refusal from the stock ledger itself counts no reservation and leaves it
/// null. <see cref="AvailableKg"/> is what the line could have taken: the free physical kg less those reservations,
/// never below zero (<see cref="StockAllocation.Unreserved"/>, the rule allocation creation and the stock position read
/// use), and always less than <see cref="RequestedKg"/>. These quantities are Inventory's own figures for the
/// participant's host: whether a caller may see them is the host's disclosure decision, not this contract's. Building
/// one records nothing; a durable record of the refused attempt is a later slice.
/// </para>
/// </summary>
public sealed record InventoryManufacturingStockShortfallV1
{
    public InventoryManufacturingStockShortfallV1(StockMovementKind movementKind, string sourceKind, Guid sourceId,
        Guid? sourceLineId, Guid labelId, Guid productId, Guid? locationId, Kilograms requestedKg,
        Kilograms freePhysicalKg, Kilograms? reservedKg)
    {
        if (!Enum.IsDefined(movementKind))
        {
            throw new ArgumentOutOfRangeException(nameof(movementKind), "The movement kind is not defined.");
        }

        if (string.IsNullOrWhiteSpace(sourceKind) || sourceKind.Length > StockSourceReference.MaximumKindLength
            || sourceKind != sourceKind.Trim())
        {
            throw new ArgumentException("The source kind is a stored, trimmed source token.", nameof(sourceKind));
        }

        if (sourceId == Guid.Empty || sourceLineId == Guid.Empty || labelId == Guid.Empty || productId == Guid.Empty
            || locationId == Guid.Empty)
        {
            throw new ArgumentException("A shortfall names only real identities.");
        }

        if (requestedKg.Value <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(requestedKg), "A refused line always asks for a positive mass.");
        }

        var usable = reservedKg is { } reserved ? StockAllocation.Unreserved(freePhysicalKg, reserved) : freePhysicalKg;
        if (usable >= requestedKg)
        {
            throw new ArgumentOutOfRangeException(nameof(requestedKg),
                "A shortfall exists only while the usable kg are less than the requested kg.");
        }

        MovementKind = movementKind;
        SourceKind = sourceKind;
        SourceId = sourceId;
        SourceLineId = sourceLineId;
        LabelId = labelId;
        ProductId = productId;
        LocationId = locationId;
        RequestedKg = requestedKg;
        AvailableKg = usable;
        FreePhysicalKg = freePhysicalKg;
        ReservedKg = reservedKg;
    }

    public StockMovementKind MovementKind { get; }

    /// <summary>The causing module's stored source token, e.g. <c>manufacturing.input-issue</c>.</summary>
    public string SourceKind { get; }

    public Guid SourceId { get; }

    public Guid? SourceLineId { get; }

    public Guid LabelId { get; }

    public Guid ProductId { get; }

    /// <summary>The stored location of the label's stock; null when the label holds no stock anywhere.</summary>
    public Guid? LocationId { get; }

    public Kilograms RequestedKg { get; }

    /// <summary>The usable kg the line could have taken: free physical less other demands' active reservations.</summary>
    public Kilograms AvailableKg { get; }

    public Kilograms FreePhysicalKg { get; }

    public Kilograms? ReservedKg { get; }
}

public static class InventoryManufacturingRealizationContractV1
{
    private const int IdentityMaximumLength = 128;

    public const string InputIssueSourceKind = "manufacturing.input-issue";
    public const string InputReturnSourceKind = "manufacturing.input-return";
    public const string OutputSourceKind = "manufacturing.output-declaration";
    public const string InputIssueCommandName = "inventory.manufacturing-input-issue.stage.v1";
    public const string InputReturnCommandName = "inventory.manufacturing-input-return.stage.v1";
    public const string OutputCommandName = "inventory.manufacturing-output-declaration.stage.v1";

    public static Kilograms Validate(InventoryManufacturingInputIssueRequestV1 request,
        InventoryCommandMetadata metadata, Guid enlistedCompanyId)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateInput(request.CompanyId, request.ManufacturingOrderId, request.IssueId,
            request.ManufacturingOrderVersionAfter, request.ParentLabelId, request.ExpectedParentLabelVersion,
            request.MovementId, request.OccurredAtUtc, metadata, enlistedCompanyId);
        if ((request.AllocationId is null) != (request.PlanId is null)
            || request.AllocationId == Guid.Empty || request.PlanId == Guid.Empty || request.PieceCount is < 0)
        {
            throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidRequest);
        }

        return Quantity(request.QuantityKg);
    }

    public static Kilograms Validate(InventoryManufacturingInputReturnRequestV1 request,
        InventoryCommandMetadata metadata, Guid enlistedCompanyId)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateInput(request.CompanyId, request.ManufacturingOrderId, request.ReturnId,
            request.ManufacturingOrderVersionAfter, request.ParentLabelId, request.ExpectedParentLabelVersion,
            request.MovementId, request.OccurredAtUtc, metadata, enlistedCompanyId);
        RequireDistinctMovement(request.ReturnId, request.MovementId);
        if (request.SourceIssueMovementId == Guid.Empty || request.PieceCount is < 0)
            throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidRequest);
        return Quantity(request.QuantityKg);
    }

    public static Kilograms Validate(InventoryManufacturingOutputRequestV1 request,
        InventoryCommandMetadata metadata, Guid enlistedCompanyId)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateInput(request.CompanyId, request.ManufacturingOrderId, request.OutputId,
            request.ManufacturingOrderVersionAfter, request.ParentLabelId, request.ExpectedParentLabelVersion,
            request.MovementId, request.OccurredAtUtc, metadata, enlistedCompanyId);
        RequireDistinctMovement(request.OutputId, request.MovementId);
        if (request.ProductId == Guid.Empty || request.LotId == Guid.Empty || request.LabelId == Guid.Empty
            || request.OwnerId == Guid.Empty || request.CustodianId == Guid.Empty || request.LocationId == Guid.Empty
            || request.RequiredDocuments is null || !Enum.IsDefined(request.OwnerKind)
            || !Enum.IsDefined(request.CustodianKind) || !Enum.IsDefined(request.InitialBlock)
            || request.PieceCount is <= 0)
        {
            throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidRequest);
        }

        RequireToken(request.OutputClass, 64);
        RequireToken(request.ExpectedProductVersion, 128);
        RequireToken(request.LabelCode, 64);
        RequireOptional(request.HeatNumber, 64);
        RequireOptional(request.CoilNumber, 64);
        foreach (var document in request.RequiredDocuments)
        {
            RequireToken(document, 64);
        }

        return Quantity(request.QuantityKg);
    }

    private static void ValidateInput(Guid companyId, Guid orderId, Guid factId,
        string manufacturingOrderVersionAfter, Guid parentLabelId, string expectedParentLabelVersion,
        Guid movementId, DateTimeOffset occurredAtUtc, InventoryCommandMetadata metadata, Guid enlistedCompanyId)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (enlistedCompanyId == Guid.Empty || companyId == Guid.Empty || orderId == Guid.Empty
            || factId == Guid.Empty || parentLabelId == Guid.Empty || movementId == Guid.Empty
            || occurredAtUtc.Offset != TimeSpan.Zero)
        {
            throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidRequest);
        }

        if (companyId != enlistedCompanyId)
        {
            throw Refused(404, InventoryManufacturingRealizationCodesV1.InvalidReference);
        }

        RequireVersion(manufacturingOrderVersionAfter);
        RequireVersion(expectedParentLabelVersion);
        RequireMetadata(metadata);
    }

    private static void RequireDistinctMovement(Guid factId, Guid movementId)
    {
        if (factId == movementId)
        {
            throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidRequest);
        }
    }

    internal static Kilograms Quantity(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 40
            || value.Any(character => !char.IsAsciiDigit(character) && character != '.')
            || !decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)
            || !string.Equals(parsed.ToString("0.###", CultureInfo.InvariantCulture), value,
                StringComparison.Ordinal))
        {
            throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidQuantity);
        }

        try
        {
            return Kilograms.Positive(parsed);
        }
        catch (InventoryRuleException)
        {
            throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidQuantity);
        }
    }

    internal static void RequireVersion(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 19 || value[0] is < '1' or > '9'
            || value.Any(character => character is < '0' or > '9')
            || !long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidVersion);
        }
    }

    internal static void RequireMetadata(InventoryCommandMetadata metadata)
    {
        RequireIdentity(metadata.ActorId);
        RequireIdentity(metadata.PermissionCode);
        RequireIdentity(metadata.CorrelationId);
        RequireIdentity(metadata.IdempotencyKey);
        RequireIdentity(metadata.SourceChannel);
        if (metadata.CausationId is not null) RequireIdentity(metadata.CausationId);
        if (metadata.RoleCodes is null || metadata.RoleCodes.Any(role => !ValidIdentity(role)))
        {
            throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidRequest);
        }
    }

    private static void RequireIdentity(string? value)
    {
        if (!ValidIdentity(value))
        {
            throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidRequest);
        }
    }

    private static bool ValidIdentity(string? value) => !string.IsNullOrWhiteSpace(value)
        && value.Length <= IdentityMaximumLength
        && string.Equals(value, value.Trim(), StringComparison.Ordinal)
        && !value.Any(char.IsControl);

    private static void RequireToken(string? value, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximumLength
            || !string.Equals(value, value.Trim(), StringComparison.Ordinal) || value.Any(char.IsControl))
        {
            throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidRequest);
        }
    }

    private static void RequireOptional(string? value, int maximumLength)
    {
        if (value is not null) RequireToken(value, maximumLength);
    }

    private static InventoryManufacturingRealizationException Refused(int status, string code) =>
        InventoryManufacturingRealizationException.Refused(status, code);
}
