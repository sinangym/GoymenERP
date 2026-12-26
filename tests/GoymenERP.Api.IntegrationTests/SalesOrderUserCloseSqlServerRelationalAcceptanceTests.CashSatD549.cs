using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D549 on a REAL SQL Server with the REAL host. A credit customer's order converted to cash: the customer's
/// older debt (620 000, of which 50 000 overdue) is only lowered by the overdue part; a 360 000 vehicle ships with 410 000 paid
/// (the payment gate covers it) and stays with 409 999.99 (CashNotCovered, the missing 0.01 shown). The risk gate makes no
/// decision of its own on that order (CashGateRequired: the payment gate decides, no exception). And kural order: the
/// remaining collection first covers the customer's oldest open weighing difference, then the new vehicle — a 4 500 difference
/// and a 360 000 vehicle ship with 364 500 usable and stay with 364 499.99.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task SAT_D549_a_converted_orders_360000_vehicle_ships_at_410000_paid_and_stays_at_409999_99_with_its_shortfall_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        await CashCapAsync(run);
        var yesterday = SalesBusinessDay.DateOf(DateTimeOffset.UtcNow).AddDays(-1);

        async Task<SalesOrderDraft> ConvertedWithDebtAsync(string key, string paid)
        {
            var (party, account) = await CreatePhysicalClosureCustomer(run);
            await WorkingTermsAsync(run, party, account, cash: false);
            var order = await CashOrder(run, party, account, "12000", "25", key);
            await using (var scope = run.SalesStore(CompanyA))
            {
                await scope.Store.ConvertDraftToCashAsync(run.SalesEnvelope(key + "-cash"), Hash(key + "-cash"), SalesDraftCommands.ConvertToCashV1,
                    order.Id, (draft, now) => draft.ConvertToCash(order.Version, run.Actor, "SENTETIK limit aşımı", now), ConvertedToCash,
                    (_, _) => Task.CompletedTask);
            }

            // 620 000 owed: 50 000 overdue, 570 000 not yet due (never deducted).
            await CashOpenItem(run, order, "50000", yesterday);
            await CashOpenItem(run, order, "570000", yesterday.AddDays(31));
            await CashReceipt(run, order, paid);
            return order;
        }

        var paidInFull = await ConvertedWithDebtAsync("d549-full", "410000.00");
        var covered = await CashStageAsync(run, Vehicle(paidInFull, "12000"));
        Assert.Equal((SalesShipmentPaymentResultV1.Covered, SalesPaymentTermsV1.Cash, false, (string?)null),
            (covered.Result, covered.Terms, covered.RiskExceptionAllowed, covered.ShortfallAmount));

        var short1 = await ConvertedWithDebtAsync("d549-short", "409999.99");
        var held = await CashStageAsync(run, Vehicle(short1, "12000"));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, (SalesShipmentPaymentHoldReasonV1?)SalesShipmentPaymentHoldReasonV1.CashNotCovered, "0.01"),
            (held.Result, held.HoldReason, held.ShortfallAmount));
        Assert.Equal(1, await CashUsesAsync(run));

        // The risk gate decides nothing of its own on a converted order: CashGateRequired (the payment gate's answer rules).
        await using var host = run.Factory.Services.CreateAsyncScope();
        host.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var risk = host.ServiceProvider.GetRequiredService<ISalesShipmentRiskGateReadPortV1>();
        Assert.Equal(SalesShipmentRiskHoldReasonV1.CashGateRequired, (await risk.GetAsync(paidInFull.Id, Guid.NewGuid())).HoldReason);
    }

    [SqlServerFact]
    public async Task SAT_D549_an_open_4500_weighing_difference_is_covered_first_then_the_360000_vehicle_at_364500_and_not_at_364499_99_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        await CashCapAsync(run);

        async Task<(SalesOrderDraft Order, Guid Party)> WithOpenDifferenceAsync(string key)
        {
            var (party, account) = await CashCustomer(run);
            var order = await CashOrder(run, party, account, "24150", "25", key);
            await CashReceipt(run, order, "360000.00");
            // Planned 12 000 kg, weighed 12 150 kg: a 4 500 difference becomes the customer's open debt.
            Assert.Equal(SalesShipmentPaymentResultV1.CoveredWithWeighingDebt,
                (await CashStageAsync(run, Vehicle(order, "12000", loaded: "12150"))).Result);
            return (order, party);
        }

        var (enough, _) = await WithOpenDifferenceAsync("d549-weigh-ok");
        await CashReceipt(run, enough, "364500.00");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(enough, "12000"))).Result);

        var (oneKurusShort, _) = await WithOpenDifferenceAsync("d549-weigh-short");
        await CashReceipt(run, oneKurusShort, "364499.99");
        var held = await CashStageAsync(run, Vehicle(oneKurusShort, "12000"));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, (SalesShipmentPaymentHoldReasonV1?)SalesShipmentPaymentHoldReasonV1.CashNotCovered, "0.01"),
            (held.Result, held.HoldReason, held.ShortfallAmount));
    }

    /// <summary>
    /// SAT-D549 (b) — kural: "Vadesi geçmiş borca dâhil edilen araç farkını tekrar düşmeyin". A 4 500 weighing difference is
    /// invoiced with its vehicle (364 500), the 360 000 collection is allocated to that invoice and the 4 500 left is overdue: it is
    /// counted ONCE — the next 360 000 vehicle ships with 364 500 newly paid and stays with 364 499.99.
    /// </summary>
    [SqlServerFact]
    public async Task SAT_D549_an_invoiced_overdue_weighing_difference_is_deducted_once_not_again_as_an_open_difference_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        await CashCapAsync(run);
        var yesterday = SalesBusinessDay.DateOf(DateTimeOffset.UtcNow).AddDays(-1);

        async Task<SalesOrderDraft> InvoicedOverdueDifferenceAsync(string key, string paidAgain)
        {
            var (party, account) = await CashCustomer(run);
            var order = await CashOrder(run, party, account, "24150", "25", key);
            var first = await CashReceipt(run, order, "360000.00");
            var weighed = Vehicle(order, "12000", loaded: "12150");
            Assert.Equal(SalesShipmentPaymentResultV1.CoveredWithWeighingDebt, (await CashStageAsync(run, weighed)).Result);
            // The vehicle (with its difference) is invoiced; the collection is allocated to it; 4 500 is left and overdue.
            var invoice = await CashInvoice(run, order, order.Lines[0].Id, weighed.ShipmentId, key + "-inv");
            var item = await CashOpenItem(run, order, "364500", yesterday, invoice);
            await CashAllocate(run, first, "360000", (item, "360000"));
            await run.ScalarAsync<int>("UPDATE finance.OpenItems SET OutstandingAmountText = '4500', Version = Version + 1 WHERE Id = @id; SELECT 1",
                ("@id", item));
            await CashReceipt(run, order, paidAgain);
            return order;
        }

        var enough = await InvoicedOverdueDifferenceAsync("d549-inv-ok", "364500.00");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(enough, "12000"))).Result);

        var short1 = await InvoicedOverdueDifferenceAsync("d549-inv-short", "364499.99");
        var held = await CashStageAsync(run, Vehicle(short1, "12000"));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, "0.01"), (held.Result, held.ShortfallAmount));
    }
}
