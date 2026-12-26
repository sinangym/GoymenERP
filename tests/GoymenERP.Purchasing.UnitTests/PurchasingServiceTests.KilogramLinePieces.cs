using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// AG-020 / KIM-D66 / KIM-D128 (KLN-D119) through the service: a delivery on a KILOGRAM line of a card that has the ADET unit names
/// its counted pieces; they reach the stock label beside the kilograms and leave the order, the acceptance and the price in
/// kilograms. A card without the unit keeps the kilogram-only receipt. The count is never derived. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class PurchasingServiceTests
{
    private static async Task<(World World, ReceiptRunner Runner, BatchRunner Batches, Guid Order, Guid Line)> PipeWorldAsync(
        PurchaseProductPieceUnitAnswerV1 card = PurchaseProductPieceUnitAnswerV1.OnCard, decimal? kilogramsPerPiece = 12m)
    {
        var batches = new BatchRunner();
        var world = new World
        {
            Bindings = new(CreatePermission, ReadPermission, ApprovePermission, CreatePermission),
            ProductPieceUnits = new FixedPieceUnits(card),
            TheoreticalKilograms = new FakeTheoreticalKilograms
            {
                Answer = kilogramsPerPiece is { } perPiece
                    ? PurchaseTheoreticalKilogramsPerUnitAnswerV1.Found(perPiece, "product.kg-per-unit.v1/sentetik")
                    : PurchaseTheoreticalKilogramsPerUnitAnswerV1.Without(PurchaseTheoreticalKilogramsPerUnitOutcomeV1.Unavailable),
            },
            ReceiptPolicy = new FixedReceiptPolicy(new PurchaseGoodsReceiptPolicyV1(1m, null, null)),
            BatchStore = new FakeBatchStore(),
            BatchTransactions = batches,
        };
        var created = await world.Service().CreateOrderAsync(OrderOf(null, null, "1200"), Metadata("pipe-create"));
        await world.AsApprover(() => world.Service().ApproveOrderAsync(created.Detail.Order.Id, new("2"), Metadata("pipe-approve")));
        return (world, new ReceiptRunner(), batches, created.Detail.Order.Id, created.Detail.Lines[0].LineId);
    }

    private static RecordPurchaseGoodsReceiptV1 PipeReceipt(int? pieces, string kg = "1200") =>
        ReceiptRequest() with { AcceptedQuantity = kg, MeasuredQuantityKg = kg, PieceCount = pieces };

    private static PurchaseGoodsReceiptBatchLabelInputV1 PipeLabel(string supplierNo, string kg, int? pieces) =>
        BatchLabel(supplierNo, kg, null) with { PieceCount = pieces };

    private static PurchaseReceiptStockRequestV1 OriginalPipeStock(Guid orderId, Guid lineId, RecordPurchaseGoodsReceiptV1 request, int? pieces) =>
        new(Company, request.AcceptanceId, orderId, lineId, "4", Product, "7", KgUnit, request.LotId, request.LabelId, request.LabelCode,
            null, null, [], "Company", Company, "Company", Company, request.LocationId, request.MovementId, request.MeasuredQuantityKg,
            request.OccurredAtUtc) { PieceCount = pieces };

    [Fact]
    public async Task Counted_pipes_reach_the_stock_beside_the_kilograms_and_the_acceptance_stays_in_kilograms()
    {
        var (world, runner, _, orderId, lineId) = await PipeWorldAsync();

        var result = await world.Service(runner).RecordGoodsReceiptAsync(orderId, lineId, PipeReceipt(100), Metadata("pipe-receipt"));

        Assert.Equal((100, "1200"), (runner.Stock!.PieceCount, runner.Stock.QuantityKg));
        // The acceptance (and so the kg price and the invoice match) knows only the kilograms.
        Assert.Equal(("1200", (string?)null), (runner.Purchase!.AcceptedQuantity, runner.Purchase.MeasuredQuantityKg));
        Assert.Equal(100, result.Receipt.PieceCount);
        Assert.Equal(new PurchaseGoodsReceiptPieceKilogramsV1(100, "12", "1200", "1200", "0",
            nameof(GoodsReceiptKgVarianceOutcome.Exact), "1"), result.PieceKilograms);
        Assert.Equal(result.PieceKilograms, runner.Purchase.PieceKilograms);
    }

    [Fact]
    public async Task A_kilogram_difference_from_the_counted_pipes_only_warns()
    {
        var (world, runner, _, orderId, lineId) = await PipeWorldAsync();

        // 90 x 12 = 1.080 kg theoretical, 1.200 kg weighed: +120 kg, far outside 1 %; the receipt stands.
        var result = await world.Service(runner).RecordGoodsReceiptAsync(orderId, lineId, PipeReceipt(90), Metadata("pipe-deviation"));

        Assert.Equal(("120", nameof(GoodsReceiptKgVarianceOutcome.OutsideTolerance)),
            (result.PieceKilograms!.DifferenceKg, result.PieceKilograms.VarianceOutcome));
        Assert.Equal(90, runner.Stock!.PieceCount);
        Assert.Contains("commit", runner.Events);
    }

    [Fact]
    public async Task A_card_without_a_readable_kg_per_piece_receives_its_pipes_without_a_comparison()
    {
        var (world, runner, _, orderId, lineId) = await PipeWorldAsync(kilogramsPerPiece: null);

        var result = await world.Service(runner).RecordGoodsReceiptAsync(orderId, lineId, PipeReceipt(100), Metadata("pipe-no-weight"));

        Assert.Equal(100, runner.Stock!.PieceCount);
        Assert.Null(result.PieceKilograms);
    }

    [Theory]
    [InlineData(PurchaseProductPieceUnitAnswerV1.OnCard, null, 400, PurchaseGoodsReceiptCodesV1.PieceCountRequired)]
    [InlineData(PurchaseProductPieceUnitAnswerV1.NotOnCard, 100, 400, PurchaseGoodsReceiptCodesV1.PieceCountNotExpected)]
    [InlineData(PurchaseProductPieceUnitAnswerV1.Unavailable, 100, 503, PurchaseGoodsReceiptCodesV1.Unavailable)]
    [InlineData(PurchaseProductPieceUnitAnswerV1.Denied, 100, 403, "forbidden")]
    public async Task The_card_decides_and_a_wrong_count_or_an_unreadable_card_records_nothing(PurchaseProductPieceUnitAnswerV1 card,
        int? pieces, int status, string code)
    {
        var (world, runner, batches, orderId, lineId) = await PipeWorldAsync(card);
        var detail = await world.Service().GetOrderDetailAsync(orderId);

        var single = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            world.Service(runner).RecordGoodsReceiptAsync(orderId, lineId, PipeReceipt(pieces), Metadata("pipe-refused")));
        var bulk = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().SubmitGoodsReceiptBatchAsync(orderId, lineId,
            BatchOf(detail.Order.Version, "7", false, PipeLabel("SENTETIK-B-1", "1200", pieces)), Metadata("pipe-refused-batch")));

        Assert.Equal((status, code), (single.Status, single.Code));
        Assert.Equal((status, code), (bulk.Status, bulk.Code));
        if (status == 400)
        {
            Assert.Equal("pieceCount", Assert.Single(single.Errors).Field);
            Assert.Equal("labels[0].pieceCount", Assert.Single(bulk.Errors).Field);
        }

        Assert.DoesNotContain("purchase", runner.Events);
        Assert.Null(runner.Stock);
        Assert.Empty(batches.Purchases);
    }

    [Fact]
    public async Task An_unwired_card_read_stops_a_kilogram_delivery_instead_of_guessing()
    {
        var (world, runner, _, orderId, lineId) = await PipeWorldAsync();
        world.ProductPieceUnits = null;

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            world.Service(runner).RecordGoodsReceiptAsync(orderId, lineId, PipeReceipt(100), Metadata("pipe-unwired")));

        Assert.Equal((503, PurchaseGoodsReceiptCodesV1.Unavailable), (refusal.Status, refusal.Code));
        Assert.Null(runner.Stock);
    }

    [Fact]
    public async Task A_piece_line_takes_no_second_count()
    {
        var (world, runner, orderId, lineId) = await PieceReceiptWorldAsync(1m);

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service(runner).RecordGoodsReceiptAsync(orderId, lineId,
            PieceReceipt("100", "1250.4") with { PieceCount = 100 }, Metadata("piece-second-count")));

        Assert.Equal((400, PurchaseGoodsReceiptCodesV1.PieceCountNotExpected), (refusal.Status, refusal.Code));
        Assert.Empty(runner.Events);
    }

    [Fact]
    public async Task A_kilogram_receipt_recorded_before_the_card_had_the_unit_still_replays_without_a_count()
    {
        var (world, runner, _, orderId, lineId) = await PipeWorldAsync();
        var request = PipeReceipt(null);
        runner.Original = OriginalPipeStock(orderId, lineId, request, null);

        var replay = await world.Service(runner).RecordGoodsReceiptAsync(orderId, lineId, request, Metadata("pipe-old"));

        Assert.True(replay.IsReplay);
        Assert.Null(replay.Receipt.PieceCount);
    }

    [Fact]
    public async Task A_replay_answers_the_recorded_count_and_comparison_and_another_count_is_another_request()
    {
        var (world, runner, _, orderId, lineId) = await PipeWorldAsync();
        var request = PipeReceipt(100);
        var first = await world.Service(runner).RecordGoodsReceiptAsync(orderId, lineId, request, Metadata("pipe-replay"));
        runner.Original = OriginalPipeStock(orderId, lineId, request, 100);
        runner.RecordedPieceKilograms = first.PieceKilograms;

        var replay = await world.Service(runner).RecordGoodsReceiptAsync(orderId, lineId, request, Metadata("pipe-replay", "retry"));
        var changed = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service(runner)
            .RecordGoodsReceiptAsync(orderId, lineId, request with { PieceCount = 98 }, Metadata("pipe-replay", "changed")));

        Assert.Equal((true, 100, first.PieceKilograms), (replay.IsReplay, replay.Receipt.PieceCount, replay.PieceKilograms));
        Assert.Equal((409, PurchasingProblemCodesV1.SameKeyPayloadMismatch), (changed.Status, changed.Code));
    }

    [Fact]
    public async Task A_bulk_receipt_carries_every_labels_pipes_to_the_stock_and_compares_the_total_once()
    {
        var (world, _, batches, orderId, lineId) = await PipeWorldAsync();
        var version = (await world.Service().GetOrderDetailAsync(orderId)).Order.Version;

        var result = await world.Service().SubmitGoodsReceiptBatchAsync(orderId, lineId, BatchOf(version, "7", false,
            PipeLabel("SENTETIK-B-1", "480", 40), PipeLabel("SENTETIK-B-2", "720", 60)), Metadata("pipe-batch"));

        Assert.Equal(nameof(PurchaseGoodsReceiptBatchStatus.Posted), result.Batch.Status);
        Assert.Equal([(40, "480"), (60, "720")], batches.Stocks.Select(stock => (stock.PieceCount!.Value, stock.QuantityKg)));
        Assert.All(batches.Purchases, stage => Assert.Null(stage.MeasuredQuantityKg));
        Assert.Equal(["480", "720"], batches.Purchases.Select(stage => stage.AcceptedQuantity));
        Assert.Equal([40, 60], result.Batch.Labels.Select(label => label.PieceCount));
        Assert.Null(result.Batch.PieceKilograms); // the record keeps the counts; the comparison is this answer's own warning
        Assert.Equal((100, "0"), (result.PieceKilograms!.PieceCount, result.PieceKilograms.DifferenceKg));
    }

    [Fact]
    public async Task One_label_without_its_count_refuses_the_whole_bulk_receipt()
    {
        var (world, _, batches, orderId, lineId) = await PipeWorldAsync();
        var version = (await world.Service().GetOrderDetailAsync(orderId)).Order.Version;

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().SubmitGoodsReceiptBatchAsync(orderId, lineId,
            BatchOf(version, "7", false, PipeLabel("SENTETIK-B-1", "480", 40), PipeLabel("SENTETIK-B-2", "720", null)), Metadata("pipe-batch-half")));

        Assert.Equal((400, PurchaseGoodsReceiptCodesV1.PieceCountRequired), (refusal.Status, refusal.Code));
        Assert.Equal("labels[1].pieceCount", Assert.Single(refusal.Errors).Field);
        Assert.Empty(batches.Stocks);
    }

    [Theory]
    [InlineData(PurchaseProductPieceUnitAnswerV1.OnCard, true)]
    [InlineData(PurchaseProductPieceUnitAnswerV1.NotOnCard, false)]
    public async Task Receipt_options_tell_whether_a_kilogram_line_needs_the_count(PurchaseProductPieceUnitAnswerV1 card, bool required)
    {
        var (world, reader, orderId, lineId, _) = await ReceiptDetailWorldAsync();
        world.ProductPieceUnits = new FixedPieceUnits(card);

        var options = await world.Service(reads: reader).GetGoodsReceiptOptionsAsync(orderId, lineId);

        Assert.Equal(required, options.PieceCountRequired);
    }

    [Fact]
    public void A_count_is_a_positive_whole_number_and_its_absence_keeps_the_earlier_request_hashes()
    {
        Assert.DoesNotContain("pieceCount", System.Text.Json.JsonSerializer.Serialize(PipeReceipt(null), PurchasingJson.Options), StringComparison.Ordinal);
        Assert.DoesNotContain("pieceCount", System.Text.Json.JsonSerializer.Serialize(PipeLabel("SENTETIK-B-1", "480", null), PurchasingJson.Options),
            StringComparison.Ordinal);
        Assert.Throws<System.Text.Json.JsonException>(() => PurchaseGoodsReceiptBatchJsonV1.ValidateSubmit(
            BatchOf("3", "7", false, PipeLabel("SENTETIK-B-1", "480", 0))));
        PurchaseGoodsReceiptBatchJsonV1.ValidateSubmit(BatchOf("3", "7", false, PipeLabel("SENTETIK-B-1", "480", 40)));
    }
}
