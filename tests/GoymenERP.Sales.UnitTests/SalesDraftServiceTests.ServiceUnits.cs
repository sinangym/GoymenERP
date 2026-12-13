using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// B2c-1, SINAN-CEVAP 2026-12-09 on Issue #1189 (comment 7564357876, continuing 7560369948; KIM-D125): a service (HZM) sales
/// line is entered in the card's own sales unit. SINAN-CEVAP 7568477609 ("Hizmette de kg olsun") replaced ton with kg: the
/// units are kg, sefer, saat and adet, at that unit's Settings scale (kg 3, saat 2, sefer and adet 0); ton has no profile
/// and is refused. A stockable card keeps SAT-D443 (kg and adet only). A service line asks no theoretical kg/unit at the
/// approval: it moves no stock.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    private static World ServiceWorld(FakeKilogramsPerUnit? kilograms = null)
    {
        var world = new World { Products = { Fault = "service" }, KilogramsPerUnit = kilograms ?? new FakeKilogramsPerUnit() };
        // A non-kilogram weight profile (a ton answer Settings no longer gives, SINAN-CEVAP 7568477609) proves Sales refuses it itself.
        world.Settings.ServiceUnits[SettingsUnitIdentitiesV1.Tonne] = ("t", "weight", 3);
        world.Settings.ServiceUnits[SettingsUnitIdentitiesV1.Hour] = ("saat", "time", 2);
        world.Settings.ServiceUnits[SettingsUnitIdentitiesV1.Trip] = ("sefer", "count", 0);
        world.Settings.PieceUnits.Add(SettingsUnitIdentitiesV1.Piece);
        return world;
    }

    private static CreateSalesOrderDraftRequest ServiceRequest(Guid unit, string quantity, string? unitPrice = null) =>
        new("Order", Party, Account, Day, Currency,
            [new SalesOrderDraftLineRequest(Guid.NewGuid(), Product, "7", unit, quantity,
                UnitPrice: unitPrice, PriceUnitId: unitPrice is null ? null : unit)],
            DueTerms: TestDueTerms.PointDue30Wire);

    // Guid theory rows are not pre-enumerated at discovery; canonical "D" strings keep discovery and execution 1:1.
    public static TheoryData<string, string, string> ServiceUnitsAtTheirScale => new()
    {
        { KgUnit.ToString("D"), "2.125", "kg" },
        { SettingsUnitIdentitiesV1.Hour.ToString("D"), "7.25", "saat" },
        { SettingsUnitIdentitiesV1.Trip.ToString("D"), "3", "sefer" },
        { SettingsUnitIdentitiesV1.Piece.ToString("D"), "4", "adet" },
    };

    [Theory]
    [MemberData(nameof(ServiceUnitsAtTheirScale))]
    public async Task A_service_line_is_stored_in_the_card_sales_unit_at_that_unit_scale(string unitText, string quantity, string code)
    {
        var unit = Guid.ParseExact(unitText, "D");
        var world = ServiceWorld();

        var response = await world.Service().CreateDraftAsync(ServiceRequest(unit, quantity), Metadata($"svc-{code}"));

        var line = Assert.Single(Assert.Single(world.Store.Drafts).Lines);
        Assert.Null(line.Product.StockUnit);
        Assert.Equal((unit, unit, code), (line.Product.SalesUnit.UnitId, line.OrderUnit.UnitId, line.OrderUnit.UnitCode));
        Assert.Equal(decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture), line.Quantity.Value);
        Assert.Equal(quantity, response.Detail.Lines[0].Quantity);
    }

    [Theory]
    [InlineData("kg", "2.1255")]
    [InlineData("saat", "7.255")]
    [InlineData("sefer", "3.5")]
    public async Task A_service_quantity_beyond_its_unit_scale_is_refused_and_nothing_is_stored(string unitName, string quantity)
    {
        var unit = unitName switch
        {
            "kg" => KgUnit,
            "saat" => SettingsUnitIdentitiesV1.Hour,
            _ => SettingsUnitIdentitiesV1.Trip,
        };
        var world = ServiceWorld();

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(
            () => world.Service().CreateDraftAsync(ServiceRequest(unit, quantity), Metadata($"svc-scale-{unitName}")));

        Assert.Equal(422, refused.Status);
        Assert.Empty(world.Store.Drafts);
    }

    [Fact]
    public async Task A_service_line_in_tonnes_is_refused_as_an_unsupported_unit()
    {
        // SINAN-CEVAP 7568477609: ton is no service unit (the Product owner refuses it too); Sales does not take the owner's word for it.
        var world = ServiceWorld();

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(
            () => world.Service().CreateDraftAsync(ServiceRequest(SettingsUnitIdentitiesV1.Tonne, "1"), Metadata("svc-ton")));

        Assert.Equal((422, "unsupported_unit"), (refused.Status, refused.Code));
        Assert.Equal("lines[0].orderUnitId", Assert.Single(refused.Errors).Field);
        Assert.Empty(world.Store.Drafts);
    }

    [Theory]
    [InlineData("ton")]
    [InlineData("saat")]
    [InlineData("sefer")]
    public async Task A_stockable_card_keeps_SAT_D443_and_is_never_sold_in_a_service_unit(string unitName)
    {
        var unit = unitName switch
        {
            "ton" => SettingsUnitIdentitiesV1.Tonne,
            "saat" => SettingsUnitIdentitiesV1.Hour,
            _ => SettingsUnitIdentitiesV1.Trip,
        };
        var world = ServiceWorld();
        world.Products.Fault = "";

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(
            () => world.Service().CreateDraftAsync(ServiceRequest(unit, "1"), Metadata($"stock-{unitName}")));

        Assert.Equal((422, "unsupported_unit"), (refused.Status, refused.Code));
        Assert.Empty(world.Store.Drafts);
    }

    [Fact]
    public async Task A_priced_service_line_is_quantity_times_the_price_of_its_own_unit()
    {
        var world = ServiceWorld();
        var created = (await world.Service().CreateDraftAsync(
            ServiceRequest(KgUnit, "2.5", unitPrice: "100.00"), Metadata("svc-priced"))).Detail;

        var totals = await world.Service().GetDraftTotalsAsync(created.Draft.Id);

        var line = Assert.Single(totals.Lines);
        Assert.Equal((KgUnit, "2.5", "Computed", "250.00"),
            (line.OrderUnitId, line.Quantity, line.State, line.NetAmount));
    }

    [Fact]
    public async Task A_service_line_is_approved_without_asking_a_theoretical_kilogram_figure()
    {
        // SAT-D437 reads a figure for a non-kilogram line; a service line has none to read and is never refused for it.
        var kilograms = new FakeKilogramsPerUnit();
        var world = ServiceWorld(kilograms);
        var created = (await world.Service().CreateDraftAsync(ServiceRequest(SettingsUnitIdentitiesV1.Hour, "7.25"),
            Metadata("svc-approve-create"))).Detail;
        await world.Service().SubmitDraftAsync(created.Draft.Id, Command("2"), Metadata("svc-approve-submit"));

        var approved = await WithIndependentApproverAsync(world,
            () => world.Service().ApproveDraftAsync(created.Draft.Id, Command("3"), Metadata("svc-approve")));

        Assert.Equal("Approved", approved.Detail.Draft.ApprovalState);
        Assert.Empty(kilograms.Asked);
        Assert.Empty(Assert.Single(world.Store.Drafts).KilogramsPerUnitSnapshots);
        Assert.Null(approved.Detail.Lines[0].TheoreticalKilogramsPerUnit);
    }

    [Fact]
    public void The_service_unit_policy_names_kg_sefer_saat_and_adet_in_their_own_dimensions_only()
    {
        static UnitProfileV1 Profile(Guid unit, string dimension, bool kilogram = false) =>
            new(Company, unit, "x", dimension, kilogram, new ProfileVersionV1(KgProfile, 1), 0, true, Day, null);

        Assert.True(SalesOrderUnitPolicy.IsApproved(Profile(SettingsUnitIdentitiesV1.Kilogram, "weight", kilogram: true), service: true));
        Assert.True(SalesOrderUnitPolicy.IsApproved(Profile(SettingsUnitIdentitiesV1.Trip, "count"), service: true));
        Assert.True(SalesOrderUnitPolicy.IsApproved(Profile(SettingsUnitIdentitiesV1.Hour, "time"), service: true));
        Assert.True(SalesOrderUnitPolicy.IsApproved(Profile(SettingsUnitIdentitiesV1.Piece, "count"), service: true));
        Assert.False(SalesOrderUnitPolicy.IsApproved(Profile(SettingsUnitIdentitiesV1.Tonne, "weight"), service: true));
        Assert.False(SalesOrderUnitPolicy.IsApproved(Profile(SettingsUnitIdentitiesV1.Hour, "count"), service: true));
        Assert.False(SalesOrderUnitPolicy.IsApproved(Profile(SettingsUnitIdentitiesV1.Day, "time"), service: true));
        Assert.False(SalesOrderUnitPolicy.IsApproved(Profile(SettingsUnitIdentitiesV1.Metre, "length"), service: true));
        // SAT-D443 for a stockable card, unchanged.
        Assert.False(SalesOrderUnitPolicy.IsApproved(Profile(SettingsUnitIdentitiesV1.Tonne, "weight"), service: false));
        Assert.False(SalesOrderUnitPolicy.IsApproved(Profile(SettingsUnitIdentitiesV1.Trip, "count"), service: false));
        Assert.False(SalesOrderUnitPolicy.IsApproved(Profile(SettingsUnitIdentitiesV1.Hour, "time"), service: false));
        Assert.True(SalesOrderUnitPolicy.IsApproved(Profile(SettingsUnitIdentitiesV1.Piece, "count"), service: false));
        Assert.True(SalesOrderUnitPolicy.IsApproved(Profile(SettingsUnitIdentitiesV1.Kilogram, "weight", kilogram: true), service: false));
    }
}
