using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S10 inceleme (RM4): the payment gate counts a RECORDED refund after it is paid — Finance's cash cover takes the refund off
/// the collected money (the risk port's sign: a refund is on the debt side, SAT-D492) — on REAL SQL to the kuruş: 10 000
/// received and 4 000 refunded leave exactly 6 000 for a vehicle (a 6 000 vehicle is covered); 4 000,01 refunded leaves
/// 5 999,99 (the same 6 000 vehicle holds). The refund not deducted, deducted twice or rounded turns this red. The refund is
/// the record as the manual payment command runs it (account lock, the one measure, the outgoing money event). SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Cash_gate_counts_a_recorded_refund_off_the_collected_money_to_the_kurus_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);

        var (party1, account1) = await CashCustomer(run);
        var exact = await CashOrder(run, party1, account1, "1", "5000", "debt-side-exact");
        await CashReceipt(run, exact, "10000.00");
        Assert.Null(await RefundAsync(run, exact, "4000.00"));
        Assert.Equal("6000", await CollectedAvailableAsync(run, exact));
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(exact, "1"))).Result);
        Assert.Equal((6000m, 4000m), (await UsedAsync(run, account1), await RefundedAsync(run, account1)));

        var (party2, account2) = await CashCustomer(run);
        var under = await CashOrder(run, party2, account2, "1", "5000", "debt-side-short");
        await CashReceipt(run, under, "10000.00");
        Assert.Null(await RefundAsync(run, under, "4000.01"));
        Assert.Equal("5999.99", await CollectedAvailableAsync(run, under));
        var held = await CashStageAsync(run, Vehicle(under, "1"));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashNotCovered), (held.Result, held.HoldReason));
        Assert.Equal((0m, 4000.01m), (await UsedAsync(run, account2), await RefundedAsync(run, account2)));
    }

    private static async Task<string> CollectedAvailableAsync(Run run, SalesOrderDraft order)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var cover = await scope.ServiceProvider.GetRequiredService<IFinancePartyCashCoverReadV1>().ReadAsync(
            new FinancePartyCashCoverRequestV1(CompanyA, order.Header.PartyId, order.Header.CompanyAccountId, CashCurrency,
                GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow), []), CancellationToken.None);
        Assert.NotNull(cover);
        return cover.CollectedAvailableText;
    }
}
