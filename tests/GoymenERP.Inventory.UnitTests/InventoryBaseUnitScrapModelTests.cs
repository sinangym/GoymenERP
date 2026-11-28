using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
namespace GoymenERP.Inventory.UnitTests;
public sealed partial class InventoryBaseUnitPhysicalModelTests
{
    [Fact]
    public void Scrap_storage_discriminates_real_base_quantities_from_legacy_kilograms_in_the_same_table()
    {
        using var context = Context();
        var type = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(StockScrapRow))!;
        Assert.Equal("StockScraps", type.GetTableName()); Assert.True(type.FindProperty(nameof(StockScrapRow.BookKg))!.IsNullable);
        Assert.Equal(1, type.FindProperty(nameof(StockScrapRow.QuantityKind))!.GetDefaultValue());
        Assert.Equal(38, type.FindProperty(nameof(StockScrapRow.BookBaseQuantity))!.GetPrecision());
        Assert.Equal(18, type.FindProperty(nameof(StockScrapRow.BookBaseQuantity))!.GetScale());
        var check = Assert.Single(type.GetCheckConstraints(), x => x.Name == "CK_StockScraps_State").Sql;
        Assert.Contains("[QuantityKind] = 2 AND [BookKg] IS NULL AND [ScrapKg] IS NULL", check, StringComparison.Ordinal);
        Assert.Contains("[ScrapBaseQuantity] <= [BookBaseQuantity]", check, StringComparison.Ordinal);
    }
}
