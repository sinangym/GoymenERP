using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;
using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>A bulk receipt that waits for an approval was entered for the order's supplier: the supplier does not change under it.</summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    private const string ReceiptPending = "purchasing_supplier_revision_receipt_pending";

    [SqlServerFact]
    public async Task A_waiting_receipt_keeps_the_supplier_until_it_is_decided_and_the_refusal_names_it()
    {
        await using var run = await Run.StartAsync();
        var (order, line, version) = await InvoiceCostRateOrderAsync(run, SupplierRevisionMoney(), Day);
        var waiting = await WaitingReceiptAsync(run, order, line);
        var supplier = Guid.NewGuid();

        var refusal = await Assert.ThrowsAsync<PurchasingRuleException>(() => ReviseWaitingSupplierAsync(run, order, version, supplier, "waiting-revise"));
        Assert.Equal(ReceiptPending, refusal.Code);
        Assert.Contains(waiting.Labels[0].LabelCode, refusal.Message, StringComparison.Ordinal);
        Assert.Equal((AcceptanceSupplier, version, PurchaseOrderStatus.Approved), await SupplierStateAsync(run, order));

        // Refusing the receipt ends the wait; the same change then passes.
        await using (var scope = BatchRejectScopeFor(run, CompanyA, attachAuditInterceptor: true))
            await SaveBatchRejectAsync(run, scope.Store, waiting, "waiting-reject", CancellationToken.None);
        Assert.NotNull(await ReviseWaitingSupplierAsync(run, order, version, supplier, "waiting-revise-again"));
        Assert.Equal((supplier, version + 1, PurchaseOrderStatus.Draft), await SupplierStateAsync(run, order));
    }

    [SqlServerFact]
    public async Task A_receipt_entered_while_the_supplier_changes_is_not_left_waiting_for_the_new_one()
    {
        await using var run = await Run.StartAsync();
        var (order, line, version) = await InvoiceCostRateOrderAsync(run, SupplierRevisionMoney(), Day);
        var supplier = Guid.NewGuid();
        Task<PurchaseGoodsReceiptBatchDraft>? entered = null;

        // The change already looked for a waiting receipt and is about to commit when the other person sends one for the old supplier.
        await ReviseWaitingSupplierAsync(run, order, version, supplier, "racing-revise", async call =>
        {
            if (call != 3) return;
            entered = Task.Run(() => WaitingReceiptAsync(run, order, line));
            await Task.WhenAny(entered, Task.Delay(TimeSpan.FromSeconds(2)));
        });

        Assert.Equal(supplier, (await SupplierStateAsync(run, order)).Supplier);
        var lost = await Assert.ThrowsAsync<PurchasingStoreException>(() => entered!);
        Assert.Equal(PurchasingStoreCodes.ConcurrentChange, lost.Code);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseGoodsReceiptBatches WHERE OrderId=@id", ("@id", order)));
    }

    [SqlServerFact]
    public async Task A_waiting_receipt_stops_the_cancellation_and_the_line_closure_until_it_is_decided()
    {
        await using var run = await Run.StartAsync();
        foreach (var command in new[] { PurchasingCommands.OrderCancelV1, PurchasingCommands.OrderCancelWithAllocationReleaseV1,
                     PurchasingCommands.OrderLineCloseV1, PurchasingCommands.OrderLineCloseWithAllocationReleaseV1 })
        {
            var (order, line, version) = await InvoiceCostRateOrderAsync(run, SupplierRevisionMoney(), Day);
            var waiting = await WaitingReceiptAsync(run, order, line);
            var refusal = await Assert.ThrowsAsync<PurchasingRuleException>(() => EndOrderAsync(run, command, order, line, version, "end-early-" + order));
            Assert.Equal(PurchasingRuleCodes.OrderReceiptPending, refusal.Code);
            Assert.StartsWith("Bu siparişte onay bekleyen mal kabul var. Önce kabulü onaylayın ya da reddedin.", refusal.Message, StringComparison.Ordinal);
            Assert.Contains(waiting.Labels[0].LabelCode, refusal.Message, StringComparison.Ordinal);
            Assert.Equal((AcceptanceSupplier, version, PurchaseOrderStatus.Approved), await SupplierStateAsync(run, order));

            // Another order's waiting receipt holds nothing here; this order's own decision ends the wait.
            await using (var scope = BatchRejectScopeFor(run, CompanyA, attachAuditInterceptor: true))
                await SaveBatchRejectAsync(run, scope.Store, waiting, "end-reject-" + order, CancellationToken.None);
            _ = await WaitingReceiptOnAnotherOrderAsync(run);
            Assert.NotNull(await EndOrderAsync(run, command, order, line, version, "end-again-" + order));
            Assert.Equal(PurchasingCommands.IsOrderCancellation(command) ? PurchaseOrderStatus.Cancelled : PurchaseOrderStatus.Approved, (await SupplierStateAsync(run, order)).Status);
        }
    }

    [SqlServerFact]
    public async Task A_receipt_entered_while_the_order_is_cancelled_or_its_line_closed_is_not_left_waiting()
    {
        await using var run = await Run.StartAsync();
        foreach (var command in new[] { PurchasingCommands.OrderCancelV1, PurchasingCommands.OrderLineCloseV1 })
        {
            var (order, line, version) = await InvoiceCostRateOrderAsync(run, SupplierRevisionMoney(), Day);
            Task<PurchaseGoodsReceiptBatchDraft>? entered = null;
            _ = await EndOrderAsync(run, command, order, line, version, "end-race-" + order, async () =>
            {
                entered = Task.Run(() => WaitingReceiptAsync(run, order, line, version));
                await Task.WhenAny(entered, Task.Delay(TimeSpan.FromSeconds(2)));
            });

            var lost = await Assert.ThrowsAsync<PurchasingStoreException>(() => entered!);
            Assert.Equal(PurchasingStoreCodes.ConcurrentChange, lost.Code);
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseGoodsReceiptBatches WHERE OrderId=@id", ("@id", order)));
            if (command != PurchasingCommands.OrderLineCloseV1) continue;

            // Reopened, the line takes receipts again; reopening itself waits for nothing.
            await using (var scope = run.Store(CompanyA))
                await scope.Store.MutateOrderAsync(run.Envelope("end-reopen"), Hash("end-reopen"), PurchasingCommands.OrderLineReopenV1, order,
                    (value, now) => value.ReopenLine(version + 1, line, run.Actor, "SENTETIK", now), new("purchasing.purchase-order.line-reopened.v1", "ReopenLine", "SENTETIK"));
            Assert.NotNull(await WaitingReceiptAsync(run, order, line, version + 2));
        }
    }

    [SqlServerFact]
    public async Task A_waiting_receipt_stops_the_joint_closure_of_the_goods_and_not_its_refusal()
    {
        await using var run = await Run.StartAsync();
        var (f, _, _) = await SixReceivedFourSlitAsync(run); var materials = new UnreturnedMaterials(); var goods = f.Parent.Order.Lines[0].Id;
        var view = await JointAsync(run, run.Actor, materials, service => service.GetJointClosureAsync(f.Parent.Order.Id));
        var asked = await RequestAsync(run, f, view, "waiting-joint-ask", goods, materials);
        var supplier = (await OrderAsync(run, f)).SupplierPartyId;
        var waiting = await WaitingReceiptAsync(run, f.Parent.Order.Id, goods, supplier: supplier);

        await RefusedAsync(409, PurchasingRuleCodes.OrderReceiptPending, () => DecideAsync(run, f, asked.ClosureId, "waiting-joint-yes", OrderApprover, materials));
        Assert.False((await OrderAsync(run, f)).Lines[0].IsClosed);
        await using (var scope = BatchRejectScopeFor(run, CompanyA, attachAuditInterceptor: true))
            await SaveBatchRejectAsync(run, scope.Store, waiting, "waiting-joint-reject", CancellationToken.None);
        // Not kept under the key: the same approval passes once the receipt is decided.
        _ = await DecideAsync(run, f, asked.ClosureId, "waiting-joint-yes", OrderApprover, materials);
        Assert.True((await OrderAsync(run, f)).Lines[0].IsClosed);
    }

    [SqlServerFact]
    public async Task A_joint_closure_of_the_goods_is_not_even_asked_while_a_receipt_waits_and_the_work_alone_is()
    {
        await using var run = await Run.StartAsync();
        var (f, _, _) = await SixReceivedFourSlitAsync(run); var materials = new UnreturnedMaterials(); var goods = f.Parent.Order.Lines[0].Id;
        var view = await JointAsync(run, run.Actor, materials, service => service.GetJointClosureAsync(f.Parent.Order.Id));
        _ = await WaitingReceiptAsync(run, f.Parent.Order.Id, goods, supplier: (await OrderAsync(run, f)).SupplierPartyId);
        await RefusedAsync(409, PurchasingRuleCodes.OrderReceiptPending, () => RequestAsync(run, f, view, "waiting-ask", goods, materials));
        Assert.Equal(0, await StepsAsync(run, f));

        // Giving up only the slitting leaves the order open for the goods that wait.
        var work = await RequestAsync(run, f, view, "waiting-work", null, materials, noLink: true);
        _ = await DecideAsync(run, f, work.ClosureId, "waiting-work-yes", OrderApprover, materials);
        Assert.False((await OrderAsync(run, f)).Lines[0].IsClosed);
    }

    private static async Task<PurchaseGoodsReceiptBatchDraft> WaitingReceiptOnAnotherOrderAsync(Run run)
    {
        var (order, line, _) = await InvoiceCostRateOrderAsync(run, SupplierRevisionMoney(), Day);
        return await WaitingReceiptAsync(run, order, line);
    }

    private static async Task<PurchasingOrderStoreResult?> EndOrderAsync(Run run, string command, Guid order, Guid line, long version, string key, Func<Task>? beforeSave = null)
    {
        await using var scope = run.Store(CompanyA);
        return await scope.Store.MutateOrderAsync(run.Envelope(key), Hash(key), command, order, (value, now) =>
            {
                if (PurchasingCommands.IsOrderCancellation(command)) value.Cancel(version, run.Actor, "SENTETIK", now);
                else value.CloseLine(version, line, run.Actor, "SENTETIK", now);
            }, (_, _, _) => beforeSave?.Invoke() ?? Task.CompletedTask,
            PurchasingCommands.IsOrderCancellation(command) ? new("purchasing.purchase-order.remainder-cancelled.v1", "Cancel", "SENTETIK")
                : new("purchasing.purchase-order.line-closed.v1", "CloseLine", "SENTETIK"));
    }

    private static async Task<PurchaseGoodsReceiptBatchDraft> WaitingReceiptAsync(Run run, Guid order, Guid line, long? orderVersion = null, Guid? supplier = null)
    {
        var draft = new PurchaseGoodsReceiptBatchDraft(Guid.NewGuid(), order, line, AcceptanceProduct, "product-v1", AcceptanceUnit, Guid.NewGuid(), T0,
            PurchaseGoodsReceiptBatchStatus.PendingApproval, 10m, 11m, GoodsReceiptKgVarianceOutcome.ToleranceNotSet, null, false,
            [new(1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), $"SENTETIK-{Guid.NewGuid():N}", GoodsReceiptLabelCodeSource.Entered, null, null, 11m, null, null)]) { SupplierPartyId = supplier ?? AcceptanceSupplier, OrderVersion = orderVersion };
        await using var scope = BatchRejectScopeFor(run, CompanyA, attachAuditInterceptor: true);
        await scope.Store.SaveNewAsync(draft, run.Envelope($"waiting-{draft.BatchId:N}"), Hash("waiting"), PurchaseGoodsReceiptBatchCommandsV1.SubmitV1);
        return draft;
    }

    private static async Task<PurchasingOrderStoreResult?> ReviseWaitingSupplierAsync(Run run, Guid order, long version, Guid supplier, string key, Func<int, Task>? at = null)
    {
        var calls = 0;
        await using var scope = run.Store(CompanyA);
        return await ((IPurchasingSupplierRevisionStoreV1)scope.Store).ReviseSupplierAsync(order, version, supplier, Guid.NewGuid(), "SENTETIK", run.Envelope(key), Hash(key),
            _ => at?.Invoke(++calls) ?? Task.CompletedTask);
    }

    private static async Task<(Guid Supplier, long Version, PurchaseOrderStatus Status)> SupplierStateAsync(Run run, Guid id)
    {
        await using var scope = run.Store(CompanyA);
        var order = (await scope.Store.FindOrderAsync(id))!.Order;
        return (order.SupplierPartyId, order.Version, order.Status);
    }
}
