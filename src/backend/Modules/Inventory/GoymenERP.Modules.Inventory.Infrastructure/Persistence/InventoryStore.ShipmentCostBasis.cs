using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryStore
{
    /// <summary>
    /// A shipment or a production issue that leaves without a cost in Turkish lira keeps the stock it left, in the same save. <paramref name="pool"/> is that
    /// stock before the shipment, a valueless weighing difference already left out.
    /// </summary>
    private void RecordShipmentCostBasis(StockMovement movement, MovementCostStampRow stamp, CostPool pool, decimal valuelessKg)
    {
        if (movement.Source.Kind is not (StockMovementSourceKinds.DefiniteShipment or InventoryManufacturingRealizationContractV1.InputIssueSourceKind)
            || movement.Kind != StockMovementKind.Issue || stamp.Reason == StockOutsideCompanyCostPool
            || stamp.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira
            || stamp.Status == (int)InventoryMovementCostStampStatusV1.Known)
        {
            return;
        }

        var labelId = movement.Lines[0].Position.LabelId;
        string? manual = pool switch
        {
            { SourceReadable: false } => InventoryWaitingShipmentCostReasonsV1.CostSourceUnreadable,
            { IsConsistent: true } => null,
            { ExactPosition: null, Reason: null } => InventoryWaitingShipmentCostReasonsV1.StockWithoutCostRecord,
            _ => InventoryWaitingShipmentCostReasonsV1.CostRecordInconsistent,
        };
        dbContext.ShipmentCostBases.Add(new ShipmentCostBasisRow
        {
            CompanyId = movement.CompanyId,
            MovementId = movement.Id,
            WeighingEntryMovementId = valuelessKg > 0m ? weighingEntries[movement.Id].EntryMovementId : null,
            WeighingEntryKg = valuelessKg,
            ManualReason = manual,
            BasisJson = manual is null ? JsonSerializer.Serialize(new StoredShipmentCostBasis(StoredShipmentCostBasis.CurrentFormat,
                pool.PhysicalKg, InventoryExactCostRatioV1.From(pool.CostedKg),
                InventoryExactCostRatioV1.From(pool.ExactPosition?.Value ?? ExactCostRatio.Of(0m)),
                [.. pool.UnpricedRoots
                    .Select(root => (Root: root, Kg: root.Kg.Subtract(
                        root.LabelShares.GetValueOrDefault(labelId, ExactCostRatio.Of(0m)).Multiply(valuelessKg))))
                    .Where(part => part.Kg.Sign > 0)
                    .Select(part => new StoredShipmentCostBasisPart(part.Root.MovementId, part.Root.LineNumber,
                        InventoryExactCostRatioV1.From(part.Kg), InventoryExactCostRatioV1.From(part.Root.UnpricedShare),
                        part.Root.CountedInvoiceEvents))]), CostJson) : null,
            RecordedAtUtc = stamp.RecordedAtUtc,
        });
    }
}
