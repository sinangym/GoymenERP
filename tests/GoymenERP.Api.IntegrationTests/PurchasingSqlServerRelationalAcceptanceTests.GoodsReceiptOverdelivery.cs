using GoymenERP.BuildingBlocks.Quantities;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Quantity = GoymenERP.BuildingBlocks.Quantities.Quantity<GoymenERP.Modules.Purchasing.Domain.Quantities.PurchasingQuantityRefusals>;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-177 (ALS-D114, ALS-D116, ALS-D117, R18 decision 5) on real SQL Server. SENTETIK / NOT_ENV.</summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    private static readonly GoodsReceiptOverdeliveryPolicy SyntheticThresholds = new(10m, 20m, 4);

    [SqlServerFact]
    public async Task A_linked_overdelivery_is_stored_rebuilt_and_replayed_and_the_Down_passes_with_older_receipts_and_refuses_while_a_judged_one_exists()
    {
        await using Run run = await Run.StartAsync();
        string guard = Assert.IsType<SqlOperation>(new AddGoodsReceiptOverdelivery().DownOperations[0]).Sql;
        var (olderOrder, olderLine, olderVersion) = await ApprovedAcceptanceOrderAsync(run, 10m);
        await StageAndCommitAsync(run, CompanyA, AcceptanceRequest(new(olderOrder, olderLine, AcceptanceUnit, olderVersion), Guid.NewGuid(), "4"),
            Envelope("SENTETIK-over-older", "SENTETIK-over-older"));
        await run.ExecuteAsync(guard);

        var (orderId, lineId, approved) = await ApprovedAcceptanceOrderAsync(run, 10m);
        var slice = KgSlice(4m, ScheduleD1);
        await using (StoreScope a = run.Store(CompanyA))
        {
            await a.Store.MutateOrderAsync(run.Envelope("k-over-schedule"), Hash("k-over-schedule"), PurchasingCommands.OrderLineScheduleV1, orderId,
                (order, now) => order.SetLineDeliverySchedule(approved, lineId, [slice, KgSlice(6m, ScheduleD2)], run.Actor, now), LineScheduleSet);
        }

        var link = new GoodsReceiptSliceLink(slice.SliceId, approved + 1);
        PurchaseOrder current = await LoadAsync();
        // 11 kg on a 4 kg slice of a 10 kg line: 7 kg above the slice, 1 kg above the order.
        var judgement = GoodsReceiptOverdeliveryJudgement.Judge(current, lineId, Quantity.Of(11m, QuantityUnit.Kilogram), link, SyntheticThresholds);
        Assert.Equal((GoodsReceiptOverdeliveryOutcome.ApprovalRequired, 4m, 7m, 1m),
            (judgement.Outcome, judgement.ExpectedQuantity, judgement.ExcessQuantity, judgement.LineExcessQuantity));
        var request = AcceptanceRequest(new(orderId, lineId, AcceptanceUnit, current.Version), Guid.NewGuid(), "11") with
        {
            SliceLink = link, Overdelivery = judgement, PermittedLineExcess = 1m,
        };
        var envelope = Envelope("SENTETIK-over", "SENTETIK-over");
        foreach (var refused in new[] { request with { PermittedLineExcess = 0.999m }, request with { Overdelivery = null }, request with { Overdelivery = null, PermittedLineExcess = 0m } })
        {
            var refusal = await Assert.ThrowsAsync<PurchaseAcceptanceParticipantException>(() => StageAndCommitAsync(run, CompanyA, refused, envelope));
            Assert.Equal((409, PurchaseAcceptanceParticipantCodes.QuantityExceedsRemaining), (refusal.StatusCode, refusal.Code));
        }

        var first = await StageAndCommitAsync(run, CompanyA, request, envelope);
        Assert.Equal((false, "0"), (first.IsReplay, first.RemainingQuantity));
        Assert.Equal(PurchaseReceiptOverdeliveryV1.Of(judgement), first.Overdelivery);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseAcceptanceShares WHERE AcceptanceId=@id AND DeliverySliceId=@slice "
            + "AND DeliveryScheduleVersion=@version AND OverdeliveryOutcome=4 AND OverdeliveryExpectedQuantity=4 AND LineExcessQuantity=1 AND OverdeliveryPolicyVersion=4",
            ("@id", request.AcceptanceId), ("@slice", slice.SliceId), ("@version", link.ScheduleVersion)));

        // The rebuild replays the stored facts and arrives at the stored line.
        PurchaseOrder rebuilt = await LoadAsync();
        PurchaseOrderLine line = rebuilt.Lines.Single();
        Assert.Equal((11m, 1m, 0m), (line.AcceptedQuantity.Value, line.AcceptedExcessQuantity.Value, line.RemainingQuantity.Value));
        Assert.Equal(11m, rebuilt.GoodsReceiptScheduleOf(lineId).ReceivedBySlice[slice.SliceId].Value);

        // A replay sends no judgement and is answered with the stored one; another slice under the same key is another request.
        var replay = await StageAndCommitAsync(run, CompanyA, request with { Overdelivery = null, PermittedLineExcess = 0m }, envelope);
        Assert.True(replay.IsReplay);
        Assert.Equal(first.Overdelivery, replay.Overdelivery);
        var unlinked = await Assert.ThrowsAsync<PurchaseAcceptanceParticipantException>(() =>
            StageAndCommitAsync(run, CompanyA, request with { SliceLink = null, Overdelivery = null, PermittedLineExcess = 0m }, envelope));
        Assert.Equal(PurchaseAcceptanceParticipantCodes.IdempotencyConflict, unlinked.Code);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseAcceptanceShares WHERE OrderId=@id", ("@id", orderId)));

        // The database holds the line: the shares never pass ordered + accepted excess, and no excess is kept without a use.
        foreach (var change in new[] { "AcceptedExcess = 0", "AcceptedExcess = 2", "Accepted = 12" })
        {
            var broken = await Assert.ThrowsAsync<SqlException>(() =>
                run.ExecuteAsync($"UPDATE purchasing.PurchaseOrderLines SET {change} WHERE LineId = @id", ("@id", lineId)));
            Assert.Equal(547, broken.Number);
        }

        Assert.Equal(52626, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseAcceptanceShares WHERE OverdeliveryOutcome IS NOT NULL"));

        async Task<PurchaseOrder> LoadAsync()
        {
            await using StoreScope scope = run.Store(CompanyA);
            return (await scope.Store.FindOrderAsync(orderId))!.Order;
        }
    }

    [SqlServerFact]
    public async Task A_bulk_receipts_two_decisions_are_stored_separately_and_the_checks_refuse_a_posting_with_one_of_them_missing()
    {
        await using Run run = await Run.StartAsync();
        var (orderId, lineId, _) = await ApprovedAcceptanceOrderAsync(run, 10m);
        PurchaseGoodsReceiptBatchDraft Draft() => new(Guid.NewGuid(), orderId, lineId, AcceptanceProduct, "product-v1", AcceptanceUnit, Guid.NewGuid(), T0,
            PurchaseGoodsReceiptBatchStatus.PendingApproval, 10m, 13m, GoodsReceiptKgVarianceOutcome.OutsideTolerance, 1m, false,
            [new(1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), $"SENTETIK-{Guid.NewGuid():N}", GoodsReceiptLabelCodeSource.Entered, null, null, 13m, null, null)])
        {
            Overdelivery = new(GoodsReceiptOverdeliveryOutcome.ApprovalRequired, 10m, 3m, 3m, null, SyntheticThresholds),
        };

        foreach (var overdeliveryFirst in new[] { true, false })
        {
            var draft = Draft();
            var id = draft.BatchId;
            await using (var seed = BatchRejectScopeFor(run, CompanyA, attachAuditInterceptor: true))
                await seed.Store.SaveNewAsync(draft, run.Envelope($"two-{id:N}"), Hash($"two-{id:N}"), PurchaseGoodsReceiptBatchCommandsV1.SubmitV1);

            // Posted with no decision, or with the variance decision alone, is refused by the database itself.
            foreach (var decided in new[] { "", ", DecidedBy = N'SENTETIK-x', DecidedAtUtc = SYSUTCDATETIME()" })
                Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
                    $"UPDATE purchasing.PurchaseGoodsReceiptBatches SET Status = 2{decided} WHERE BatchId = @id", ("@id", id)))).Number);

            await DecideAsync(draft, 1, overdeliveryFirst);
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseGoodsReceiptBatches WHERE BatchId=@id AND Status=1 AND Version=2 "
                + (overdeliveryFirst ? "AND DecidedBy IS NULL AND OverdeliveryDecidedBy IS NOT NULL" : "AND DecidedBy IS NOT NULL AND OverdeliveryDecidedBy IS NULL"), ("@id", id)));
            var posted = await DecideAsync(draft, 2, !overdeliveryFirst);
            Assert.Equal((PurchaseGoodsReceiptBatchStatus.Posted, 3L, OrderApprover, OrderApprover),
                (posted.Batch.Status, posted.Version, posted.DecidedBy, posted.OverdeliveryDecidedBy));
            Assert.Equal((3L, 3, 3, 0), await BatchRejectCountsAsync(run, id));
            // Every audit row of the receipt names the threshold version it was judged with.
            Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType=N'Purchasing.GoodsReceiptBatch' AND EntityId=@id "
                + "AND JSON_VALUE(AfterJson, '$.overdelivery.policyVersion') = '4'", ("@id", id.ToString("D"))));
        }

        var rejected = Draft();
        await using (var seed = BatchRejectScopeFor(run, CompanyA, attachAuditInterceptor: true))
            await seed.Store.SaveNewAsync(rejected, run.Envelope("two-reject"), Hash("two-reject"), PurchaseGoodsReceiptBatchCommandsV1.SubmitV1);
        await using (var scope = BatchRejectScopeFor(run, CompanyA, attachAuditInterceptor: true))
        {
            var decision = new PurchaseGoodsReceiptBatch(rejected.BatchId, PurchaseGoodsReceiptBatchStatus.PendingApproval, 1, run.Actor, true, true);
            decision.Reject(1, OrderApprover, "SENTETIK fazla", PurchaseGoodsReceiptBatchDecisionKind.Overdelivery);
            var closed = await scope.Store.SaveDecisionAsync(orderId, decision, 1, run.Envelope("two-reject-1", actor: OrderApprover), Hash("two-reject-1"),
                PurchaseGoodsReceiptBatchCommandsV1.RejectOverdeliveryV1);
            Assert.Equal((PurchaseGoodsReceiptBatchStatus.Rejected, "SENTETIK fazla", (string?)null), (closed.Batch.Status, closed.OverdeliveryDecisionReason, closed.DecidedBy));
        }

        // The refused labels' codes are free again.
        Assert.Equal((2L, 2, 2, 1), await BatchRejectCountsAsync(run, rejected.BatchId));

        async Task<StoredPurchaseGoodsReceiptBatch> DecideAsync(PurchaseGoodsReceiptBatchDraft draft, long version, bool overdelivery)
        {
            await using var scope = BatchRejectScopeFor(run, CompanyA, attachAuditInterceptor: true);
            var stored = (await scope.Store.FindAsync(orderId, draft.BatchId))!;
            Assert.Equal(draft.Overdelivery, stored.Batch.Overdelivery);
            var decision = new PurchaseGoodsReceiptBatch(draft.BatchId, stored.Batch.Status, stored.Version, stored.PreparedBy,
                stored.VarianceApprovalPending, stored.OverdeliveryApprovalPending);
            decision.Approve(version, OrderApprover, overdelivery ? PurchaseGoodsReceiptBatchDecisionKind.Overdelivery : PurchaseGoodsReceiptBatchDecisionKind.Variance);
            var key = $"two-{draft.BatchId:N}-{version}";
            await scope.Store.SaveDecisionAsync(orderId, decision, version, run.Envelope(key, actor: OrderApprover), Hash(key),
                overdelivery ? PurchaseGoodsReceiptBatchCommandsV1.ApproveOverdeliveryV1 : PurchaseGoodsReceiptBatchCommandsV1.ApproveV1);
            await using var fresh = BatchRejectScopeFor(run, CompanyA);
            return (await fresh.Store.FindAsync(orderId, draft.BatchId))!;
        }
    }
}
