using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Peşin sevk ödeme kapısı, proje kuralı exact example on real SQL: a vehicle of two lines worth 50 000 TL each (VAT
/// included, 100 000 TL) against collections of 60 000 + 39 999 TL stops for the one missing lira; one more lira covers it
/// exactly: each line's shipment uses its own 50 000 TL once, and the next vehicle stops.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Cash_gate_a_100000_tl_vehicle_stops_at_99999_tl_and_passes_at_exactly_100000_tl_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        // 1 kg x 41 666.67 TL net = 41 666.67 + 20 % VAT 8 333.33 = 50 000.00 TL per line; two lines = 100 000.00 TL.
        var order = await CashOrder(run, party, account, "1", "41666.67", "cash-exact", lines: 2);

        await CashReceipt(run, order, "60000.00");
        await CashReceipt(run, order, "39999.00");
        var short1 = await CashStageAsync(run, Vehicle(order, "1", lines: 2));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashNotCovered), (short1.Result, short1.HoldReason));
        // SAT-D549: the one missing lira is shown.
        Assert.Equal("1.00", short1.ShortfallAmount);
        Assert.Equal(0, await CashUsesAsync(run));

        await CashReceipt(run, order, "1.00");
        var vehicle = Vehicle(order, "1", lines: 2);
        var first = await CashStageAsync(run, vehicle);
        Assert.Equal((SalesShipmentPaymentResultV1.Covered, false), (first.Result, first.Replayed));
        // The vehicle's first line reserves the whole planned vehicle (100 000 TL); its own shipment value is 50 000 TL.
        Assert.Equal((50000m, 100000m, 0m), await CashUseAmountsAsync(run));

        // The vehicle's second line is the other 50 000 TL of the same 100 000 TL: covered, and the collection is now spent.
        var second = await CashStageAsync(run, vehicle with { ShipmentId = Guid.NewGuid(), InstructionLineId = vehicle.Lines[1].InstructionLineId });
        Assert.Equal((SalesShipmentPaymentResultV1.Covered, false), (second.Result, second.Replayed));
        Assert.Equal(2, await CashUsesAsync(run));
        Assert.Equal((100000m, 100000m, 0m), await CashUseAmountsAsync(run));

        // Nothing is left: the next vehicle of the same order stops.
        var next = await CashStageAsync(run, Vehicle(order, "1", lines: 2));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashNotCovered), (next.Result, next.HoldReason));
        Assert.Equal(2, await CashUsesAsync(run));
    }

    private static async Task<(decimal Value, decimal Covered, decimal Debt)> CashUseAmountsAsync(Run run) => (
        await run.ScalarAsync<decimal>("SELECT SUM(ShipmentValueAmount) FROM sales.ShipmentCashUses WHERE Kind = 1"),
        await run.ScalarAsync<decimal>("SELECT SUM(CoveredAmount) FROM sales.ShipmentCashUses WHERE Kind = 1"),
        await run.ScalarAsync<decimal>("SELECT SUM(WeighingDebtAmount) FROM sales.ShipmentCashUses WHERE Kind = 1"));
}
