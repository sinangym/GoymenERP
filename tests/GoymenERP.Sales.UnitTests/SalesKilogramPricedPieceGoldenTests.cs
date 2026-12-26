using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.BuildingBlocks.Monetary;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// SAT-D541 (a) golden: 10 sheets ordered in pieces, 78.5 kg/piece recorded, priced 25 TL/kg.
/// Estimated 10 × 78.5 = 785 kg → 19 625.00 (ASSUMPTION-SATD541-1, "tahmini"); invoiced on the scale kg 792 → 19 800.00; a 4 + 6
/// partial shipment (4 sheets weighed 316.4 kg → 7 910.00 real, 6 remaining × 78.5 = 471 kg → 11 775.00 estimated); a return of 2
/// sheets weighed 158.2 kg → 3 955.00. One calculator (SalesOrderTotals / SalesLinePriceCalculator), rounded once.
/// </summary>
public sealed class SalesKilogramPricedPieceGoldenTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Currency = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid PieceUnit = Guid.Parse("66666666-6666-4666-8666-666666666601");
    private static readonly Guid KilogramUnit = Guid.Parse("66666666-6666-4666-8666-666666666602");
    private static readonly Guid Profile = Guid.Parse("77777777-7777-4777-8777-777777777777");

    private static readonly UnitProfileSnapshot Piece = new(Company, PieceUnit, "adet", "count", Profile, "1", false, 0, 0, true,
        new DateOnly(2026, 9, 1), null);
    private static readonly UnitProfileSnapshot Kilogram = new(Company, KilogramUnit, "kg", "weight", Profile, "1", true, 3, 3, true,
        new DateOnly(2026, 9, 1), null);

    private static readonly CommercialDraftFields KgPrice = new("25", KilogramUnit, null);

    private static SalesLineTotal Line(decimal pieces, decimal? priceQuantity, bool estimate) =>
        Assert.Single(SalesOrderTotalsCalculator.Calculate([new SalesTotalsLineInput(Guid.NewGuid(), 1, PieceUnit, pieces, KgPrice,
            PriceQuantity: priceQuantity, PriceQuantityIsEstimate: estimate)], Currency, 2).Lines);

    [Fact]
    public void SAT_D541_a_the_kg_priced_piece_line_is_estimated_on_the_recorded_kg_per_piece_and_invoiced_on_the_scale_kg()
    {
        // Order / approval / risk: the estimate.
        var estimated = SalesKilogramPricedPiece.EstimatedKilograms(10m, 78.5m);
        Assert.Equal(785m, estimated);
        var order = Line(10m, estimated, estimate: true);
        Assert.Equal((SalesLineTotalState.Computed, 19625.00m, true), (order.State, order.NetAmount!.Value.Amount, order.IsEstimate));

        // Invoice: the scale kg, never the theoretical weight.
        var invoiced = Line(10m, 792m, estimate: false);
        Assert.Equal((19800.00m, false), (invoiced.NetAmount!.Value.Amount, invoiced.IsEstimate));

        // 4 + 6: the shipped part is real, the remaining pieces are estimated on the recorded kg/piece.
        Assert.Equal(7910.00m, Line(4m, 316.4m, estimate: false).NetAmount!.Value.Amount);
        var remaining = Line(6m, SalesKilogramPricedPiece.EstimatedKilograms(6m, 78.5m), estimate: true);
        Assert.Equal((471m, 11775.00m, true), (SalesKilogramPricedPiece.EstimatedKilograms(6m, 78.5m), remaining.NetAmount!.Value.Amount,
            remaining.IsEstimate));

        // Return: the kg weighed for the returned sheets (never the shipment's kg ÷ pieces).
        Assert.Equal(3955.00m, Line(2m, 158.2m, estimate: false).NetAmount!.Value.Amount);

        // The document says "estimated" while any line is.
        var document = SalesOrderTotalsCalculator.Calculate([
            new SalesTotalsLineInput(Guid.NewGuid(), 1, PieceUnit, 4m, KgPrice, PriceQuantity: 316.4m),
            new SalesTotalsLineInput(Guid.NewGuid(), 2, PieceUnit, 6m, KgPrice, PriceQuantity: 471m, PriceQuantityIsEstimate: true)],
            Currency, 2);
        Assert.Equal((19685.00m, true), (document.Document.NetAmount!.Value.Amount, document.IsEstimate));
    }

    [Fact]
    public void SAT_D541_a_without_a_kg_quantity_the_line_has_no_amount_and_the_estimate_is_never_zero_or_guessed()
    {
        Assert.Equal(SalesLineTotalState.PriceUnitNotOrderUnit, Line(10m, null, estimate: false).State);
        Assert.Null(SalesKilogramPricedPiece.EstimatedKilograms(10m, null));
        Assert.Null(SalesKilogramPricedPiece.EstimatedKilograms(10m, 0m));
        Assert.Null(SalesKilogramPricedPiece.EstimatedKilograms(-1m, 78.5m));
        // A line priced in its own order unit ignores any price quantity.
        var own = Assert.Single(SalesOrderTotalsCalculator.Calculate([new SalesTotalsLineInput(Guid.NewGuid(), 1, PieceUnit, 10m,
            new CommercialDraftFields("2000", PieceUnit, null), PriceQuantity: 785m, PriceQuantityIsEstimate: true)], Currency, 2).Lines);
        Assert.Equal((20000.00m, false), (own.NetAmount!.Value.Amount, own.IsEstimate));
    }

    [Fact]
    public void SAT_D541_a_only_a_piece_order_unit_priced_in_the_kilogram_is_a_kg_priced_piece_line()
    {
        Assert.True(SalesKilogramPricedPiece.Is(KgPrice, Piece, KilogramUnit));
        Assert.False(SalesKilogramPricedPiece.Is(KgPrice, Kilogram, KilogramUnit));
        Assert.False(SalesKilogramPricedPiece.Is(new CommercialDraftFields("25", PieceUnit, null), Piece, KilogramUnit));
        Assert.False(SalesKilogramPricedPiece.Is(new CommercialDraftFields(null, KilogramUnit, null), Piece, KilogramUnit));
        Assert.False(SalesKilogramPricedPiece.Is(KgPrice, Piece, Guid.Empty));
        Assert.False(SalesKilogramPricedPiece.Is(KgPrice, Piece with { DimensionCode = "length" }, KilogramUnit));
    }

    private static readonly DateTimeOffset T0 = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 23);

    private static SalesOrderDraft Order(Guid kilogramUnitId)
    {
        var draft = SalesOrderDraft.Create(Guid.NewGuid(), Company, "SO-2026-000541",
            new SalesDraftHeader(Guid.NewGuid(), Guid.NewGuid(), Currency, Day, DueTerms: TestDueTerms.PointDue30),
            new MoneyProfileSnapshot(Company, Currency, SalesOrderDraft.MoneyOperation, Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"), "3",
                Day, true, new DateOnly(2026, 9, 1), null, 2), T0);
        if (kilogramUnitId != Guid.Empty) draft.UseKilogramUnit(kilogramUnitId);
        return draft;
    }

    private static SalesDraftLineInput SheetLine(string price = "25") => new(Guid.NewGuid(),
        new ProductSnapshot(Guid.NewGuid(), "7", "LVH-1", "Sentetik levha", Day, new UnitBindingSnapshot(Company, KilogramUnit, Profile, "1"),
            new UnitBindingSnapshot(Company, PieceUnit, Profile, "1"), new UnitBindingSnapshot(Company, PieceUnit, Profile, "1")),
        Piece, "10", 10m, Commercial: SalesOrderDraft.WithDiscountLimitCheck(new CommercialDraftFields(price, KilogramUnit, null),
            SalesDiscountLimit.Undefined, "SENTETIK-writer", T0));

    [Fact]
    public void SAT_D541_a_the_order_takes_a_kg_price_on_a_piece_line_only_with_the_kilogram_identity_and_values_it_once_pinned()
    {
        // Without the kilogram identity the SAT-D541 guard stays closed.
        Assert.Equal(GoymenERP.Modules.Sales.Domain.SalesRuleCodes.PriceUnitNotOrderUnit,
            Assert.Throws<GoymenERP.Modules.Sales.Domain.SalesRuleException>(() => Order(Guid.Empty).AddLine(1, SheetLine(), T0)).Code);

        var draft = Order(KilogramUnit);
        var line = draft.AddLine(draft.Version, SheetLine(), T0);
        Assert.True(draft.IsKilogramPricedPiece(line));
        // Before the approval no kg/piece is pinned: no estimate and no amount (never zero).
        Assert.Null(draft.EstimatedKilograms(line, 10m));
        Assert.Equal(SalesLineTotalState.PriceUnitNotOrderUnit, Assert.Single(SalesOrderTotalsCalculator.Calculate(draft).Lines).State);

        draft.ApproveDiscountExceptions(draft.Version, [new(line.Id, "SENTETIK liste dışı")], "SENTETIK-manager", T0);
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
        draft.Approve(draft.Version, "SENTETIK-approver", T0);
        draft.PinKilogramsPerUnit([new SalesLineKilogramsPerUnitSnapshot(line.Id, 0, line.Product.ProductId, PieceUnit, 78.5m,
            "{\"source\":\"SENTETIK\"}", draft.Approval.DecidedAtUtc!.Value)]);

        // ASSUMPTION-SATD541-1: 10 × 78.5 = 785 kg × 25 = 19 625.00, estimated.
        Assert.Equal(785m, draft.EstimatedKilograms(line, 10m));
        var totals = SalesOrderTotalsCalculator.Calculate(draft);
        Assert.Equal((19625.00m, true), (totals.Document.NetAmount!.Value.Amount, totals.IsEstimate));

        // A price revision may keep the kg price; a unit that is not the product's (e.g. ton before KIM-D151) stays refused.
        draft.ReviseCommercial(draft.Version, [new LineCommercialInput(line.Id, SalesOrderDraft.WithDiscountLimitCheck(
            new CommercialDraftFields("26", KilogramUnit, null), SalesDiscountLimit.Undefined, "SENTETIK-writer", T0))], "SENTETIK-writer", T0);
        Assert.Equal(GoymenERP.Modules.Sales.Domain.SalesRuleCodes.PriceUnitUnsupported, Assert.Throws<GoymenERP.Modules.Sales.Domain.SalesRuleException>(
            () => draft.ReviseCommercial(draft.Version, [new LineCommercialInput(line.Id, SalesOrderDraft.WithDiscountLimitCheck(
                new CommercialDraftFields("26000", Guid.Parse("66666666-6666-4666-8666-666666666603"), null), SalesDiscountLimit.Undefined,
                "SENTETIK-writer", T0))], "SENTETIK-writer", T0)).Code);
    }

    [Fact]
    public void SAT_D541_a_the_kilogram_identity_is_given_once()
    {
        var draft = Order(KilogramUnit);
        draft.UseKilogramUnit(KilogramUnit);
        Assert.Throws<InvalidOperationException>(() => draft.UseKilogramUnit(PieceUnit));
        Assert.Throws<InvalidOperationException>(() => Order(Guid.Empty).UseKilogramUnit(Guid.Empty));
    }
}
