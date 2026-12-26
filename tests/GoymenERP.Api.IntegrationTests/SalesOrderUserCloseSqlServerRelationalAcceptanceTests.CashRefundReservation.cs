using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S10 inceleme (FNS-D270 "reserved at request") on REAL SQL with the REAL Sales payment gate participant and Finance's
/// REAL cash cover: a customer refund request not yet recorded (Draft) reserves its money for the refund, so the cash-shipment
/// gate deducts it from the usable money; a cancelled request releases it. 4 000 free, a 4 000 refund request and a 4 000
/// vehicle: deterministic both ways under the one customer-account lock, then both at once — exactly one passes. The request
/// is the draft save as the manual payment command runs it (lock, measure, Draft row, one transaction). SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Cash_refund_request_reserves_its_money_against_a_vehicle_exactly_once_and_a_cancel_releases_it_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);

        // Request first: it holds the lock; the vehicle waits, then sees the 4 000 reserved and holds.
        var (party1, account1) = await CashCustomer(run);
        var order1 = await CashOrder(run, party1, account1, "1", "3333.33", "reserve-first");
        await CashReceipt(run, order1, "4000.00");
        await using (var request = await OpenReservationAsync(run, order1, "4000.00"))
        {
            Assert.Null(request.Refusal);
            var shipment = CashStageAsync(run, Vehicle(order1, "1"));
            await WaitBlockedByAsync(run, request.SessionId, shipment);
            await request.CommitAsync();
            Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashNotCovered),
                ((await shipment).Result, (await shipment).HoldReason));
        }

        Assert.Equal(0m, await UsedAsync(run, account1));

        // The preparer cancels the request (as the cancel command writes it): the reservation is released, the vehicle passes.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "UPDATE finance.ManualBankPayments SET [Status] = 3, ClosedBy = PreparedBy, ClosedAtUtc = SYSUTCDATETIME(), "
            + "Version = Version + 1 WHERE CompanyAccountId = @a AND [Status] = 0; SELECT @@ROWCOUNT", ("@a", account1)));
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(order1, "1"))).Result);

        // Vehicle first: it holds the lock and uses the 4 000; the request waits, then is refused (409, typed code).
        var (party2, account2) = await CashCustomer(run);
        var order2 = await CashOrder(run, party2, account2, "1", "3333.33", "reserve-second");
        await CashReceipt(run, order2, "4000.00");
        await using (var shipment = await OpenCashStageAsync(run, Vehicle(order2, "1")))
        {
            Assert.Equal(SalesShipmentPaymentResultV1.Covered, shipment.Answer.Result);
            var request = ReserveAsync(run, order2, "4000.00");
            await WaitBlockedByAsync(run, shipment.SessionId, request);
            await shipment.CommitAsync();
            Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, (await request)!.Value.Issue.Code);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE CompanyAccountId = @a",
            ("@a", account2)));

        // Both at once: exactly one of them takes the 4 000.
        var (party3, account3) = await CashCustomer(run);
        var order3 = await CashOrder(run, party3, account3, "1", "3333.33", "reserve-both");
        await CashReceipt(run, order3, "4000.00");
        var requestTask = ReserveAsync(run, order3, "4000.00");
        var shipTask = CashStageAsync(run, Vehicle(order3, "1"));
        await Task.WhenAll(requestTask, shipTask);
        var reserved = (await requestTask) is null;
        var shipped = (await shipTask).Result == SalesShipmentPaymentResultV1.Covered;
        Assert.True(reserved ^ shipped, $"reserved={reserved} shipped={shipped}");
        Assert.Equal(reserved ? 1 : 0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ManualBankPayments WHERE CompanyAccountId = @a AND [Status] = 0", ("@a", account3)));
    }
}
