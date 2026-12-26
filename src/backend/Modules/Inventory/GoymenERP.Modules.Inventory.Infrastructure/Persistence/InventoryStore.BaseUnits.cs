using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryStore
{
    private readonly Dictionary<Guid, DateOnly> receiptLabelBusinessDates = [];
    private readonly Dictionary<Guid, int> costClasses = [];

    /// <summary>The class a new label of the company's own goods is born with (URT-D128).</summary>
    internal void UseCostClass(Guid labelId, int costClass) => costClasses.Add(labelId, costClass);

    private readonly Dictionary<Guid, DateOnly> receiptMovementBusinessDates = [];
    // Native owner declaration only; the business day is retained in the immutable V2 command source.
    internal void UseReceiptBusinessDate(Guid labelId, Guid movementId, DateOnly businessDate)
    {
        if (labelId == Guid.Empty || movementId == Guid.Empty || businessDate == default)
            throw new ArgumentException("The native receipt business date and identities are required.");
        receiptLabelBusinessDates.Add(labelId, businessDate);
        receiptMovementBusinessDates.Add(movementId, businessDate);
    }

    private async Task RequireBaseUnitProductAsync(MaterialLabel label, StockBaseUnitBindingV1 binding,
        DateOnly effectiveOn, CancellationToken cancellationToken)
    {
        var source = baseUnitProducts is null || string.IsNullOrWhiteSpace(label.ProductVersion) ? null
            : await baseUnitProducts.ReadAsync(label.ProductId, label.ProductVersion, effectiveOn, cancellationToken);
        if (source is null || source.CompanyId != label.CompanyId || source.ProductId != label.ProductId
            || source.ProductVersion != label.ProductVersion || source.EffectiveOn != effectiveOn
            || source.UnitId != binding.UnitId || source.UnitProfileId != binding.ProfileId
            || source.UnitProfileVersion != binding.ProfileVersion || source.QuantityScale != binding.Scale)
            throw Refused(InventoryStoreCodes.LabelConflict, "The native Product/Settings physical unit proof is unavailable or changed.");
    }

    private static StockBaseUnitBindingV1? ReadBaseUnitBinding(LabelRow row) => row.StockQuantityKind switch
    {
        1 when row.StockUnitId is null && row.StockUnitProfileId is null && row.StockUnitProfileVersion is null
            && row.StockQuantityScale is null => null,
        2 when row.StockUnitId is { } unit && row.StockUnitProfileId is { } profile
            && row.StockUnitProfileVersion is { } version && row.StockQuantityScale is { } scale =>
                new StockBaseUnitBindingV1(row.CompanyId, unit, profile, version, scale),
        _ => throw new InvalidOperationException("The stored label physical unit identity is invalid."),
    };

    internal static StockBalance StoredBalance(BalanceStorageRow row, MaterialLabel label)
    {
        var position = Position(row.CompanyId, row.OwnerKind, row.OwnerId, row.CustodianKind, row.CustodianId,
            row.LocationId, label, row.Block);
        if (row is BalanceRow kilograms && label.BaseUnitBinding is null)
            return new StockBalance(position, Kilograms.Of(kilograms.QuantityKg),
                kilograms.PieceCount is { } pieces ? PieceCount.Of(pieces) : null);
        if (row is BaseUnitBalanceRow neutral)
        {
            var binding = new StockBaseUnitBindingV1(row.CompanyId, neutral.UnitId, neutral.UnitProfileId,
                neutral.UnitProfileVersion, neutral.QuantityScale);
            if (binding == label.BaseUnitBinding) return StockBalance.InBaseUnit(position, binding, neutral.BaseQuantity);
        }
        throw new InvalidOperationException("The stored balance does not match its immutable label unit identity.");
    }

    private static StockMovementLine StoredMovementLine(MovementLineStorageRow row, MaterialLabel label)
    {
        var position = Position(row.CompanyId, row.OwnerKind, row.OwnerId, row.CustodianKind, row.CustodianId,
            row.LocationId, label, row.Block);
        if (row is MovementLineRow kilograms && label.BaseUnitBinding is null)
            return new StockMovementLine(position, (StockDirection)row.Direction, Kilograms.Positive(kilograms.QuantityKg),
                kilograms.PieceCount is { } pieces ? PieceCount.Of(pieces) : null);
        if (row is BaseUnitMovementLineRow neutral)
        {
            var binding = new StockBaseUnitBindingV1(row.CompanyId, neutral.UnitId, neutral.UnitProfileId,
                neutral.UnitProfileVersion, neutral.QuantityScale);
            if (binding == label.BaseUnitBinding)
                return StockMovementLine.InBaseUnit(position, (StockDirection)row.Direction, binding, neutral.BaseQuantity);
        }
        throw new InvalidOperationException("The stored movement does not match its immutable label unit identity.");
    }

    private static void RequireBaseQuantityFits(decimal quantity)
    {
        if (quantity < 0m || quantity >= StockPhysicalQuantityV1.MaximumStorageMagnitudeExclusive
            || decimal.Round(quantity, StockPhysicalQuantityV1.MaximumStorageScale) != quantity)
            throw Refused(InventoryStoreCodes.ValueDoesNotFit, "The physical quantity cannot be stored exactly; it is never rounded.");
    }
}
