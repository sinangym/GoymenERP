using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using static GoymenERP.Product.UnitTests.ProductSalesEligibilityServiceTests;

namespace GoymenERP.Product.UnitTests;

/// <summary>
/// AG-020 (KIM-D66, KIM-D93, KIM-D98, KIM-D128): which families are counted in pieces, and which units a stocked card is sold in.
/// The figures come from the owner's own conversion source; SENTETIK data.
/// </summary>
public sealed partial class ProductPurchaseUnitConversionSourceTests
{
    /// <summary>A 6 m tube of 2.000 kg/m from the company table: 12 kg per piece.</summary>
    private static ProductDimensionReadV1 Tube() => new(ProductDimensionOutcomeV1.Found, ProductDimensionSectionKindsV1.RoundTube,
        null, null, 6000m, null, 33.7m, 2.5m, 2m, 9, "SENTETIK-table", 11);

    /// <summary>The card names only the kilogram: stock and sales.</summary>
    private static World KilogramCard(ProductDimensionReadV1 dimension)
    {
        var world = new World();
        world.Record.Value = StoredProduct(units: new(StockUnitId, Tonne, StockUnitId, StockUnitId));
        world.Dimension.Value = dimension;
        return world;
    }

    [Theory]
    [InlineData("RoundTube", true)]
    [InlineData("Profile", true)]
    [InlineData("ErwTube", true)]
    [InlineData("PaintedErwProfile", true)]
    [InlineData("EqualAngle", true)]
    [InlineData("FlatBar", true)]
    [InlineData("SquareBar", true)]
    [InlineData("StructuralProfile", true)]
    [InlineData("Rebar", true)]
    [InlineData("WeldedMesh", true)]
    [InlineData("Sheet", false)]
    [InlineData("Coil", false)]
    [InlineData("ChequeredSheet", false)]
    [InlineData("SENTETIK", false)]
    [InlineData(null, false)]
    public void The_decided_families_are_counted_in_pieces_and_no_other(string? sectionKind, bool tracks) =>
        Assert.Equal(tracks, ProductDimensionSectionKindsV1.TracksPieces(sectionKind));

    [Fact]
    public async Task A_tube_sold_by_the_kilogram_still_has_its_piece_figure_and_is_counted()
    {
        var world = KilogramCard(Tube());

        var answer = await Port(world).ReadAsync(ProductId, SettingsUnitIdentitiesV1.Piece, On);

        Assert.Equal((ProductTheoreticalKilogramsPerUnitOutcomeV1.Found, 12m, false, true),
            (answer.Outcome, answer.KilogramsPerUnit, answer.UnitOnCard, answer.TracksPieces));
        Assert.Equal((SettingsUnitIdentitiesV1.Piece, ProductPhysicalUnitKindV1.Piece, (long?)11),
            (answer.Evidence!.UnitId, answer.Evidence.UnitKind, answer.Evidence.WeightTableVersion));
        // The card's own unit list is not extended.
        var source = (await world.Service().ReadAsync(ProductId, On)).Source!;
        Assert.DoesNotContain(source.Units, unit => unit.UnitId == SettingsUnitIdentitiesV1.Piece);
    }

    [Theory]
    [InlineData("no-table")]
    [InlineData("table-conflict")]
    [InlineData("inactive-profile")]
    public async Task A_tube_without_an_approved_figure_is_counted_but_its_piece_has_no_kilograms(string gap)
    {
        var world = KilogramCard(gap switch
        {
            "no-table" => Tube() with { KgPerMetre = null, KgPerMetreSourceLabel = null, KgPerMetreTableVersion = null },
            "table-conflict" => Tube() with { KgPerMetreConflict = true },
            _ => Tube(),
        });
        if (gap == "inactive-profile")
            world.Profiles.Shape = (unit, profile) => unit == SettingsUnitIdentitiesV1.Piece ? profile with { IsActive = false } : profile;

        var answer = await Port(world).ReadAsync(ProductId, SettingsUnitIdentitiesV1.Piece, On);

        Assert.Equal((ProductTheoreticalKilogramsPerUnitOutcomeV1.NoSource, (decimal?)null, true),
            (answer.Outcome, answer.KilogramsPerUnit, answer.TracksPieces));
        Assert.Equal(ProductTheoreticalKilogramsPerUnitCodesV1.UnitNotOnCard, answer.Code);
    }

    [Fact]
    public async Task A_tube_sold_by_the_kilogram_offers_the_kilogram_first_and_then_the_piece()
    {
        var world = SalesOf(KilogramCard(Tube()));

        var offered = await OfferedAsync(world);

        Assert.Equal([StockUnitId, SettingsUnitIdentitiesV1.Piece], offered);
        var piece = await world.Service().EvaluateAsync(Selection with { OrderUnitId = SettingsUnitIdentitiesV1.Piece }, default);
        Assert.Empty(piece.Errors);
        Assert.Equal((SettingsUnitIdentitiesV1.Piece, StockUnitId), (piece.Snapshot!.OrderUnit.UnitId, piece.Snapshot.SalesUnit.UnitId));
    }

    [Fact]
    public async Task A_tube_sold_by_the_piece_offers_the_piece_first_and_then_the_kilogram()
    {
        var conversion = KilogramCard(Tube());
        conversion.Record.Value = StoredProduct(units: new(StockUnitId, Tonne, SettingsUnitIdentitiesV1.Piece, StockUnitId));

        Assert.Equal([SettingsUnitIdentitiesV1.Piece, StockUnitId], await OfferedAsync(SalesOf(conversion)));
    }

    [Fact]
    public async Task Without_an_approved_kilogram_source_the_piece_is_neither_offered_nor_accepted()
    {
        var world = SalesOf(KilogramCard(Tube() with { KgPerMetre = null }));

        Assert.Equal([StockUnitId], await OfferedAsync(world));
        var refused = await world.Service().EvaluateAsync(Selection with { OrderUnitId = SettingsUnitIdentitiesV1.Piece }, default);
        Assert.Null(refused.Snapshot);
        Assert.Equal(("orderUnitId", ProductSalesEligibilityService.UnsupportedOrderUnitCode),
            (Assert.Single(refused.Errors).Field, refused.Errors[0].Code));
    }

    /// <summary>The sales side over the same stored card, with the conversion world as the owner's source.</summary>
    private static ProductSalesEligibilityServiceTests.World SalesOf(World conversion) =>
        new() { Record = conversion.Record.Value, Conversions = conversion.Service() };

    private static async Task<Guid[]> OfferedAsync(ProductSalesEligibilityServiceTests.World world)
    {
        var service = new ProductSalesCandidateService(world.Company, world.User, world.Authorization, new Window(world.Record!),
            world.Service(), new ProductUnitProfileAdapter(world.Settings, world.Company));
        return [.. Assert.Single((await service.SearchAsync(new(null, On), default)).Items).OrderUnits.Select(unit => unit.UnitId)];
    }

    private sealed class Window(ProductStoredRecord record) : IProductSalesCandidateReader
    {
        public Task<ProductSalesCandidateWindow> ReadAsync(ProductSalesReadScope scope, ProductSalesCandidateQueryV1 query,
            CancellationToken cancellationToken) => Task.FromResult(new ProductSalesCandidateWindow([record], false));
    }
}
