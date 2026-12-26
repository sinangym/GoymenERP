using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// inceleme (A2 v4.2, P1-1) — a single red fact, SYNTHETIC values only. kural rules: unapproved cash does not open a shipment, and
/// the same collection is never used twice. One approved 360 000 receipt covers vehicle V1; V1 is invoiced. A second cash receipt of
/// 360 000 is recorded but still waits for its second person (Pending). If that pending receipt is allocated to V1's invoice, the
/// approved 360 000 must still count as spent by V1, so a second 360 000 vehicle must hold.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Cash_gate_a_pending_cash_receipt_allocated_to_a_shipped_invoice_never_releases_a_second_vehicle_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "24000", "25", "cash-pending-allocated");

        await CashReceipt(run, order, "360000.00");
        var first = Vehicle(order, "12000");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, first)).Result);

        var invoice = await CashInvoice(run, order, order.Lines[0].Id, first.ShipmentId, "pending-allocated-inv");
        var today = GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow);
        var item = await CashOpenItem(run, order, "360000", today.AddDays(30), invoice);

        var pending = await CashReceipt(run, order, "360000.00", pendingCash: true);
        await CashAllocate(run, pending, "360000", (item, "360000"));

        var second = await CashStageAsync(run, Vehicle(order, "12000"));
        Assert.NotEqual(SalesShipmentPaymentResultV1.Covered, second.Result);
        Assert.Equal(1, await CashUsesAsync(run));
    }
}
