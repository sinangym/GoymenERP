using GoymenERP.BuildingBlocks.Quantities;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Quantity = GoymenERP.BuildingBlocks.Quantities.Quantity<GoymenERP.Modules.Purchasing.Domain.Quantities.PurchasingQuantityRefusals>;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// B2c-2 (SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948 item 4 "Hizmet alışı: Mal kabul atlansın"): a service (HZM)
/// purchase order line is stored as a service line in its service measure, takes no goods receipt and no stock movement, and the
/// incoming invoice binds its quantity to the order line itself. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    private static readonly Guid ServiceLineHourUnit = Guid.Parse("b2c20000-0000-4000-8000-0000000000a1");

    [SqlServerFact]
    public async Task A_service_product_line_in_hours_is_stored_restored_and_refuses_a_goods_receipt_without_any_stock_movement()
    {
        await using var run = await Run.StartAsync();
        var (order, line, version) = await ServiceLineOrderAsync(run);
        var movements = await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements");

        Assert.Equal((true, true, false), (
            await run.ScalarAsync<bool>("SELECT IsService FROM purchasing.PurchaseOrderLines WHERE LineId=@id", ("@id", line)),
            await run.ScalarAsync<bool>("SELECT UnitIsMeasure FROM purchasing.PurchaseOrderLines WHERE LineId=@id", ("@id", line)),
            await run.ScalarAsync<bool>("SELECT UnitIsKilogram FROM purchasing.PurchaseOrderLines WHERE LineId=@id", ("@id", line))));
        await AssertRefusedAsync(run, CompanyA,
            AcceptanceRequest(new AcceptanceSeed(order, line, ServiceLineHourUnit, version), Guid.NewGuid(), "1"),
            Envelope("SENTETIK-service-line-receipt", "SENTETIK-service-line-receipt"), PurchaseAcceptanceParticipantCodes.OrderStateConflict);

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseAcceptanceShares WHERE OrderId=@id", ("@id", order)));
        Assert.Equal(movements, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements"));
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE purchasing.PurchaseOrderLines SET Accepted = 1 WHERE LineId=@id", ("@id", line)))).Number);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE purchasing.PurchaseOrderLines SET IsService = 0 WHERE LineId=@id", ("@id", line)))).Number);
    }

    [SqlServerFact]
    public async Task A_service_line_invoice_binds_its_quantity_to_the_order_line_and_a_later_invoice_cannot_bill_beyond_the_order()
    {
        await using var run = await Run.StartAsync();
        var (order, line, _) = await ServiceLineOrderAsync(run);
        var movements = await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements");
        var first = await StoreServiceLineInvoiceAsync(run, 6m, 600m); var second = await StoreServiceLineInvoiceAsync(run, 4m, 410m);

        var one = await MatchServiceLineInvoiceAsync(run, first, order, line, "6", "SENTETIK-service-line-first");
        var two = await MatchServiceLineInvoiceAsync(run, second, order, line, "4", "SENTETIK-service-line-second");

        Assert.Empty(one.Invoice.Matches); Assert.Empty(one.Invoice.Restore().Variances);
        Assert.Equal((6m, 600m, 0m), (Assert.Single(one.Invoice.ServiceLineMatches!).Quantity, one.Invoice.ServiceLineMatches![0].ExpectedNet,
            one.Invoice.ServiceLineMatches[0].PreviouslyInvoicedQuantity));
        var variance = Assert.Single(two.Invoice.Restore().Variances);
        Assert.Equal(("Price", 400m, 410m), (variance.Kind, variance.Expected, variance.Actual));
        Assert.True((await MatchServiceLineInvoiceAsync(run, first, order, line, "6", "SENTETIK-service-line-first")).IsReplay);
        Assert.Equal(10m, await run.ScalarAsync<decimal>("SELECT SUM(Quantity) FROM purchasing.InvoiceServiceLineBindings WHERE OrderLineId=@id", ("@id", line)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceReceiptBindings"));
        Assert.Equal(movements, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements"));

        var excess = await StoreServiceLineInvoiceAsync(run, 1m, 100m);
        Assert.Equal(409, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            MatchServiceLineInvoiceAsync(run, excess, order, line, "1", "SENTETIK-service-line-excess"))).Status);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceServiceLineBindings"));
        await using var foreign = run.Store(CompanyB);
        Assert.Empty(await foreign.Context.Set<PurchaseInvoiceServiceLineBindingRow>().AsNoTracking().ToArrayAsync());
    }

    [SqlServerFact]
    public async Task The_service_product_lines_migrations_Down_passes_with_only_goods_lines_and_refuses_while_a_service_line_exists()
    {
        await using var run = await Run.StartAsync();
        await InvoiceCostRateOrderAsync(run, null, Day);
        var guard = Assert.IsType<SqlOperation>(new AddPurchaseServiceProductLines().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        var (_, line, _) = await ServiceLineOrderAsync(run);

        Assert.Equal(52554, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.True(await run.ScalarAsync<bool>("SELECT IsService FROM purchasing.PurchaseOrderLines WHERE LineId=@id", ("@id", line)));
    }

    [SqlServerFact]
    public async Task An_invoiced_service_line_refuses_cancel_and_close_and_a_closed_service_remainder_is_never_invoiced()
    {
        // #1293 A P2-1 (Uygulama ayrıntısı, geri alınabilir): 6 of 10 hours invoiced; closing or cancelling the line would record
        // the invoiced hours as closed/cancelled, so both are refused under the line locks and nothing is written.
        await using var run = await Run.StartAsync();
        var (order, line, _) = await ServiceLineOrderAsync(run);
        var partial = await StoreServiceLineInvoiceAsync(run, 6m, 600m);
        await MatchServiceLineInvoiceAsync(run, partial, order, line, "6", "SENTETIK-service-line-partial");
        await using (var scope = run.Store(CompanyA))
        {
            Assert.Equal(PurchasingRuleCodes.ServiceLineInvoiced, (await Assert.ThrowsAsync<PurchasingRuleException>(() =>
                CloseServiceLineAsync(scope, run, order, line, "SENTETIK-service-line-close-invoiced"))).Code);
            Assert.Equal(PurchasingRuleCodes.ServiceLineInvoiced, (await Assert.ThrowsAsync<PurchasingRuleException>(() =>
                scope.Store.MutateOrderAsync(run.Envelope("SENTETIK-service-line-cancel-invoiced"), Hash("SENTETIK-service-line-cancel-invoiced"),
                    PurchasingCommands.OrderCancelV1, order, (candidate, now) => candidate.Cancel(candidate.Version, OrderApprover, "SENTETIK iptal", now),
                    new PurchasingMutationAudit("purchasing.purchase-order.remainder-cancelled.v1", "Cancel", "SENTETIK iptal")))).Code);
        }
        Assert.Equal((0m, 0m, (int)PurchaseOrderStatus.Approved), (
            await run.ScalarAsync<decimal>("SELECT Closed FROM purchasing.PurchaseOrderLines WHERE LineId=@id", ("@id", line)),
            await run.ScalarAsync<decimal>("SELECT Cancelled FROM purchasing.PurchaseOrderLines WHERE LineId=@id", ("@id", line)),
            await run.ScalarAsync<int>("SELECT Status FROM purchasing.PurchaseOrders WHERE Id=@id", ("@id", order))));

        // An unbilled service line may be closed; its closed remainder is then never invoiced (cap = ordered − cancelled − closed).
        var (closedOrder, closedLine, _) = await ServiceLineOrderAsync(run);
        await using (var scope = run.Store(CompanyA)) await CloseServiceLineAsync(scope, run, closedOrder, closedLine, "SENTETIK-service-line-close");
        Assert.Equal(10m, await run.ScalarAsync<decimal>("SELECT Closed FROM purchasing.PurchaseOrderLines WHERE LineId=@id", ("@id", closedLine)));
        var late = await StoreServiceLineInvoiceAsync(run, 1m, 100m);
        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            MatchServiceLineInvoiceAsync(run, late, closedOrder, closedLine, "1", "SENTETIK-service-line-closed-invoice"));
        Assert.Equal((409, PurchaseIncomingInvoice.ServiceLineOverInvoiced), (refused.Status, refused.Code));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceServiceLineBindings WHERE OrderLineId=@id", ("@id", closedLine)));
    }

    private static Task<PurchasingOrderStoreResult?> CloseServiceLineAsync(StoreScope scope, Run run, Guid order, Guid line, string key) =>
        scope.Store.MutateOrderAsync(run.Envelope(key), Hash(key), PurchasingCommands.OrderLineCloseV1, order,
            (candidate, now) => candidate.CloseLine(candidate.Version, line, OrderApprover, "SENTETIK kalan gelmeyecek", now),
            new PurchasingMutationAudit("purchasing.purchase-order.line-closed.v1", "CloseLine", "SENTETIK kapanış"));

    private static async Task<(Guid Order, Guid Line, long Version)> ServiceLineOrderAsync(Run run)
    {
        Guid orderId = Guid.NewGuid(); Guid lineId = Guid.NewGuid();
        await using StoreScope scope = run.Store(CompanyA);
        var order = PurchaseOrder.Create(orderId, CompanyA, AcceptanceSupplier,
            PurchaseOrderMoney.Of(InvoiceCostRateCurrency, "USD", InvoiceCostRateProfile, 1, 2), AcceptanceTime);
        order.AddLine(order.Version, lineId, AcceptanceProduct, ServiceLineHourUnit, Quantity.Of(10m, QuantityUnit.Measure), null,
            new PurchaseOrderLinePrice(100m, ServiceLineHourUnit), isService: true, AcceptanceTime);
        string createKey = $"service-line-create-{orderId:N}";
        await scope.Store.StoreOrderAsync(run.Envelope(createKey), Hash(createKey), AcceptanceAccount, Day, () => order,
            new Dictionary<Guid, string> { [lineId] = "product-v1" });
        string approveKey = $"service-line-approve-{orderId:N}";
        var approved = await scope.Store.MutateOrderAsync(run.Envelope(approveKey), Hash(approveKey), PurchasingCommands.OrderApproveV1, orderId,
            (candidate, now) => candidate.Approve(candidate.Version, OrderApprover, now), Approved);
        return (orderId, lineId, approved!.Order.Order.Version);
    }

    private static async Task<PurchaseIncomingInvoice> StoreServiceLineInvoiceAsync(Run run, decimal quantity, decimal net)
    {
        var id = Guid.NewGuid(); var amounts = new PurchaseInvoiceAmounts(net, net * .2m, 0m);
        var invoice = PurchaseIncomingInvoice.Record(id, CompanyA, AcceptanceSupplier, AcceptanceAccount, InvoiceCostRateCurrency,
            InvoiceCostRateCurrency, 2, 2, null,
            new(Guid.NewGuid(), 1, new string('a', 64), "SENTETIK-HZM-" + id.ToString("N"), Guid.NewGuid(), Day), amounts, null,
            [new(Guid.NewGuid(), 1, AcceptanceProduct, ServiceLineHourUnit, quantity, "Service", "service", 20m, amounts, null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, Day.AddDays(30), amounts.Payable, null)], run.Actor, AcceptanceTime);
        await using var scope = run.Store(CompanyA); var key = "SENTETIK-service-line-record-" + id.ToString("N");
        await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).RecordIncomingInvoiceAsync(invoice, run.Envelope(key), Hash(key), _ => Task.CompletedTask);
        return invoice;
    }

    private static async Task<PurchaseIncomingInvoiceOperationResultV1> MatchServiceLineInvoiceAsync(Run run, PurchaseIncomingInvoice invoice,
        Guid order, Guid line, string quantity, string key)
    {
        await using var scope = run.Store(CompanyA);
        var workflow = InvoiceWorkflow(run, scope, new(_ => Task.CompletedTask), InvoiceMatchSource(scope, new()));
        return await workflow.MatchAsync(invoice.Id, new("1", [], ServiceLines: [new(invoice.Lines[0].Id, order, line, quantity)]),
            new(key, run.Correlation, null, AcceptanceTime));
    }
}
