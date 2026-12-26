using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// URT-D128 through the service: the class the receiver picked reaches the stock label of a single and of a bulk receipt; a label
/// without one is received the same way and says so; the same key with another class is another request. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class PurchasingServiceTests
{
    [Theory]
    [InlineData(PurchaseReceiptCostClassV1.Trade)]
    [InlineData(PurchaseReceiptCostClassV1.Production)]
    [InlineData(null)]
    public async Task The_picked_cost_class_reaches_the_stock_and_the_answer_and_an_unpicked_one_stays_unpicked(string? costClass)
    {
        var (world, runner, _, orderId, lineId) = await PipeWorldAsync();

        var result = await world.Service(runner).RecordGoodsReceiptAsync(orderId, lineId, PipeReceipt(100) with { CostClass = costClass }, Metadata("class"));

        Assert.NotNull(runner.Stock);
        Assert.Equal((costClass, costClass), (runner.Stock.CostClass, result.Receipt.CostClass));
    }

    [Fact]
    public async Task A_replay_answers_the_first_requests_class_and_another_or_no_class_under_the_key_is_another_request()
    {
        var (world, runner, _, orderId, lineId) = await PipeWorldAsync();
        var request = PipeReceipt(100) with { CostClass = PurchaseReceiptCostClassV1.Production };
        runner.Original = OriginalPipeStock(orderId, lineId, request, 100) with { CostClass = PurchaseReceiptCostClassV1.Production };

        var replay = await world.Service(runner).RecordGoodsReceiptAsync(orderId, lineId, request, Metadata("class-replay"));
        Assert.Equal((true, PurchaseReceiptCostClassV1.Production), (replay.IsReplay, replay.Receipt.CostClass));

        foreach (var other in new[] { PurchaseReceiptCostClassV1.Trade, null })
        {
            var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service(runner)
                .RecordGoodsReceiptAsync(orderId, lineId, request with { CostClass = other }, Metadata("class-replay", "changed")));
            Assert.Equal((409, PurchasingProblemCodesV1.SameKeyPayloadMismatch), (refused.Status, refused.Code));
        }

        // The other way round: an unpicked receipt is not given a class by sending it again.
        runner.Original = runner.Original with { CostClass = null };
        var late = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service(runner)
            .RecordGoodsReceiptAsync(orderId, lineId, request, Metadata("class-replay", "late")));
        Assert.Equal((409, PurchasingProblemCodesV1.SameKeyPayloadMismatch), (late.Status, late.Code));
    }

    [Fact]
    public async Task A_bulk_receipt_gives_every_label_its_own_class()
    {
        var (world, _, batches, orderId, lineId) = await PipeWorldAsync();
        var version = (await world.Service().GetOrderDetailAsync(orderId)).Order.Version;
        string?[] classes = [PurchaseReceiptCostClassV1.Trade, null, PurchaseReceiptCostClassV1.Production];

        var result = await world.Service().SubmitGoodsReceiptBatchAsync(orderId, lineId, BatchOf(version, "7", false,
            [.. classes.Select((costClass, index) => PipeLabel($"SENTETIK-B-{index}", "400", 33) with { CostClass = costClass })]), Metadata("class-batch"));

        Assert.Equal(nameof(PurchaseGoodsReceiptBatchStatus.Posted), result.Batch.Status);
        Assert.Equal(classes, batches.Stocks.Select(stock => stock.CostClass));
        Assert.Equal(classes, result.Batch.Labels.Select(label => label.CostClass));
    }

    [Theory]
    [InlineData("")]
    [InlineData("trade")]
    [InlineData("SemiFinished")]
    [InlineData("FinishedProduced")]
    [InlineData("Unknown")]
    [InlineData("153")]
    public void A_receipt_takes_only_its_two_classes(string wrong)
    {
        PurchaseGoodsReceiptJsonV1.Validate(PipeReceipt(null) with { CostClass = PurchaseReceiptCostClassV1.Trade });
        Assert.Throws<JsonException>(() => PurchaseGoodsReceiptJsonV1.Validate(PipeReceipt(null) with { CostClass = wrong }));
        PurchaseGoodsReceiptBatchJsonV1.ValidateSubmit(BatchOf("3", "7", false, PipeLabel("SENTETIK-B-1", "480", 40) with { CostClass = "Production" }));
        Assert.Throws<JsonException>(() => PurchaseGoodsReceiptBatchJsonV1.ValidateSubmit(
            BatchOf("3", "7", false, PipeLabel("SENTETIK-B-1", "480", 40) with { CostClass = wrong })));
        var orderless = new RecordPurchaseUnorderedPhysicalReceiptV1(Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(), "SENTETIK", null, null,
            Guid.NewGuid(), Guid.NewGuid(), "10");
        Assert.True(PurchaseUnorderedPhysicalReceiptContractV1.Valid(orderless with { CostClass = "Production" }));
        Assert.False(PurchaseUnorderedPhysicalReceiptContractV1.Valid(orderless with { CostClass = wrong }));
        // Goods received outside kilograms take no class: Inventory refuses it there.
        var outsideKilograms = orderless with { MeasuredQuantityKg = null, BaseQuantity = "10" };
        Assert.True(PurchaseUnorderedPhysicalReceiptContractV1.Valid(outsideKilograms));
        Assert.False(PurchaseUnorderedPhysicalReceiptContractV1.Valid(outsideKilograms with { CostClass = "Production" }));
    }

    [Fact]
    public void An_unpicked_class_leaves_every_earlier_request_hash_as_it_was_and_a_picked_one_changes_it()
    {
        Assert.DoesNotContain("costClass", JsonSerializer.Serialize(PipeReceipt(null), PurchasingJson.Options), StringComparison.Ordinal);
        Assert.DoesNotContain("costClass", JsonSerializer.Serialize(PipeLabel("SENTETIK-B-1", "480", null), PurchasingJson.Options), StringComparison.Ordinal);
        Guid line = Guid.NewGuid();
        var orderless = new RecordPurchaseUnorderedPhysicalReceiptV1(Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(), "SENTETIK", null, null,
            Guid.NewGuid(), Guid.NewGuid(), "10");
        Assert.DoesNotContain("costClass", JsonSerializer.Serialize(orderless, PurchasingJson.Options), StringComparison.Ordinal);
        Assert.NotEqual(PurchaseUnorderedPhysicalReceiptContractV1.Hash(line, line, orderless),
            PurchaseUnorderedPhysicalReceiptContractV1.Hash(line, line, orderless with { CostClass = PurchaseReceiptCostClassV1.Trade }));
    }

    [Fact]
    public void The_receipt_that_corrects_another_one_takes_no_new_class()
    {
        var next = PipeReceipt(null, "2") with { ExpectedPurchaseOrderVersion = "4" };
        PurchaseReceiptReversalJsonV1.Validate(ReversalRequest() with { ReplacementReceipt = next });
        Assert.Throws<JsonException>(() => PurchaseReceiptReversalJsonV1.Validate(
            ReversalRequest() with { ReplacementReceipt = next with { CostClass = PurchaseReceiptCostClassV1.Trade } }));
    }
}
