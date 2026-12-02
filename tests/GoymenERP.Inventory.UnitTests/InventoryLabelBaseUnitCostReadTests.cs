using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
namespace GoymenERP.Inventory.UnitTests;
public sealed class InventoryLabelBaseUnitCostReadTests
{
    [Theory]
    [InlineData("known")][InlineData("unknown")][InlineData("missing")][InlineData("different-profile")]
    [InlineData("different-company")][InlineData("physical-mismatch")][InlineData("zero")][InlineData("other-owner")]
    [InlineData("retained-zero")][InlineData("negative-balance")][InlineData("foreign-zero-profile")]
    public void Native_pool_read_preserves_stored_average_and_refuses_incomplete_or_mismatched_physical_proof(string fault)
    {
        var company = Guid.NewGuid(); var location = Guid.NewGuid(); var product = Guid.NewGuid();
        var binding = new StockBaseUnitBindingV1(company, Guid.NewGuid(), Guid.NewGuid(), 7, 2);
        var balance = new BaseUnitBalanceRow { CompanyId = company, LocationId = location, ProductId = product, OwnerKind = 1, OwnerId = company,
            CustodianKind = 1, CustodianId = company, UnitId = binding.UnitId, UnitProfileId = binding.ProfileId,
            UnitProfileVersion = 7, QuantityScale = 2, BaseQuantity = 10.25m };
        var row = new ExactCostPoolRow { CompanyId = company, LocationId = location, ProductId = product, CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira,
            QuantityKind = 2, UnitId = binding.UnitId, UnitProfileId = binding.ProfileId, UnitProfileVersion = 7, QuantityScale = 2,
            Status = (int)AverageCostStatus.Known, Version = 9, AverageCostPerBaseUnit = 123.4567m,
            QuantityRatioJson = JsonSerializer.Serialize(new InventoryExactCostRatioV1("41", "4"), new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
        if (fault == "unknown") { row.Status = (int)AverageCostStatus.Unreadable; row.AverageCostPerBaseUnit = null; }
        if (fault == "different-profile") row.UnitProfileVersion++;
        if (fault == "different-company") row.CompanyId = Guid.NewGuid();
        if (fault == "physical-mismatch") balance.BaseQuantity = 10m;
        if (fault == "zero") row.AverageCostPerBaseUnit = 0m;
        if (fault == "other-owner") balance.OwnerId = Guid.NewGuid();
        if (fault == "negative-balance") balance.BaseQuantity = -10.25m;
        var physical = new List<BalanceStorageRow> { balance };
        if (fault is "retained-zero" or "foreign-zero-profile") physical.Add(new BaseUnitBalanceRow
        {
            CompanyId = company, LocationId = location, ProductId = product, OwnerKind = 1, OwnerId = company,
            CustodianKind = 1, CustodianId = company, UnitId = binding.UnitId, UnitProfileId = binding.ProfileId,
            UnitProfileVersion = fault == "foreign-zero-profile" ? 8 : 7, QuantityScale = 2, BaseQuantity = 0m,
        });
        var result = SqlInventoryLabelDetailReader.BaseUnitCost(fault == "missing" ? null : row, physical, binding, location, product);
        if (fault is "known" or "retained-zero") { Assert.NotNull(result); Assert.Equal("123.4567", result.AverageCostPerBaseUnit); Assert.Equal("10.25", result.PoolQuantity); Assert.Equal("9", result.PoolVersion); }
        else Assert.Null(result);
    }
}
