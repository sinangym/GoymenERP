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
    public async Task A_partly_invoiced_service_line_closes_or_cancels_only_its_uninvoiced_remainder_and_takes_no_further_invoice()
    {
        // SINAN-CEVAP 7581557712 (#1189, "Evet, faturasız kalan kapansın"): 6 of 10 hours invoiced; a line closure or an order cancel
        // records only the 4 uninvoiced hours, the invoiced 6 stay, and the cap (ordered − cancelled − closed = 6) takes no more.
        await using var run = await Run.StartAsync();
        var (closedOrder, closedLine, _) = await ServiceLineOrderAsync(run);
        await MatchServiceLineInvoiceAsync(run, await StoreServiceLineInvoiceAsync(run, 6m, 600m), closedOrder, closedLine, "6",
            "SENTETIK-service-line-close-partial");
        await using (var scope = run.Store(CompanyA)) await CloseServiceLineAsync(scope, run, closedOrder, closedLine, "SENTETIK-service-line-close");
        Assert.Equal((4m, 0m, (int)PurchaseOrderStatus.Approved), (
            await run.ScalarAsync<decimal>("SELECT Closed FROM purchasing.PurchaseOrderLines WHERE LineId=@id", ("@id", closedLine)),
            await run.ScalarAsync<decimal>("SELECT Cancelled FROM purchasing.PurchaseOrderLines WHERE LineId=@id", ("@id", closedLine)),
            await run.ScalarAsync<int>("SELECT Status FROM purchasing.PurchaseOrders WHERE Id=@id", ("@id", closedOrder))));
        var afterClose = await Assert.ThrowsAsync<PurchasingServiceException>(async () => await MatchServiceLineInvoiceAsync(run,
            await StoreServiceLineInvoiceAsync(run, 1m, 100m), closedOrder, closedLine, "1", "SENTETIK-service-line-after-close"));
        Assert.Equal((409, PurchaseIncomingInvoice.ServiceLineOverInvoiced), (afterClose.Status, afterClose.Code));
        Assert.Equal(6m, await run.ScalarAsync<decimal>("SELECT SUM(Quantity) FROM purchasing.InvoiceServiceLineBindings WHERE OrderLineId=@id",
            ("@id", closedLine)));

        var (cancelledOrder, cancelledLine, _) = await ServiceLineOrderAsync(run);
        await MatchServiceLineInvoiceAsync(run, await StoreServiceLineInvoiceAsync(run, 6m, 600m), cancelledOrder, cancelledLine, "6",
            "SENTETIK-service-line-cancel-partial");
        await using (var scope = run.Store(CompanyA)) await CancelServiceOrderAsync(scope, run, cancelledOrder, "SENTETIK-service-line-cancel");
        Assert.Equal((0m, 4m, (int)PurchaseOrderStatus.Cancelled), (
            await run.ScalarAsync<decimal>("SELECT Closed FROM purchasing.PurchaseOrderLines WHERE LineId=@id", ("@id", cancelledLine)),
            await run.ScalarAsync<decimal>("SELECT Cancelled FROM purchasing.PurchaseOrderLines WHERE LineId=@id", ("@id", cancelledLine)),
            await run.ScalarAsync<int>("SELECT Status FROM purchasing.PurchaseOrders WHERE Id=@id", ("@id", cancelledOrder))));
        Assert.Equal(409, (await Assert.ThrowsAsync<PurchasingServiceException>(async () => await MatchServiceLineInvoiceAsync(run,
            await StoreServiceLineInvoiceAsync(run, 1m, 100m), cancelledOrder, cancelledLine, "1", "SENTETIK-service-line-after-cancel"))).Status);
        Assert.Equal(6m, await run.ScalarAsync<decimal>("SELECT SUM(Quantity) FROM purchasing.InvoiceServiceLineBindings WHERE OrderLineId=@id",
            ("@id", cancelledLine)));

        // A fully invoiced line has nothing left: close and cancel keep their nothing-to-close/cancel refusals and write nothing.
        var (fullOrder, fullLine, _) = await ServiceLineOrderAsync(run);
        await MatchServiceLineInvoiceAsync(run, await StoreServiceLineInvoiceAsync(run, 10m, 1000m), fullOrder, fullLine, "10",
            "SENTETIK-service-line-full");
        await using (var scope = run.Store(CompanyA))
        {
            Assert.Equal(PurchasingRuleCodes.LineNothingToClose, (await Assert.ThrowsAsync<PurchasingRuleException>(() =>
                CloseServiceLineAsync(scope, run, fullOrder, fullLine, "SENTETIK-service-line-close-full"))).Code);
            Assert.Equal(PurchasingRuleCodes.OrderNothingToCancel, (await Assert.ThrowsAsync<PurchasingRuleException>(() =>
                CancelServiceOrderAsync(scope, run, fullOrder, "SENTETIK-service-line-cancel-full"))).Code);
        }
        Assert.Equal((0m, 0m, (int)PurchaseOrderStatus.Approved), (
            await run.ScalarAsync<decimal>("SELECT Closed FROM purchasing.PurchaseOrderLines WHERE LineId=@id", ("@id", fullLine)),
            await run.ScalarAsync<decimal>("SELECT Cancelled FROM purchasing.PurchaseOrderLines WHERE LineId=@id", ("@id", fullLine)),
            await run.ScalarAsync<int>("SELECT Status FROM purchasing.PurchaseOrders WHERE Id=@id", ("@id", fullOrder))));
    }

    [SqlServerFact]
    public async Task A_partly_invoiced_service_line_closure_and_cancel_rebuild_and_replay_their_own_held_back_quantities()
    {
        // #1293 B review 3 P1-1 (SINAN-CEVAP 7581557712): the rebuild replays each closure or cancel with the invoiced quantity it held
        // back then (stored on its history row), never the current bindings, so the order loads again after a partial close or cancel.
        await using var run = await Run.StartAsync();
        var (closedOrder, closedLine, _) = await ServiceLineOrderAsync(run);
        await MatchServiceLineInvoiceAsync(run, await StoreServiceLineInvoiceAsync(run, 6m, 600m), closedOrder, closedLine, "6", "SENTETIK-rebuild-close-6");
        PurchasingOrderStoreResult? closed;
        await using (var scope = run.Store(CompanyA)) closed = await CloseServiceLineAsync(scope, run, closedOrder, closedLine, "SENTETIK-rebuild-close");
        Assert.Equal(6m, await run.ScalarAsync<decimal>(
            "SELECT InvoicedServiceQuantity FROM purchasing.PurchaseOrderLineClosureEvents WHERE LineId=@id", ("@id", closedLine)));
        await using (var scope = run.Store(CompanyA))
        {
            var loaded = Assert.Single((await scope.Store.FindOrderAsync(closedOrder))!.Order.Lines);
            Assert.Equal((4m, 0m, true), (loaded.ClosedQuantity.Value, loaded.CancelledQuantity.Value, loaded.IsClosed));
            Assert.True(loaded.InvoicedServiceQuantity.IsZero);
            var replay = await CloseServiceLineAsync(scope, run, closedOrder, closedLine, "SENTETIK-rebuild-close");
            Assert.Equal((PurchasingWriteOutcome.Replayed, closed!.Order.Order.Version, 4m),
                (replay!.Outcome, replay.Order.Order.Version, replay.Order.Order.Lines[0].ClosedQuantity.Value));
        }

        // Close → reopen → a new invoice (2 more) → close again: the first closure replays with 6, the second with 8.
        await using (var scope = run.Store(CompanyA))
            await scope.Store.MutateOrderAsync(run.Envelope("SENTETIK-rebuild-reopen"), Hash("SENTETIK-rebuild-reopen"), PurchasingCommands.OrderLineReopenV1,
                closedOrder, (candidate, now) => candidate.ReopenLine(candidate.Version, closedLine, OrderApprover, "SENTETIK yeniden aç", now),
                new PurchasingMutationAudit("purchasing.purchase-order.line-reopened.v1", "ReopenLine", "SENTETIK yeniden aç"));
        await MatchServiceLineInvoiceAsync(run, await StoreServiceLineInvoiceAsync(run, 2m, 200m), closedOrder, closedLine, "2", "SENTETIK-rebuild-close-2");
        await using (var scope = run.Store(CompanyA)) await CloseServiceLineAsync(scope, run, closedOrder, closedLine, "SENTETIK-rebuild-close-again");
        Assert.Equal(2m, await run.ScalarAsync<decimal>("SELECT Closed FROM purchasing.PurchaseOrderLines WHERE LineId=@id", ("@id", closedLine)));
        await using (var scope = run.Store(CompanyA))
        {
            var loaded = Assert.Single((await scope.Store.FindOrderAsync(closedOrder))!.Order.Lines);
            Assert.Equal((2m, true), (loaded.ClosedQuantity.Value, loaded.IsClosed));
        }

        var (cancelledOrder, cancelledLine, _) = await ServiceLineOrderAsync(run);
        await MatchServiceLineInvoiceAsync(run, await StoreServiceLineInvoiceAsync(run, 6m, 600m), cancelledOrder, cancelledLine, "6",
            "SENTETIK-rebuild-cancel-6");
        await using (var scope = run.Store(CompanyA)) await CancelServiceOrderAsync(scope, run, cancelledOrder, "SENTETIK-rebuild-cancel");
        await using (var scope = run.Store(CompanyA))
        {
            var loaded = (await scope.Store.FindOrderAsync(cancelledOrder))!.Order;
            Assert.Equal((PurchaseOrderStatus.Cancelled, 4m), (loaded.Status, Assert.Single(loaded.Lines).CancelledQuantity.Value));
            var replay = await CancelServiceOrderAsync(scope, run, cancelledOrder, "SENTETIK-rebuild-cancel");
            Assert.Equal(PurchasingWriteOutcome.Replayed, replay!.Outcome);
        }
    }

    [SqlServerFact]
    public async Task The_held_back_invoiced_service_migrations_Down_passes_with_no_held_back_quantity_and_refuses_while_one_exists()
    {
        await using var run = await Run.StartAsync();
        var (order, line, _) = await ServiceLineOrderAsync(run);
        await using (var scope = run.Store(CompanyA)) await CloseServiceLineAsync(scope, run, order, line, "SENTETIK-guard-close-unbilled");
        var guard = Assert.IsType<SqlOperation>(new RecordInvoicedServiceQuantitiesOnClosureAndCancel().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        var (heldOrder, heldLine, _) = await ServiceLineOrderAsync(run);
        await MatchServiceLineInvoiceAsync(run, await StoreServiceLineInvoiceAsync(run, 6m, 600m), heldOrder, heldLine, "6", "SENTETIK-guard-6");
        await using (var scope = run.Store(CompanyA)) await CloseServiceLineAsync(scope, run, heldOrder, heldLine, "SENTETIK-guard-close");

        Assert.Equal(52555, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(6m, await run.ScalarAsync<decimal>(
            "SELECT InvoicedServiceQuantity FROM purchasing.PurchaseOrderLineClosureEvents WHERE LineId=@id", ("@id", heldLine)));
    }

    private static Task<PurchasingOrderStoreResult?> CancelServiceOrderAsync(StoreScope scope, Run run, Guid order, string key) =>
        scope.Store.MutateOrderAsync(run.Envelope(key), Hash(key), PurchasingCommands.OrderCancelV1, order,
            (candidate, now) => candidate.Cancel(candidate.Version, OrderApprover, "SENTETIK iptal", now),
            new PurchasingMutationAudit("purchasing.purchase-order.remainder-cancelled.v1", "Cancel", "SENTETIK iptal"));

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
