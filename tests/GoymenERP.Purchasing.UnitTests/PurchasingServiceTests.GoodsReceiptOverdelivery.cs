using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// AG-177 (ALS-D114, ALS-D116, ALS-D117, R18 decision 5) through the service. The synthetic line is 10 kg and the synthetic thresholds are
/// 2 % (warning) and 5 % (approval), version 3. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class PurchasingServiceTests
{
    private const string OverdeliveryPermission = PurchasingPermissionManifestV1.GoodsReceiptsApproveOverdelivery;
    private const string VariancePermission = PurchasingPermissionManifestV1.GoodsReceiptsApproveVariance;

    [Theory]
    [InlineData("10", "None", "0")]
    [InlineData("10.2", "Silent", "0.2")]
    [InlineData("10.5", "Warning", "0.5")]
    public async Task A_single_receipt_up_to_the_approval_threshold_posts_with_its_recorded_judgement(string accepted, string outcome, string excess)
    {
        var (world, runner, orderId, lineId) = await ReceiptWorldAsync();

        var result = await world.Service(runner).RecordGoodsReceiptAsync(orderId, lineId, ReceiptRequest() with { AcceptedQuantity = accepted }, Metadata("over-1"));

        Assert.Equal(new PurchaseReceiptOverdeliveryV1(outcome, "OrderLine", "10", excess, excess, WarningPercent: "2", ApprovalPercent: "5", PolicyVersion: "3"),
            result.Overdelivery);
        Assert.Equal(excess, PurchaseAcceptanceParticipantContractV1.FormatQuantity(runner.Purchase!.PermittedLineExcess));
        Assert.Contains("commit", runner.Events);
    }

    [Fact]
    public async Task A_single_receipt_above_the_approval_threshold_records_nothing_and_names_the_way_on()
    {
        var (world, runner, orderId, lineId) = await ReceiptWorldAsync();

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service(runner).RecordGoodsReceiptAsync(orderId, lineId,
            ReceiptRequest() with { AcceptedQuantity = "10.501" }, Metadata("over-2")));

        Assert.Equal((409, PurchaseReceiptOverdeliveryCodesV1.ApprovalRequired), (refusal.Status, refusal.Code));
        Assert.Null(runner.Purchase);
        Assert.Null(runner.Stock);
        Assert.DoesNotContain("commit", runner.Events);
    }

    [Theory]
    [InlineData("missing", 409, GoodsReceiptOverdeliveryRuleCodes.PolicyMissing)]
    [InlineData("invalid", 503, GoodsReceiptOverdeliveryRuleCodes.PolicyInvalid)]
    [InlineData("unwired", 503, PurchaseGoodsReceiptCodesV1.Unavailable)]
    public async Task A_kilogram_delivery_without_usable_thresholds_is_refused_with_its_reason_even_without_an_excess(string fault, int status, string code)
    {
        var (world, runner, orderId, lineId) = await ReceiptWorldAsync();
        world.OverdeliveryPolicies = fault switch { "missing" => new FixedOverdeliveryPolicies(null), "invalid" => new FixedOverdeliveryPolicies(6m, 5m), _ => null };

        var single = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            world.Service(runner).RecordGoodsReceiptAsync(orderId, lineId, ReceiptRequest(), Metadata("no-policy")));

        Assert.Equal((status, code), (single.Status, single.Code));
        Assert.Null(runner.Purchase);
    }

    [Fact]
    public async Task An_excess_with_a_kg_variance_needs_both_decisions_in_any_order_and_posts_once_with_the_last()
    {
        foreach (var varianceFirst in new[] { true, false })
        {
            var (world, runner, orderId, lineId, version, product) = await BatchWorldAsync(pieceLine: false, tolerance: 1m);
            var pending = await world.Service().SubmitGoodsReceiptBatchAsync(orderId, lineId, BatchOf(version, product, false,
                BatchLabel("SENTETIK-1", "9.5", null), BatchLabel("SENTETIK-2", "1.5", null)), Metadata("both"));
            Assert.Equal(["Variance", "Overdelivery"], pending.Batch.PendingDecisions);
            var id = pending.Batch.BatchId;

            async Task<PurchaseGoodsReceiptBatchResponseV1> Decide(bool variance, string expected)
            {
                var result = await world.AsApprover(() => variance
                    ? world.Service().ApproveGoodsReceiptBatchAsync(orderId, id, new(expected, null), Metadata("both-v"))
                    : world.Service().ApproveGoodsReceiptBatchOverdeliveryAsync(orderId, id, new(expected, null), Metadata("both-o")));
                Assert.Equal(variance ? VariancePermission : OverdeliveryPermission, world.Authority.LastPermission);
                return result;
            }

            var first = await Decide(varianceFirst, "1");
            Assert.Equal(("PendingApproval", "2"), (first.Batch.Status, first.Batch.Version));
            Assert.Equal([varianceFirst ? "Overdelivery" : "Variance"], first.Batch.PendingDecisions);
            Assert.Empty(runner.Purchases);
            Assert.Empty(runner.Stocks);

            // The decision already given is not asked again, and never answers the other one.
            var again = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.AsApprover(() => varianceFirst
                ? world.Service().ApproveGoodsReceiptBatchAsync(orderId, id, new("2", null), Metadata("both-again"))
                : world.Service().ApproveGoodsReceiptBatchOverdeliveryAsync(orderId, id, new("2", null), Metadata("both-again"))));
            Assert.Equal((409, PurchaseGoodsReceiptBatchRuleCodes.NotPending), (again.Status, again.Code));

            var last = await Decide(!varianceFirst, "2");
            Assert.Equal(("Posted", "3"), (last.Batch.Status, last.Batch.Version));
            Assert.Null(last.Batch.PendingDecisions);
            Assert.Equal((Approver, Approver), (last.Batch.DecidedBy, last.Batch.OverdeliveryDecision!.DecidedBy));
            Assert.Equal(2, runner.Stocks.Count);
            // The second label alone passes the line (0.5 kg were left): both labels together never pass the approved excess.
            Assert.Equal([1m, 1m], runner.Purchases.Select(stage => stage.PermittedLineExcess));

            var replay = await Decide(!varianceFirst, "2");
            Assert.True(replay.IsReplay);
            Assert.Equal(2, runner.Stocks.Count);
        }
    }

    [Fact]
    public async Task One_permission_never_gives_the_other_decision_and_the_preparer_gives_neither()
    {
        var (world, runner, orderId, lineId, version, product) = await BatchWorldAsync(pieceLine: false, tolerance: 1m);
        var pending = await world.Service().SubmitGoodsReceiptBatchAsync(orderId, lineId,
            BatchOf(version, product, false, BatchLabel("SENTETIK-1", "11", null)), Metadata("separate"));
        var id = pending.Batch.BatchId;

        world.Authority.Denied.Add(OverdeliveryPermission);
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.AsApprover(() =>
            world.Service().ApproveGoodsReceiptBatchOverdeliveryAsync(orderId, id, new("1", null), Metadata("s-1"))))).Status);
        world.Authority.Denied.Clear();
        var own = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            world.Service().ApproveGoodsReceiptBatchOverdeliveryAsync(orderId, id, new("1", null), Metadata("s-2")));
        Assert.Equal((409, PurchaseGoodsReceiptBatchRuleCodes.SameActor), (own.Status, own.Code));
        Assert.Empty(runner.Purchases);
    }

    [Fact]
    public async Task A_rejected_overdelivery_closes_the_whole_receipt_with_its_reason_and_no_stock()
    {
        var (world, runner, orderId, lineId, version, product) = await BatchWorldAsync(pieceLine: false, tolerance: 1m);
        var id = (await world.Service().SubmitGoodsReceiptBatchAsync(orderId, lineId,
            BatchOf(version, product, false, BatchLabel("SENTETIK-1", "11", null)), Metadata("r"))).Batch.BatchId;

        var rejected = await world.AsApprover(() => world.Service().RejectGoodsReceiptBatchOverdeliveryAsync(orderId, id, new("1", " SENTETIK fazla "), Metadata("r-1")));

        Assert.Equal(("Rejected", "SENTETIK fazla", (string?)null), (rejected.Batch.Status, rejected.Batch.OverdeliveryDecision!.Reason, rejected.Batch.DecidedBy));
        var variance = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.AsApprover(() =>
            world.Service().ApproveGoodsReceiptBatchAsync(orderId, id, new("2", null), Metadata("r-2"))));
        Assert.Equal(PurchaseGoodsReceiptBatchRuleCodes.NotPending, variance.Code);
        Assert.Empty(runner.Stocks);
    }

    [Theory]
    [InlineData("lower")]
    [InlineData("higher")]
    [InlineData("missing")]
    public async Task A_waiting_receipt_is_decided_with_the_threshold_version_it_was_submitted_under(string later)
    {
        var (world, runner, orderId, lineId, version, product) = await BatchWorldAsync(pieceLine: false, tolerance: 100m);
        var pending = await world.Service().SubmitGoodsReceiptBatchAsync(orderId, lineId,
            BatchOf(version, product, true, BatchLabel("SENTETIK-1", "11", null)), Metadata("later"));
        world.OverdeliveryPolicies = later switch
        {
            "lower" => new FixedOverdeliveryPolicies(0m, 0m, 4), "higher" => new FixedOverdeliveryPolicies(90m, 95m, 4), _ => new FixedOverdeliveryPolicies(null),
        };

        var posted = await world.AsApprover(() => world.Service().ApproveGoodsReceiptBatchOverdeliveryAsync(orderId, pending.Batch.BatchId,
            new("1", null), Metadata("later-1")));

        Assert.Equal("Posted", posted.Batch.Status);
        Assert.Equal(pending.Batch.Overdelivery, posted.Batch.Overdelivery);
        Assert.Equal(("ApprovalRequired", "3"), (posted.Batch.Overdelivery!.Outcome, posted.Batch.Overdelivery.PolicyVersion));
        Assert.Equal(3, Assert.Single(runner.Purchases).Overdelivery!.Policy!.Version);
    }

    [Fact]
    public async Task An_excess_that_grew_while_the_receipt_waited_is_not_posted_with_the_old_approval()
    {
        var (world, runner, orderId, lineId, version, product) = await BatchWorldAsync(pieceLine: false, tolerance: 100m);
        var pending = await world.Service().SubmitGoodsReceiptBatchAsync(orderId, lineId,
            BatchOf(version, product, true, BatchLabel("SENTETIK-1", "11", null)), Metadata("grew"));
        Assert.Equal(["Overdelivery"], pending.Batch.PendingDecisions);
        var order = (await world.Store.FindOrderAsync(orderId))!.Order;
        order.RecordAcceptance(order.Version, Guid.NewGuid(), lineId, Quantity.Of(4m, QuantityUnit.Kilogram), DateTimeOffset.UtcNow);

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.AsApprover(() =>
            world.Service().ApproveGoodsReceiptBatchOverdeliveryAsync(orderId, pending.Batch.BatchId, new("1", null), Metadata("grew-1"))));

        Assert.Equal((409, PurchaseReceiptOverdeliveryCodesV1.Changed), (refusal.Status, refusal.Code));
        Assert.Empty(runner.Purchases);
    }

    [Fact]
    public async Task Four_tonnes_on_a_three_and_a_half_tonne_slice_is_measured_again_when_another_tonne_arrives_and_enters_stock_once()
    {
        var world = new World { Bindings = new(CreatePermission, ReadPermission, ApprovePermission, CreatePermission) };
        world.ReceiptPolicy = new FixedReceiptPolicy(new PurchaseGoodsReceiptPolicyV1(1m, null, null));
        var runner = new BatchRunner();
        world.BatchStore = new FakeBatchStore();
        world.BatchTransactions = runner;
        var created = await world.Service().CreateOrderAsync(OrderOf(null, null, "3500"), Metadata("slice-create"));
        var (orderId, lineId) = (created.Detail.Order.Id, created.Detail.Lines[0].LineId);
        await world.AsApprover(() => world.Service().ApproveOrderAsync(orderId, new("2"), Metadata("slice-approve")));
        var order = (await world.Store.FindOrderAsync(orderId))!.Order;
        var slice = Guid.NewGuid();
        order.SetLineDeliverySchedule(order.Version, lineId, [new(slice, Quantity.Of(3_500m, QuantityUnit.Kilogram), new DateOnly(2026, 12, 28))],
            "planner", DateTimeOffset.UtcNow);

        var first = await SubmitAsync("first");
        Assert.Equal(["Variance", "Overdelivery"], first.Batch.PendingDecisions);
        Assert.Equal(("DeliverySlice", "3500", "500"), (first.Batch.Overdelivery!.Basis, first.Batch.ExpectedQuantityKg, first.Batch.Overdelivery.ExcessQuantity));

        order.RecordAcceptance(order.Version, Guid.NewGuid(), lineId, Quantity.Of(1_000m, QuantityUnit.Kilogram), DateTimeOffset.UtcNow,
            sliceLink: new(slice, order.Lines.Single(line => line.Id == lineId).DeliveryScheduleVersion));
        var stale = await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAsync(first.Batch.BatchId, "first"));
        Assert.Equal((409, PurchaseReceiptOverdeliveryCodesV1.Changed), (stale.Status, stale.Code));
        Assert.Empty(runner.Stocks);

        var second = await SubmitAsync("second");
        Assert.Equal(["Variance", "Overdelivery"], second.Batch.PendingDecisions);
        Assert.Equal(("DeliverySlice", "2500", "1500"), (second.Batch.Overdelivery!.Basis, second.Batch.ExpectedQuantityKg, second.Batch.Overdelivery.ExcessQuantity));
        Assert.Equal("Posted", (await DecideAsync(second.Batch.BatchId, "second")).Batch.Status);
        Assert.Single(runner.Stocks);

        async Task<PurchaseGoodsReceiptBatchResponseV1> SubmitAsync(string key)
        {
            var detail = await world.Service().GetOrderDetailAsync(orderId);
            return await world.Service().SubmitGoodsReceiptBatchAsync(orderId, lineId, BatchOf(detail.Order.Version,
                detail.Lines.Single(line => line.LineId == lineId).ProductVersion, true, BatchLabel("SENTETIK-" + key, "4000", null)) with
            {
                DeliverySliceId = slice, DeliveryScheduleVersion = order.Lines.Single(line => line.Id == lineId).DeliveryScheduleVersion
                    .ToString(System.Globalization.CultureInfo.InvariantCulture),
            }, Metadata(key));
        }

        // The kg difference first, then the excess: only the last missing decision posts.
        async Task<PurchaseGoodsReceiptBatchResponseV1> DecideAsync(Guid batch, string key)
        {
            var waiting = await world.AsApprover(() => world.Service().ApproveGoodsReceiptBatchAsync(orderId, batch, new("1", null), Metadata(key + "-variance")));
            Assert.Equal(["Overdelivery"], waiting.Batch.PendingDecisions);
            Assert.Empty(runner.Stocks);
            return await world.AsApprover(() => world.Service().ApproveGoodsReceiptBatchOverdeliveryAsync(orderId, batch, new("2", null), Metadata(key + "-excess")));
        }
    }

    [Fact]
    public async Task A_delivery_on_a_fully_received_line_needs_both_approvals()
    {
        var (world, _, orderId, lineId, _, product) = await BatchWorldAsync(pieceLine: false, tolerance: 1m);
        var order = (await world.Store.FindOrderAsync(orderId))!.Order;
        order.RecordAcceptance(order.Version, Guid.NewGuid(), lineId, Quantity.Of(10m, QuantityUnit.Kilogram), DateTimeOffset.UtcNow);

        var pending = await world.Service().SubmitGoodsReceiptBatchAsync(orderId, lineId,
            BatchOf(order.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), product, true, BatchLabel("SENTETIK-1", "0.1", null)), Metadata("full"));

        Assert.Equal(["Variance", "Overdelivery"], pending.Batch.PendingDecisions);
        Assert.Equal(("0", "0.1"), (pending.Batch.ExpectedQuantityKg, pending.Batch.Overdelivery!.OrderLineExcessQuantity));
    }

    [Fact]
    public async Task A_linked_receipt_is_measured_against_its_slice_and_a_bad_link_is_refused_not_ignored()
    {
        var (world, runner, orderId, lineId, _, product) = await BatchWorldAsync(pieceLine: false, tolerance: 1m);
        var order = (await world.Store.FindOrderAsync(orderId))!.Order;
        var slice = Guid.NewGuid();
        order.SetLineDeliverySchedule(order.Version, lineId, [new(slice, Quantity.Of(4m, QuantityUnit.Kilogram), new DateOnly(2026, 12, 28)),
            new(Guid.NewGuid(), Quantity.Of(6m, QuantityUnit.Kilogram), new DateOnly(2027, 1, 11))], "planner", DateTimeOffset.UtcNow);
        var version = order.Version.ToString(System.Globalization.CultureInfo.InvariantCulture);
        SubmitPurchaseGoodsReceiptBatchV1 Linked(Guid id, string schedule, string kg) =>
            BatchOf(version, product, false, BatchLabel("SENTETIK-1", kg, null)) with { DeliverySliceId = id, DeliveryScheduleVersion = schedule };

        foreach (var (link, code) in new[] { (Linked(Guid.NewGuid(), version, "4"), GoodsReceiptOverdeliveryRuleCodes.SliceUnknown),
                     (Linked(slice, "2", "4"), GoodsReceiptOverdeliveryRuleCodes.SliceStale) })
        {
            var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().SubmitGoodsReceiptBatchAsync(orderId, lineId, link, Metadata("bad")));
            Assert.Equal((409, code), (refusal.Status, refusal.Code));
        }

        var exact = await world.Service().SubmitGoodsReceiptBatchAsync(orderId, lineId, Linked(slice, version, "4"), Metadata("exact"));
        Assert.Equal(("Posted", "4", "DeliverySlice", slice), (exact.Batch.Status, exact.Batch.ExpectedQuantityKg, exact.Batch.Overdelivery!.Basis, exact.Batch.Overdelivery.DeliverySliceId));
        Assert.Equal(new GoodsReceiptSliceLink(slice, order.Version), Assert.Single(runner.Purchases).SliceLink);
        // 5 kg on a 4 kg slice: over the slice, not over the line.
        var over = await world.Service().SubmitGoodsReceiptBatchAsync(orderId, lineId, Linked(slice, version, "5"), Metadata("over"));
        Assert.Equal(("ApprovalRequired", "1", "0"), (over.Batch.Overdelivery!.Outcome, over.Batch.Overdelivery.ExcessQuantity, over.Batch.Overdelivery.OrderLineExcessQuantity));
    }

    [Fact]
    public void The_slice_link_is_both_or_neither_and_stays_out_of_an_unlinked_request()
    {
        var single = ReceiptRequest();
        var bulk = BatchOf("3", "7", false, BatchLabel("SENTETIK-1", "1", null));
        Assert.DoesNotContain("deliverySlice", System.Text.Json.JsonSerializer.Serialize(single, PurchasingJson.Options), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("deliverySlice", System.Text.Json.JsonSerializer.Serialize(bulk, PurchasingJson.Options), StringComparison.OrdinalIgnoreCase);
        PurchaseGoodsReceiptJsonV1.Validate(single with { DeliverySliceId = Guid.NewGuid(), DeliveryScheduleVersion = "4" });
        foreach (var (slice, version) in new (Guid?, string?)[] { (Guid.NewGuid(), null), (null, "4"), (Guid.Empty, "4"), (Guid.NewGuid(), "04"), (Guid.NewGuid(), "0") })
        {
            Assert.Throws<System.Text.Json.JsonException>(() => PurchaseGoodsReceiptJsonV1.Validate(single with { DeliverySliceId = slice, DeliveryScheduleVersion = version }));
            Assert.Throws<System.Text.Json.JsonException>(() => PurchaseGoodsReceiptBatchJsonV1.ValidateSubmit(bulk with { DeliverySliceId = slice, DeliveryScheduleVersion = version }));
        }
    }
}
