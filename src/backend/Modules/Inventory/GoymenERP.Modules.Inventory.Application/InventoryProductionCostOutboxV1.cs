using System.Globalization;
using System.Text.Json.Serialization;
using GoymenERP.Modules.Inventory.Domain.Costing;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// What Accounting needs for goods in production (152): each material movement of an order, and the material cost of its outputs once the
/// closing has a cost. Material only: labour and overhead are not in it. A higher revision of the same record replaces the lower one.
/// </summary>
public static class InventoryProductionCostOutboxV1
{
    public const string MaterialRecordedEventType = "inventory.production-material.recorded.v1";
    public const string OutputCostRecordedEventType = "inventory.production-output-cost.recorded.v1";
    public const int SchemaVersion = 1;
    public const string MaterialAggregateType = "Inventory.StockMovement";
    public const string OutputCostAggregateType = "Inventory.ManufacturingCostGeneration";
    public const string MaterialSourceOperation = "inventory.production-material.record.v1";
    public const string MaterialOnly = "MaterialOnly";
}

[JsonConverter(typeof(JsonStringEnumConverter<ProductionMaterialDirectionV1>))]
public enum ProductionMaterialDirectionV1 { Issue = 1, Return = 2 }

/// <summary><c>Waiting</c>: ours, no cost yet, never zero. <c>NotOurs</c>: somebody else's goods, never an amount.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProductionMaterialTlStatusV1>))]
public enum ProductionMaterialTlStatusV1 { Known = 1, Waiting = 2, NotOurs = 3 }

/// <summary>Whether the goods were here at the opening count. <c>Unknown</c>: a merged label holds both.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<StockOriginV1>))]
public enum StockOriginV1 { Opening = 1, Period = 2, Unknown = 3 }

[JsonConverter(typeof(JsonStringEnumConverter<ProductionOutputCostStateV1>))]
public enum ProductionOutputCostStateV1 { Recognized = 1, Reversed = 2 }

/// <summary>
/// <c>Stock</c>: the amount went into the scrap label. <c>SeparateExpense</c>: the amount left the product cost as an expense and is on no
/// label. <c>LossOnly</c>: process loss; kilograms without an amount, its cost stays in the products.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProductionScrapCostKindV1>))]
public enum ProductionScrapCostKindV1 { Stock = 1, SeparateExpense = 2, LossOnly = 3 }

/// <param name="SourceMovementId">On a return: the issue whose cost it takes back; null when it is not known.</param>
/// <param name="RecordedBy">Who recorded the movement; a later revision keeps it.</param>
/// <param name="TlAmount">The exact amount; <paramref name="TlAmountRounded"/> is the same to four decimals. Both null unless known.</param>
public sealed record InventoryProductionMaterialRecordedV1(Guid CompanyId, Guid OrderId, Guid MovementId, long Revision,
    ProductionMaterialDirectionV1 Direction, Guid? SourceMovementId, Guid LabelId, Guid ProductId, Guid LocationId, string OwnerKind,
    Guid OwnerId, string QuantityKg, ProductionMaterialTlStatusV1 TlStatus, InventoryExactCostRatioV1? TlAmount, string? TlAmountRounded,
    string AccountClass, StockOriginV1 Origin, DateTimeOffset OccurredAtUtc, string CorrelationId, string RecordedBy);

public sealed record InventoryProductionCostInputV1(Guid MovementId, ProductionMaterialDirectionV1 Direction, Guid? SourceMovementId,
    Guid LabelId, string QuantityKg);

public sealed record InventoryProductionCostOutputV1(Guid OutputId, Guid MovementId, Guid LabelId, Guid ProductId, string QuantityKg,
    string TlAmount, string AccountClass);

/// <param name="MovementId">Null, with the label and the product, for process loss.</param>
public sealed record InventoryProductionCostScrapV1(ProductionScrapCostKindV1 Kind, Guid? MovementId, Guid? LabelId, Guid? ProductId,
    string QuantityKg, string? TlAmount);

/// <summary>
/// <paramref name="InputTotalTl"/> always equals the outputs' amounts plus the scrap's. <paramref name="ConsumedTlDifference"/> is the part
/// of the outputs that had been sold before the cost came (what another order had taken is in its own material event); it travels in its own event. A closing without a cost has no event.
/// <paramref name="RecordedBy"/> is who gave the closing its cost.
/// </summary>
public sealed record InventoryProductionOutputCostRecordedV1(Guid CompanyId, Guid OrderId, Guid GenerationId, long Revision,
    ProductionOutputCostStateV1 State, string CostScope, string InputTotalTl, IReadOnlyList<InventoryProductionCostInputV1> Inputs,
    IReadOnlyList<InventoryProductionCostOutputV1> Outputs, IReadOnlyList<InventoryProductionCostScrapV1> Scrap, string ConsumedTlDifference,
    DateTimeOffset OccurredAtUtc, string CorrelationId, string RecordedBy);

/// <summary>The closing's figures from Manufacturing's calculator, to the kurus; Inventory only checks that they balance.</summary>
public sealed record InventoryManufacturingCostTotalsV1(decimal InputTotalTl, decimal ProcessLossKg,
    IReadOnlyList<InventoryManufacturingSeparateScrapExpenseV1> SeparateScrapExpenses)
{
    public bool Balances(IEnumerable<decimal?> outputAmounts) => InputTotalTl >= 0m && ProcessLossKg >= 0m
        && SeparateScrapExpenses.All(expense => expense.TlAmount >= 0m)
        && InputTotalTl == outputAmounts.Sum(amount => amount ?? 0m) + SeparateScrapExpenses.Sum(expense => expense.TlAmount);
}

public sealed record InventoryManufacturingSeparateScrapExpenseV1(Guid LabelId, decimal TlAmount);

public static class InventoryProductionCostTextV1
{
    public static string Tl(decimal amount) => amount.ToString("0.00##", CultureInfo.InvariantCulture);
    public static string Rounded(ExactCostRatio amount) => amount.Round(4).ToString("0.0000", CultureInfo.InvariantCulture);
}
