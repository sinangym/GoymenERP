using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>
/// Q-19 inceleme: in the opening comparison (company stock value and the by-Mikro-code split share this read) a legacy
/// average-cost ledger row is a cost ONLY through an approved opening cost decision. SENTETIK positions and figures.
/// </summary>
public sealed class InventoryCompanyStockValueOpeningLedgerTests
{
    private static readonly Guid Company = Guid.Parse("0be0b000-0000-4000-8000-000000000001");
    private static readonly Guid Location = Guid.Parse("0be0b000-0000-4000-8000-0000000000a1");
    private static readonly Guid Product = Guid.Parse("0be0b000-0000-4000-8000-0000000000b1");

    [Fact]
    public void A_ledger_row_without_an_exact_pool_or_an_approved_opening_cost_is_uncosted_and_names_its_position()
    {
        var stock = new[] { new CompanyStockValueStock(Location, Product, CompanyStockValueCalculator.KilogramUnitKey, 100m) };
        var ledger = new[]
        {
            new AverageCostLedgerRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, LocationId = Location, ProductId = Product,
                Status = (int)AverageCostStatus.Known, QuantityKg = 100m, AverageCostPerKg = 12.5m, Version = 1,
                UpdatedAtUtc = new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero),
            },
        };
        var lira = SettingsCurrencyIdentitiesV1.TurkishLira;

        var bare = Assert.Single(InventoryCompanyStockValueReadPort.OnHandResults(stock, [], ledger,
            new Dictionary<(Guid LocationId, Guid ProductId, int CostClass), DateTimeOffset>(), [lira]));
        var opened = Assert.Single(InventoryCompanyStockValueReadPort.OnHandResults(stock, [], ledger,
            new Dictionary<(Guid LocationId, Guid ProductId, int CostClass), DateTimeOffset>
            {
                [(Location, Product, 0)] = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero),
            }, [lira]));

        Assert.Equal((CompanyStockValueStatus.Unreadable, (decimal?)null, (Guid?)Location, (Guid?)Product),
            (bare.Status, bare.Value, bare.LocationId, bare.ProductId));
        Assert.Equal((CompanyStockValueStatus.Known, (decimal?)1250m), (opened.Status, opened.Value));
    }
    /// <summary>
    /// URT-D128 with Q-19: raw material (150, class 2) and goods we produced (152, class 4) of one product at one place are two
    /// averages. The company value is their sum, and an opening approved for one class prices only that class.
    /// </summary>
    [Fact]
    public void Two_cost_classes_of_one_product_at_one_place_are_valued_apart_and_an_opening_of_one_never_prices_the_other()
    {
        var stock = new[]
        {
            new CompanyStockValueStock(Location, Product, CompanyStockValueCalculator.KilogramUnitKey, 100m, 2),
            new CompanyStockValueStock(Location, Product, CompanyStockValueCalculator.KilogramUnitKey, 10m, 4),
        };
        var ledger = new[] { Row(2, 100m, 12.5m), Row(4, 10m, 20m) };
        var lira = SettingsCurrencyIdentitiesV1.TurkishLira;
        var approved = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

        var both = Assert.Single(InventoryCompanyStockValueReadPort.OnHandResults(stock, [], ledger,
            new Dictionary<(Guid LocationId, Guid ProductId, int CostClass), DateTimeOffset>
            {
                [(Location, Product, 2)] = approved, [(Location, Product, 4)] = approved,
            }, [lira]));
        var onlyRaw = Assert.Single(InventoryCompanyStockValueReadPort.OnHandResults(stock, [], ledger,
            new Dictionary<(Guid LocationId, Guid ProductId, int CostClass), DateTimeOffset> { [(Location, Product, 2)] = approved },
            [lira]));

        Assert.Equal((CompanyStockValueStatus.Known, (decimal?)1450m), (both.Status, both.Value));
        Assert.Equal((CompanyStockValueStatus.Unreadable, (decimal?)null, (CompanyStockValueGap?)CompanyStockValueGap.UncostedStock),
            (onlyRaw.Status, onlyRaw.Value, onlyRaw.Gap));

        static AverageCostLedgerRow Row(int costClass, decimal kilograms, decimal average) => new()
        {
            Id = Guid.NewGuid(), CompanyId = Company, LocationId = Location, ProductId = Product, CostClass = costClass,
            Status = (int)AverageCostStatus.Known, QuantityKg = kilograms, AverageCostPerKg = average, Version = 1,
            UpdatedAtUtc = new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero),
        };
    }
    /// <summary>Base-unit pools are never kept per class: pieces whose label carries a class are still read with the one pool there is.</summary>
    [Fact]
    public void Pieces_on_a_classified_label_belong_to_the_unclassified_position_and_kilograms_to_their_class()
    {
        var (pieceLabel, kilogramLabel, other) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var classes = new Dictionary<Guid, int> { [pieceLabel] = 4, [kilogramLabel] = 2 };
        BaseUnitBalanceRow pieces = Own(new BaseUnitBalanceRow { BaseQuantity = 7m, UnitId = Guid.NewGuid(), UnitProfileId = Guid.NewGuid(),
            UnitProfileVersion = 1 }, pieceLabel, Product);
        var kilograms = Own(new BalanceRow { QuantityKg = 100m }, kilogramLabel, other);

        Assert.Null(InventoryCompanyStockValueReadPort.OnHand([pieces, kilograms], classes, Company, out var stock, out _, out _));
        Assert.Equal(new[] { (Product, 7m, 0), (other, 100m, 2) }.OrderBy(item => item.Item1),
            stock.Select(item => (item.ProductId, item.Quantity, item.CostClass)).OrderBy(item => item.ProductId));

        // Two unit histories of one product at one place stay unreadable, whatever classes their labels carry.
        kilograms.ProductId = Product;
        Assert.Equal(GoymenERP.Modules.Inventory.Application.InventoryCompanyStockValueUnavailableCodesV1.MixedUnitHistory,
            InventoryCompanyStockValueReadPort.OnHand([pieces, kilograms], classes, Company, out _, out var location, out var product));
        Assert.Equal((Location, Product), (location!.Value, product!.Value));

        static T Own<T>(T row, Guid label, Guid of) where T : BalanceStorageRow
        {
            (row.Id, row.CompanyId, row.LabelId, row.ProductId, row.LocationId) = (Guid.NewGuid(), Company, label, of, Location);
            (row.OwnerKind, row.OwnerId, row.CustodianKind, row.CustodianId) = (1, Company, 1, Company);
            return row;
        }
    }
}
