using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchasingServiceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_receipt_older_than_the_supplier_change_is_not_approved_for_the_new_supplier(bool changed)
    {
        var world = new World { Bindings = new(CreatePermission, ReadPermission, ApprovePermission, CreatePermission, RevisePermission: RevisePermission) };
        var (order, line) = await SupplierRevisionApprovedOrderAsync(world);
        if (changed)
        {
            await world.Service().ReviseOrderSupplierAsync(order, new("3", Guid.NewGuid(), Guid.NewGuid(), "SENTETIK revision"), Metadata("old-receipt-revise"));
            var priced = await world.Service().SetSupplierRevisionPriceAsync(order, line, new("4", new("17.5")), Metadata("old-receipt-price"));
            await world.AsApprover(() => world.Service().ApproveOrderAsync(order, new(priced.Detail.Order.Version), Metadata("old-receipt-approve-order")));
        }

        world.ReceiptPolicy = new FixedReceiptPolicy(new PurchaseGoodsReceiptPolicyV1(1m, null, null));
        var runner = new BatchRunner(); var store = new FakeBatchStore();
        (world.BatchStore, world.BatchTransactions) = (store, runner);
        var detail = await world.Service().GetOrderDetailAsync(order);
        // The synthetic store dates every receipt before the change.
        var waiting = await world.Service().SubmitGoodsReceiptBatchAsync(order, line, BatchOf(detail.Order.Version, detail.Lines[0].ProductVersion, false,
            BatchLabel("SENTETIK-1", "9.5", null)), Metadata("old-receipt"));
        Assert.Equal("PendingApproval", waiting.Batch.Status);
        // The write is told whose goods they are, and on which version of the order they were entered.
        var written = (await store.FindAsync(order, waiting.Batch.BatchId))!.Batch;
        Assert.Equal((detail.Order.SupplierPartyId, detail.Order.Version), (written.SupplierPartyId, written.OrderVersion?.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        var approve = () => world.AsApprover(() => world.Service().ApproveGoodsReceiptBatchAsync(order, waiting.Batch.BatchId, new("1", null), Metadata("old-receipt-approve")));
        if (!changed) { Assert.Equal("Posted", (await approve()).Batch.Status); return; }
        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(approve);
        Assert.Equal((409, PurchaseGoodsReceiptBatchCodesV1.SupplierChanged), (refusal.Status, refusal.Code));
        Assert.Empty(runner.Purchases);
        Assert.Empty(runner.Stocks);
    }
}
