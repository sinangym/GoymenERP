using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D538 inceleme N1 / inceleme (Soru 12) on a REAL SQL Server with the REAL host: the two gates TOGETHER on a mixed vehicle — order
/// A converted to cash and order B, the same account's unconverted credit order, on one loading instruction, in BOTH line orders.
/// The risk gate answers per order (A: CashGateRequired, which no risk exception lifts; B: its own credit answer), but the payment
/// gate answers per VEHICLE: the whole vehicle is cash and HOLDS without a collection, and allows no risk exception. A vehicle
/// ships only when both gates pass, so B never leaves on A's vehicle unpaid — no extra rule is needed in the risk gate.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task SAT_D538_a_mixed_vehicle_with_a_converted_order_holds_at_the_payment_gate_in_both_line_orders_whatever_the_risk_gate_answers_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CreatePhysicalClosureCustomer(run);
        await WorkingTermsAsync(run, party, account, cash: false);
        await CashCapAsync(run);
        var converted = await CashOrder(run, party, account, "12000", "25", "mix-a");
        var credit = await CashOrder(run, party, account, "12000", "25", "mix-b");
        await using (var scope = run.SalesStore(CompanyA))
        {
            await scope.Store.ConvertDraftToCashAsync(run.SalesEnvelope("mix-a-cash"), Hash("mix-a-cash"), SalesDraftCommands.ConvertToCashV1,
                converted.Id, (order, now) => order.ConvertToCash(converted.Version, run.Actor, "SENTETIK ödeme gecikti", now), ConvertedToCash,
                (_, _) => Task.CompletedTask);
        }

        // The risk gate, per order, through the host's port: A holds with CashGateRequired; B keeps its own credit answer.
        var instruction = Guid.NewGuid();
        await using (var host = run.Factory.Services.CreateAsyncScope())
        {
            host.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var risk = host.ServiceProvider.GetRequiredService<ISalesShipmentRiskGateReadPortV1>();
            var ofA = await risk.GetAsync(converted.Id, instruction);
            Assert.Equal((SalesShipmentRiskResultV1.Unavailable, (SalesShipmentRiskHoldReasonV1?)SalesShipmentRiskHoldReasonV1.CashGateRequired),
                (ofA.Result, ofA.HoldReason));
            Assert.NotEqual(SalesShipmentRiskHoldReasonV1.CashGateRequired, (await risk.GetAsync(credit.Id, instruction)).HoldReason);
        }

        // The payment gate, per VEHICLE: the converted order first or second, the whole vehicle is cash and holds; no exception.
        var creditLine = credit.Lines[0];
        var creditShare = new SalesShipmentPaymentGateLineV1(Guid.NewGuid(), credit.Id, creditLine.Id, creditLine.OrderUnit.UnitId,
            "6000", null, null, "6000", null);
        var convertedFirst = Vehicle(converted, "6000");
        convertedFirst = convertedFirst with { Lines = [.. convertedFirst.Lines, creditShare] };
        var creditFirst = Vehicle(converted, "6000");
        creditFirst = creditFirst with { Lines = [creditShare with { InstructionLineId = Guid.NewGuid() }, .. creditFirst.Lines] };
        foreach (var vehicle in new[] { convertedFirst, creditFirst })
        {
            var payment = await CashStageAsync(run, vehicle);
            Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.NoCollection, false),
                (payment.Result, payment.HoldReason, payment.RiskExceptionAllowed));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.ShipmentCashUses"));
    }

    /// <summary>
    /// SAT-D549 with Logistics (common fact): a vehicle of credit orders ALONE is untouched — the payment gate answers credit
    /// NotApplicable (a risk exception stays allowed) and the risk gate gives its own credit answer, never CashGateRequired.
    /// </summary>
    [SqlServerFact]
    public async Task SAT_D549_a_vehicle_of_credit_orders_alone_keeps_the_limit_check_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CreatePhysicalClosureCustomer(run);
        await WorkingTermsAsync(run, party, account, cash: false);
        await CashCapAsync(run);
        var credit = await CashOrder(run, party, account, "12000", "25", "credit-only");

        var payment = await CashStageAsync(run, Vehicle(credit, "12000"));
        Assert.Equal((SalesShipmentPaymentResultV1.NotApplicable, SalesPaymentTermsV1.Credit, true, (string?)null),
            (payment.Result, payment.Terms, payment.RiskExceptionAllowed, payment.ShortfallAmount));

        await using var host = run.Factory.Services.CreateAsyncScope();
        host.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var risk = await host.ServiceProvider.GetRequiredService<ISalesShipmentRiskGateReadPortV1>().GetAsync(credit.Id, Guid.NewGuid());
        Assert.NotEqual(SalesShipmentRiskHoldReasonV1.CashGateRequired, risk.HoldReason);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.ShipmentCashUses"));
    }
}
