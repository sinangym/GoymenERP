using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>
/// İP-08 / M1b: the current company stock value is the exact sum of the existing owner-pool values of the own on-hand
/// positions, per cost currency, and unknown is never zero. Every identity and amount here is SENTETIK.
/// </summary>
public sealed class InventoryCompanyStockValueTests
{
    private static readonly Guid Lira = Guid.Parse("7a110000-0000-4000-8000-0000000000a1");
    private static readonly Guid Dollar = Guid.Parse("7a110000-0000-4000-8000-0000000000a2");
    private static readonly Guid LocationA = Guid.Parse("7a110000-0000-4000-8000-000000000011");
    private static readonly Guid LocationB = Guid.Parse("7a110000-0000-4000-8000-000000000012");
    private static readonly Guid ProductA = Guid.Parse("7a110000-0000-4000-8000-000000000021");
    private static readonly Guid ProductB = Guid.Parse("7a110000-0000-4000-8000-000000000022");
    private const string Kg = CompanyStockValueCalculator.KilogramUnitKey;
    private const string Piece = "base|SENTETIK-piece";

    [Fact]
    public void Each_currency_is_the_exact_sum_of_quantity_times_the_recorded_pool_average_and_currencies_are_never_added()
    {
        var stock = new[]
        {
            new CompanyStockValueStock(LocationA, ProductA, Kg, 100.125m),
            new CompanyStockValueStock(LocationB, ProductB, Piece, 3m),
        };
        var pools = new[]
        {
            Known(LocationA, ProductA, Lira, Kg, 100.125m, 15.3333m),
            Known(LocationA, ProductA, Dollar, Kg, 100.125m, 0.5111m),
            Known(LocationB, ProductB, Lira, Piece, 3m, 7.25m),
            Known(LocationB, ProductB, Dollar, Piece, 3m, 0.2m),
        };

        var results = CompanyStockValueCalculator.Calculate(stock, pools, [Dollar, Lira, Lira]);

        // 100.125 × 15.3333 + 3 × 7.25 = 1535.2466625 + 21.75, exact: no rounding is chosen.
        Assert.Equal([Lira, Dollar], results.Select(result => result.CurrencyId));
        Assert.Equal((CompanyStockValueStatus.Known, 1556.9966625m, 2),
            (results[0].Status, results[0].Value, results[0].PositionCount));
        Assert.Equal((CompanyStockValueStatus.Known, 51.7738875m), (results[1].Status, results[1].Value));
    }

    [Fact]
    public void Stock_without_a_pool_or_with_an_unreadable_pool_or_another_quantity_is_unreadable_never_a_partial_sum()
    {
        var stock = new[] { new CompanyStockValueStock(LocationA, ProductA, Kg, 10m), new CompanyStockValueStock(LocationB, ProductA, Kg, 5m) };

        var missing = CompanyStockValueCalculator.Calculate(stock, [Known(LocationA, ProductA, Lira, Kg, 10m, 2m)], [Lira]).Single();
        Assert.Equal((CompanyStockValueStatus.Unreadable, (decimal?)null, CompanyStockValueGap.UncostedStock, (Guid?)LocationB),
            (missing.Status, missing.Value, missing.Gap, missing.LocationId));

        var unreadable = CompanyStockValueCalculator.Calculate(stock,
        [
            Known(LocationA, ProductA, Lira, Kg, 10m, 2m),
            new CompanyStockValuePool(LocationB, ProductA, Lira, Kg, AverageCostStatus.Unreadable, null, null,
                AverageCostUnreadableReason.ForeignCurrency),
        ], [Lira]).Single();
        Assert.Equal((CompanyStockValueGap.PoolUnreadable, (AverageCostUnreadableReason?)AverageCostUnreadableReason.ForeignCurrency),
            (unreadable.Gap, unreadable.PoolReason));

        var other = CompanyStockValueCalculator.Calculate(stock,
            [Known(LocationA, ProductA, Lira, Kg, 10m, 2m), Known(LocationB, ProductA, Lira, Kg, 4.999m, 2m)], [Lira]).Single();
        Assert.Equal(CompanyStockValueGap.UncostedStock, other.Gap);

        var unit = CompanyStockValueCalculator.Calculate(stock,
            [Known(LocationA, ProductA, Lira, Piece, 10m, 2m), Known(LocationB, ProductA, Lira, Kg, 5m, 2m)], [Lira]).Single();
        Assert.Equal((CompanyStockValueGap.UnitMismatch, (Guid?)LocationA), (unit.Gap, unit.LocationId));

        // The Dollar pool is complete although the Lira one is not: each currency stands alone.
        var mixed = CompanyStockValueCalculator.Calculate(stock,
            [Known(LocationA, ProductA, Dollar, Kg, 10m, 1m), Known(LocationB, ProductA, Dollar, Kg, 5m, 1m)], [Lira, Dollar]);
        Assert.Equal((CompanyStockValueStatus.Unreadable, CompanyStockValueStatus.Known, (decimal?)15m),
            (mixed.Single(result => result.CurrencyId == Lira).Status, mixed.Single(result => result.CurrencyId == Dollar).Status,
                mixed.Single(result => result.CurrencyId == Dollar).Value));
    }

    [Fact]
    public void A_priced_pool_without_own_stock_is_unreadable_while_an_empty_or_unreadable_pool_without_stock_is_ignored()
    {
        var stock = new[] { new CompanyStockValueStock(LocationA, ProductA, Kg, 2m) };

        var priced = CompanyStockValueCalculator.Calculate(stock,
            [Known(LocationA, ProductA, Lira, Kg, 2m, 3m), Known(LocationB, ProductB, Lira, Kg, 1m, 3m)], [Lira]).Single();
        Assert.Equal((CompanyStockValueGap.PoolWithoutStock, (Guid?)LocationB, (Guid?)ProductB),
            (priced.Gap, priced.LocationId, priced.ProductId));

        var ignored = CompanyStockValueCalculator.Calculate(stock,
        [
            Known(LocationA, ProductA, Lira, Kg, 2m, 3m),
            Known(LocationB, ProductB, Lira, Kg, 0m, 3m),
            new CompanyStockValuePool(LocationB, ProductA, Lira, Kg, AverageCostStatus.Unreadable, null, null,
                AverageCostUnreadableReason.Return),
        ], [Lira]).Single();
        Assert.Equal((CompanyStockValueStatus.Known, (decimal?)6m), (ignored.Status, ignored.Value));

        var none = CompanyStockValueCalculator.Calculate([], [], [Lira]).Single();
        Assert.Equal((CompanyStockValueStatus.Known, (decimal?)0m, 0), (none.Status, none.Value, none.PositionCount));
    }

    [Fact]
    public void The_contract_measures_the_existing_cost_disclosure_name_and_refuses_ambiguous_answers()
    {
        Assert.Equal(ErpPermissions.InventoryAverageCostRead, InventoryCompanyStockValueReadContractV1.Permission);
        Assert.True(ErpPermissions.IsKnown(InventoryCompanyStockValueReadContractV1.Permission));
        Assert.Equal(("current", 1), (InventoryCompanyStockValueReadContractV1.ValuationBasis, InventoryCompanyStockValueReadContractV1.Version));
        Assert.Contains(InventoryAverageCostUnreadableCodesV1.ForeignCurrency, InventoryCompanyStockValueUnavailableCodesV1.All);
        Assert.Throws<ArgumentOutOfRangeException>(() => InventoryCompanyStockValueComponentV1.ForUnavailable(
            InventoryCompanyStockValuePartV1.OnHand, "SENTETIK-unknown", null, null, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            InventoryCompanyStockValueComponentV1.ForValue(InventoryCompanyStockValuePartV1.InTransit, -0.01m, 1));
        // One component per part, never a missing or a doubled part.
        Assert.Throws<ArgumentException>(() => InventoryCompanyStockValuationV1.Of(Lira, true,
            [Part(InventoryCompanyStockValuePartV1.OnHand, 1m), Part(InventoryCompanyStockValuePartV1.OnHand, 1m)]));

        var at = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        var company = Guid.Parse("7a110000-0000-4000-8000-0000000000c1");
        Assert.Throws<ArgumentException>(() => InventoryCompanyStockValueAnswerV1.Found(company, at, [Valuation(Dollar, false, 1m)]));
        Assert.Throws<ArgumentException>(() => InventoryCompanyStockValueAnswerV1.Found(company, at,
            [Valuation(Lira, true, 1m), Valuation(Dollar, true, 1m)]));
        Assert.Throws<ArgumentException>(() => InventoryCompanyStockValueAnswerV1.Found(company, at.ToOffset(TimeSpan.FromHours(3)),
            [Valuation(Lira, true, 1m)]));

        var found = InventoryCompanyStockValueAnswerV1.Found(company, at,
        [
            InventoryCompanyStockValuationV1.Of(Dollar, false,
            [
                Part(InventoryCompanyStockValuePartV1.InTransit, 2m),
                InventoryCompanyStockValueComponentV1.ForUnavailable(InventoryCompanyStockValuePartV1.HeldElsewhere,
                    InventoryCompanyStockValueUnavailableCodesV1.HeldElsewhereCostUnknown, LocationB, ProductB, 1),
                Part(InventoryCompanyStockValuePartV1.OnHand, 3m),
            ]),
            Valuation(Lira, true, 5m),
        ]);
        Assert.Equal([Lira, Dollar], found.Valuations.Select(valuation => valuation.CurrencyId));
        var lira = found.Valuations[0];
        Assert.Equal((InventoryCompanyStockValuationStatusV1.Value, (decimal?)15m), (lira.Status, lira.Amount));
        var dollar = found.Valuations[1];
        Assert.Equal((InventoryCompanyStockValuationStatusV1.Unavailable, (decimal?)null,
                InventoryCompanyStockValueUnavailableCodesV1.HeldElsewhereCostUnknown, (Guid?)LocationB),
            (dollar.Status, dollar.Amount, dollar.UnavailableCode, dollar.UnavailableLocationId));
        Assert.Equal([InventoryCompanyStockValuePartV1.OnHand, InventoryCompanyStockValuePartV1.HeldElsewhere,
            InventoryCompanyStockValuePartV1.InTransit], dollar.Components.Select(component => component.Part));
        var moved = InventoryCompanyStockValueAnswerV1.ConcurrentChange(company, at);
        Assert.Equal((InventoryCompanyStockValueOutcomeV1.ConcurrentChange, company, (DateTimeOffset?)at, 0),
            (moved.Outcome, moved.CompanyId, moved.ReadAtUtc, moved.Valuations.Count));
        Assert.Throws<ArgumentException>(() => InventoryCompanyStockValueAnswerV1.ConcurrentChange(Guid.Empty, at));
        var denied = InventoryCompanyStockValueAnswerV1.Denied();
        Assert.Equal((InventoryCompanyStockValueOutcomeV1.Denied, (DateTimeOffset?)null, 0),
            (denied.Outcome, denied.ReadAtUtc, denied.Valuations.Count));
    }

    private static InventoryCompanyStockValueComponentV1 Part(InventoryCompanyStockValuePartV1 part, decimal amount) =>
        InventoryCompanyStockValueComponentV1.ForValue(part, amount, 1);

    /// <summary>Every part carries <paramref name="each"/>: the total is three times it.</summary>
    private static InventoryCompanyStockValuationV1 Valuation(Guid currency, bool isBase, decimal each) =>
        InventoryCompanyStockValuationV1.Of(currency, isBase,
        [
            Part(InventoryCompanyStockValuePartV1.OnHand, each),
            Part(InventoryCompanyStockValuePartV1.HeldElsewhere, each),
            Part(InventoryCompanyStockValuePartV1.InTransit, each),
        ]);

    private static CompanyStockValuePool Known(Guid location, Guid product, Guid currency, string unit, decimal quantity,
        decimal average) =>
        new(location, product, currency, unit, AverageCostStatus.Known, ExactCostRatio.Of(quantity), average, null);
}
