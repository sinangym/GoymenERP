using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using static GoymenERP.Inventory.UnitTests.InventoryFixture;

namespace GoymenERP.Inventory.UnitTests;

public sealed class StockBaseUnitCostPoolPersistenceTests
{
    private static readonly Guid Currency = Guid.Parse("50000000-0000-0000-0000-000000000001");
    private static StockBaseUnitBindingV1 Physical() => new(CompanyA, Guid.NewGuid(), Guid.NewGuid(), 1, 0);
    private static AverageCostBaseUnitBindingV1 Cost(StockBaseUnitBindingV1 binding) =>
        new(binding.CompanyId, binding.UnitId, binding.ProfileId, binding.ProfileVersion, binding.Scale, Currency);

    [Fact]
    public void The_existing_pool_restores_neutral_quantity_without_populating_any_kg_price()
    {
        var binding = Physical(); var row = Row(binding);
        var pool = InventoryStore.ReadBaseCostPool(row, Cost(binding))!;
        Assert.True(pool.QuantityInBaseUnit.TryToDecimal(out var quantity));
        Assert.Equal(3m, quantity);
        Assert.Equal(12.5m, pool.AverageCostPerBaseUnit);
        Assert.Null(row.AverageCostPerKg);
        Assert.Throws<InvalidOperationException>(() => pool.QuantityKg);
        var after = pool.AddInBaseUnit(Cost(binding), ExactCostRatio.Of(1m), ExactCostRatio.Of(17.5m));
        Assert.Equal(13.75m, after.AverageCostPerBaseUnit);
    }

    [Fact]
    public void Legacy_or_different_historical_unit_rows_cannot_enter_the_base_pool()
    {
        var binding = Physical(); var row = Row(binding);
        row.QuantityKind = 1;
        Assert.Throws<InvalidOperationException>(() => InventoryStore.ReadBaseCostPool(row, Cost(binding)));
        row.QuantityKind = 2; row.UnitProfileVersion = 2;
        Assert.Throws<InvalidOperationException>(() => InventoryStore.ReadBaseCostPool(row, Cost(binding)));
    }

    [Fact]
    public void Unavailable_pool_does_not_turn_into_a_zero_cost()
    {
        var binding = Physical(); var row = Row(binding);
        row.Status = (int)AverageCostStatus.Unreadable; row.UnreadableReason = (int)AverageCostUnreadableReason.LedgerStockMismatch;
        row.QuantityRatioJson = null; row.AverageCostPerBaseUnit = null;
        Assert.Null(InventoryStore.ReadBaseCostPool(row, Cost(binding)));
    }

    [Theory]
    [InlineData("company")]
    [InlineData("source")]
    [InlineData("line")]
    [InlineData("quantity")]
    [InlineData("currency")]
    [InlineData("profile")]
    [InlineData("version")]
    public void Admitted_receipt_cost_must_match_its_real_physical_source(string mismatch)
    {
        var binding = Physical(); var line = StockMovementLine.InBaseUnit(Position(), StockDirection.In, binding, 3m);
        var movement = Movement(StockMovementKind.Receipt, line);
        var proof = new InventoryBaseUnitReceiptCostV1(CompanyA, movement.Source.Kind, movement.Source.Id, movement.Source.LineId,
            "native-finalized-v1", binding, 3m, Currency, 37.5m);
        Assert.True(InventoryStore.MatchesBaseReceiptProof(proof, movement, line, Currency));
        proof = mismatch switch
        {
            "company" => proof with { CompanyId = CompanyB },
            "source" => proof with { SourceId = Guid.NewGuid() },
            "line" => proof with { SourceLineId = Guid.NewGuid() },
            "quantity" => proof with { AcceptedQuantity = 2m },
            "currency" => proof with { CurrencyId = Guid.NewGuid() },
            "profile" => proof with { UnitBinding = new StockBaseUnitBindingV1(CompanyA, binding.UnitId, binding.ProfileId, 2, 0) },
            _ => proof with { SourceVersion = "" },
        };
        Assert.False(InventoryStore.MatchesBaseReceiptProof(proof, movement, line, Currency));
    }

    [Fact]
    public void Zero_receipt_price_does_not_admit_a_known_zero_cost_pool()
    {
        var binding = Physical(); var line = StockMovementLine.InBaseUnit(Position(), StockDirection.In, binding, 3m);
        var movement = Movement(StockMovementKind.Receipt, line);
        var zero = new InventoryBaseUnitReceiptCostV1(CompanyA, movement.Source.Kind, movement.Source.Id,
            movement.Source.LineId, "native-finalized-v1", binding, 3m, Currency, 0m);
        Assert.False(InventoryStore.MatchesBaseReceiptProof(zero, movement, line, Currency));
    }

    private static ExactCostPoolRow Row(StockBaseUnitBindingV1 binding) => new()
    {
        CompanyId = CompanyA, LocationId = Warehouse1, ProductId = BandProduct, CurrencyId = Currency,
        QuantityKind = 2, UnitId = binding.UnitId, UnitProfileId = binding.ProfileId, UnitProfileVersion = binding.ProfileVersion,
        QuantityScale = binding.Scale, Status = (int)AverageCostStatus.Known, Version = 1,
        QuantityRatioJson = JsonSerializer.Serialize(InventoryExactCostRatioV1.From(ExactCostRatio.Of(3m)), new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        AverageCostPerBaseUnit = 12.5m,
    };
}
