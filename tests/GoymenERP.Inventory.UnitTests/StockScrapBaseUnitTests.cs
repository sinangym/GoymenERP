using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Scraps;
using GoymenERP.Modules.Inventory.Domain.Stock;
namespace GoymenERP.Inventory.UnitTests;
public sealed class StockScrapBaseUnitTests
{
    [Fact]
    public void Approved_base_scrap_emits_same_native_scrap_source_with_no_kilogram_carrier()
    {
        var company = Guid.NewGuid(); var binding = new StockBaseUnitBindingV1(company, Guid.NewGuid(), Guid.NewGuid(), 3, 2);
        var label = MaterialLabel.InBaseUnit(Guid.NewGuid(), company, "BASE-SCRAP", Guid.NewGuid(), Guid.NewGuid(), "v1", binding);
        var position = new StockPosition(company, new(StockPartyKind.Company, company), new(StockPartyKind.Company, company), Guid.NewGuid(), label, BlockState.Free);
        var scrap = StockScrap.InBaseUnit(Guid.NewGuid(), company, position, binding, 10.25m, 2.5m, DateTimeOffset.UtcNow, "Hasarlı malzeme");
        Assert.Equal(7.75m, scrap.RemainingQuantity); Assert.Throws<InvalidOperationException>(() => scrap.Book);
        Assert.Throws<InvalidOperationException>(() => scrap.Scrap); Assert.Throws<InvalidOperationException>(() => scrap.Remaining);
        var line = Assert.Single(scrap.WriteOff(Guid.NewGuid(), DateTimeOffset.UtcNow).Lines);
        Assert.Equal(binding, line.PhysicalQuantity.Binding); Assert.Equal(2.5m, line.PhysicalQuantity.Value);
    }
}
