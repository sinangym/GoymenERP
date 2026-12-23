using System.Globalization;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Quantities;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// A single-use Inventory participant borrowed by the central host's already-open definite-shipment
/// transaction. The eventual Inventory runtime implementation owns enlistment; this application
/// contract exposes no database handle and cannot create an independent transaction. It stages the
/// allocation consumption, one stock exit, audit and outbox, and never commits the host attempt.
/// </summary>
public interface IInventoryDefiniteShipmentParticipantV1 : IAsyncDisposable
{
    Task<InventoryDefiniteShipmentResultV1> StageAsync(
        InventoryDefiniteShipmentRequestV1 request,
        InventoryCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The exact Inventory facts carried by a definite shipment. The allocation is the authority for
/// the physical label and position; owner, custodian and location are deliberately not accepted
/// from Logistics. Quantity is lossless kg text and is consumed exactly as supplied. <c>PieceCount</c> (KLN-D119, AK-2) is
/// the number of pieces leaving a piece-tracking label: required for such a label (omitted → refused, fail-closed) and
/// refused on a kg-only label; both answer 400 <see cref="InventoryDefiniteShipmentCodesV1.InvalidQuantity"/>. Callers before
/// AK-4 omit it and kg-only labels ship exactly as before.
/// <para>
/// <c>WeighingDifferenceLimit</c> (SAT-D322) is the owner's Settings rate as a decimal fraction ("0.005" is 0.5 %). When the scale
/// read more than the label's live stock, the missing kilograms enter that label with the shipment (SAT-D530), at the limit and
/// above it too: the limit decides in Logistics whether the invoice waits. Without it the shipment is refused as before. Settings
/// keeps this rate as a percentage ("0.5"), so the caller divides it by 100. A value that is not above 0 and below
/// <see cref="InventoryDefiniteShipmentContractV1.ImplausibleWeighingDifferenceLimit"/> counts as no limit: it is a caller's
/// percentage sent undivided.
/// </para>
/// <para>
/// <c>WeighingExcessKg</c> (SAT-D319) is what the scale read above the reservation: while the label physically holds the weight, up
/// to that many kilograms come from the label itself and nothing enters. Only above the label's stock does the limit's entry apply.
/// </para>
/// </summary>
public sealed record InventoryDefiniteShipmentRequestV1(
    Guid CompanyId,
    Guid ShipmentId,
    Guid LoadingInstructionId,
    Guid LoadingInstructionLineId,
    Guid AllocationId,
    string ExpectedAllocationVersion,
    Guid LabelId,
    string ExpectedLabelVersion,
    Guid MovementId,
    string QuantityKg,
    DateTimeOffset OccurredAtUtc,
    int? PieceCount = null,
    string? WeighingDifferenceLimit = null,
    string? WeighingExcessKg = null);

/// <summary>
/// Inventory's staged answer. It is uncommitted until the host atomically persists the Logistics
/// shipped share and commits its transaction. A replay returns the original identities and
/// versions without a second consumption, movement, audit or outbox message.
/// <para>
/// <c>WeighingEntryKg</c> is the weighing difference that entered with this shipment ("0" = none; null = a shipment recorded before
/// the rule, so unknown), <c>PhysicalKgBefore</c> the label's stock before it, <c>WeighingRaisedKg</c> what the allocation was raised by.
/// </para>
/// </summary>
public sealed record InventoryDefiniteShipmentResultV1(
    Guid CompanyId,
    Guid ShipmentId,
    Guid AllocationId,
    string AllocationVersion,
    string RemainingAllocatedKg,
    Guid LabelId,
    string LabelVersion,
    Guid MovementId,
    Guid OutboxMessageId,
    bool IsReplay,
    string OriginalCorrelationId,
    string? WeighingEntryKg = null,
    string? PhysicalKgBefore = null,
    Guid? WeighingEntryMovementId = null,
    string? WeighingRaisedKg = null);

/// <summary>Closed refusal channel of the Inventory participant. No code discloses another company's facts.</summary>
public static class InventoryDefiniteShipmentCodesV1
{
    public const string InvalidRequest = "inventory_definite_shipment_invalid_request";
    public const string InvalidVersion = "inventory_definite_shipment_version_invalid";
    public const string InvalidQuantity = "inventory_definite_shipment_quantity_invalid";
    public const string InvalidReference = "inventory_definite_shipment_invalid_reference";
    public const string AllocationVersionConflict = "inventory_allocation_version_conflict";
    public const string LabelVersionConflict = "inventory_label_version_conflict";
    public const string AllocationState = "inventory_allocation_state_conflict";
    public const string AllocationLabelMismatch = "inventory_allocation_label_mismatch";
    public const string AllocationInsufficient = "inventory_allocation_insufficient";
    public const string LabelNotReleasable = "inventory_label_not_releasable";
    public const string PhysicalStockInsufficient = "inventory_physical_stock_insufficient";

    /// <summary>
    /// The allocation's position is not owned AND held by this company (a customer-owned or fason-held piece);
    /// a definite shipment never consumes it (<see cref="InventorySalesOwnershipGuardV1"/>).
    /// </summary>
    public const string OwnerNotCompany = "inventory_definite_shipment_owner_not_company";

    /// <summary>SAT-D319: the label has not enough free kilograms for the real weighing difference.</summary>
    public const string WeighingStockShort = "inventory_definite_shipment_weighing_stock_short";

    public const string IdempotencyConflict = "inventory_definite_shipment_idempotency_conflict";
    public const string ConcurrentChange = "inventory_definite_shipment_concurrent_change";
    public const string Unavailable = "inventory_definite_shipment_unavailable";

    public static IReadOnlySet<string> Status400Codes { get; } = Set(InvalidRequest, InvalidVersion, InvalidQuantity);
    public static IReadOnlySet<string> Status404Codes { get; } = Set(InvalidReference);
    public static IReadOnlySet<string> Status409Codes { get; } = Set(AllocationVersionConflict, LabelVersionConflict,
        AllocationState, AllocationLabelMismatch, AllocationInsufficient, LabelNotReleasable,
        PhysicalStockInsufficient, OwnerNotCompany, WeighingStockShort, IdempotencyConflict, ConcurrentChange);
    public static IReadOnlySet<string> Status503Codes { get; } = Set(Unavailable);

    public static bool IsDefined(int status, string code) => status switch
    {
        400 => Status400Codes.Contains(code),
        404 => Status404Codes.Contains(code),
        409 => Status409Codes.Contains(code),
        503 => Status503Codes.Contains(code),
        _ => false,
    };

    private static IReadOnlySet<string> Set(params string[] codes) => codes.ToHashSet(StringComparer.Ordinal);
}

public sealed class InventoryDefiniteShipmentException : Exception
{
    private InventoryDefiniteShipmentException(int status, string code, Exception? innerException = null) : base(code, innerException)
    {
        Status = status;
        Code = code;
    }

    public int Status { get; }
    public string Code { get; }

    public static InventoryDefiniteShipmentException Refused(int status, string code, Exception? innerException = null) =>
        InventoryDefiniteShipmentCodesV1.IsDefined(status, code)
            ? new(status, code, innerException)
            : throw new InvalidOperationException("Inventory definite-shipment refusal is outside its closed contract.");

    /// <summary>The separate subcontract command's closed refusals; the normal Sale refusal contract stays unchanged.</summary>
    public static InventoryDefiniteShipmentException RefusedSubcontract(int status, string code, Exception? innerException = null) =>
        InventoryDefiniteShipmentCodesV1.IsDefined(status, code) || (status, code) is
            (400, InventorySubcontractDeliveryContractV1.Invalid) or
            (404, InventorySubcontractDeliveryContractV1.SourceMismatch) or
            (409, InventorySubcontractDeliveryContractV1.SourceMismatch) or
            (409, InventorySubcontractDeliveryContractV1.OwnerMismatch) or
            (409, InventoryAllocationCodesV1.InsufficientFreeStock) or
            (409, GoymenERP.BuildingBlocks.Concurrency.SalesOrderLineSerializationLockContractV1.BusyCode) or
            (503, InventorySubcontractDeliveryContractV1.SourceMismatch) or
            (503, InventoryDefiniteShipmentCodesV1.PhysicalStockInsufficient) or
            (503, InventorySubcontractDeliveryContractV1.Unavailable)
            ? new(status, code, innerException)
            : throw new InvalidOperationException("Inventory subcontract-delivery refusal is outside its closed contract.");
}

/// <summary>
/// Shape validation shared by the owner implementation and contract tests. It chooses no allocation,
/// shipment, unit or partial-shipment policy. Stored allocation, label, balance and authority facts
/// are intentionally left to the enlisted implementation and are fail-closed when unavailable.
/// </summary>
public static class InventoryDefiniteShipmentContractV1
{
    private const int IdentityMaximumLength = 128;

    public static Kilograms Validate(
        InventoryDefiniteShipmentRequestV1 request,
        InventoryCommandMetadata metadata,
        Guid enlistedCompanyId)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);

        if (enlistedCompanyId == Guid.Empty || request.CompanyId == Guid.Empty
            || request.ShipmentId == Guid.Empty || request.LoadingInstructionId == Guid.Empty
            || request.LoadingInstructionLineId == Guid.Empty || request.AllocationId == Guid.Empty
            || request.LabelId == Guid.Empty || request.MovementId == Guid.Empty)
        {
            throw Refused(400, InventoryDefiniteShipmentCodesV1.InvalidRequest);
        }

        if (request.CompanyId != enlistedCompanyId)
        {
            throw Refused(404, InventoryDefiniteShipmentCodesV1.InvalidReference);
        }

        RequireVersion(request.ExpectedAllocationVersion);
        RequireVersion(request.ExpectedLabelVersion);

        if (request.OccurredAtUtc.Offset != TimeSpan.Zero)
        {
            throw Refused(400, InventoryDefiniteShipmentCodesV1.InvalidRequest);
        }

        RequireMetadata(metadata);
        _ = WeighingDifferenceLimit(request);
        try
        {
            if (string.IsNullOrEmpty(request.QuantityKg) || request.QuantityKg.Length > 40
                || !request.QuantityKg.All(character => char.IsAsciiDigit(character) || character == '.')
                || !decimal.TryParse(request.QuantityKg, NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var value)
                || value <= 0m)
            {
                throw Refused(400, InventoryDefiniteShipmentCodesV1.InvalidQuantity);
            }

            return Kilograms.Positive(value);
        }
        catch (InventoryRuleException exception) when (exception.Code is
            InventoryRuleCodes.KilogramPrecisionExceeded or InventoryRuleCodes.QuantityNotPositive)
        {
            throw Refused(400, InventoryDefiniteShipmentCodesV1.InvalidQuantity);
        }
    }

    /// <summary>A guard against a percentage sent as a fraction, not the owner's limit: 10 % and more is never taken.</summary>
    public const decimal ImplausibleWeighingDifferenceLimit = 0.1m;

    /// <summary>The limit as a fraction, or null when the caller gave none or an implausible one. Text that is no number is refused.</summary>
    public static decimal? WeighingDifferenceLimit(InventoryDefiniteShipmentRequestV1 request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.WeighingDifferenceLimit is not { } text)
        {
            return null;
        }

        return text.Length is > 0 and <= 20 && text.All(character => char.IsAsciiDigit(character) || character == '.')
            && decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var limit)
            ? limit is > 0m and < ImplausibleWeighingDifferenceLimit ? limit : null
            : throw Refused(400, InventoryDefiniteShipmentCodesV1.InvalidRequest);
    }

    private static void RequireVersion(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 19 || value[0] is < '1' or > '9'
            || value.Any(character => character is < '0' or > '9')
            || !long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            throw Refused(400, InventoryDefiniteShipmentCodesV1.InvalidVersion);
        }
    }

    private static void RequireMetadata(InventoryCommandMetadata metadata)
    {
        if (!ValidIdentity(metadata.ActorId) || !ValidIdentity(metadata.PermissionCode)
            || !ValidIdentity(metadata.CorrelationId) || !ValidIdentity(metadata.IdempotencyKey)
            || !ValidIdentity(metadata.SourceChannel)
            || metadata.CausationId is not null && !ValidIdentity(metadata.CausationId)
            || metadata.RoleCodes is null || metadata.RoleCodes.Any(role => !ValidIdentity(role)))
        {
            throw Refused(400, InventoryDefiniteShipmentCodesV1.InvalidRequest);
        }
    }

    private static bool ValidIdentity(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && string.Equals(value, value.Trim(), StringComparison.Ordinal)
        && value.Length <= IdentityMaximumLength
        && !value.Any(char.IsControl);

    private static InventoryDefiniteShipmentException Refused(int status, string code) =>
        InventoryDefiniteShipmentException.Refused(status, code);
}
