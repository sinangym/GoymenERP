using System.Globalization;
using System.Data.Common;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Data.SqlClient;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Diagnostics;
namespace GoymenERP.Api.IntegrationTests;
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_base_transfer_preserves_same_ledger_quantities_partial_transit_document_proof_and_original_replay()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2");
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, BaseReceiptTime,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]);
        var planMetadata = Metadata(run); var dispatch = BaseTransferDispatch(); var dispatchMetadata = Metadata(run);
        await using (var stock = run.Store(CompanyA))
        {
            var saved = await stock.Store.PlanBaseAsync(plan, planMetadata, Authorized); Assert.Equal("Planned", saved.Transfer.Status);
            Assert.True((await stock.Store.PlanBaseAsync(plan, planMetadata, Authorized)).IsReplay);
            var shipped = await stock.Store.DispatchBaseAsync(plan.TransferId, dispatch,
                EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, dispatchMetadata, Authorized);
            Assert.Equal("3", Assert.Single(shipped.Transfer.Lines).RemainingTransitQuantity);
            Assert.True((await stock.Store.DispatchBaseAsync(plan.TransferId, dispatch,
                EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, dispatchMetadata, Authorized)).IsReplay);
            Assert.Equal(503, (await Assert.ThrowsAsync<InventoryTransferException>(() => stock.Transfers.ReadAsync(plan.TransferId))).Status);
            var reference = (await stock.Store.ReadPhysicalReferenceAsync(plan.TransferId))!;
            Assert.Equal("BaseUnit", reference.QuantityKind); Assert.Equal("InTransit", reference.Status);
            Assert.Equal(new[] { plan.Lines[0].LineId }, reference.OrderedLineIds);
        }
        Assert.Equal(0m, await run.ScalarAsync<decimal>("SELECT COALESCE(SUM(BaseQuantity),0) FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
        var first = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", BaseReceiptTime.AddHours(2));
        var firstMetadata = Metadata(run);
        await using (var stock = run.Store(CompanyA))
        {
            var accepted = await stock.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, first, firstMetadata, Authorized);
            Assert.Equal("PartiallyAccepted", accepted.Transfer.Status);
            Assert.Equal(("1", "2"), (accepted.Transfer.Lines[0].AcceptedQuantity, accepted.Transfer.Lines[0].RemainingTransitQuantity));
        }
        Assert.Equal(1m, await run.ScalarAsync<decimal>("SELECT COALESCE(SUM(BaseQuantity),0) FROM inventory.Balances WHERE LabelId=@id AND LocationId=@location", ("@id", receipt.Request.LabelId), ("@location", plan.DestinationLocationId)));
        var last = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "2", BaseReceiptTime.AddHours(3));
        await using (var stock = run.Store(CompanyA))
        {
            var accepted = await stock.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, last, Metadata(run), Authorized);
            Assert.Equal("Accepted", accepted.Transfer.Status); Assert.Equal("0", accepted.Transfer.Lines[0].RemainingTransitQuantity);
            var replay = await stock.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, first, firstMetadata, Authorized);
            Assert.True(replay.IsReplay); Assert.Equal("3", replay.Transfer.Version); Assert.Equal("2", replay.Transfer.Lines[0].RemainingTransitQuantity);
        }
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT COALESCE(SUM(BaseQuantity),0) FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferAcceptances WHERE TransferId=@id AND QuantityKind=2 AND AcceptedBaseQuantity IS NOT NULL", ("@id", plan.TransferId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferBuckets WHERE TransferId=@id AND (QuantityKg IS NOT NULL OR PieceCount IS NOT NULL)", ("@id", plan.TransferId)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(DISTINCT SourceLineId) FROM inventory.Movements WHERE SourceId=@id AND Kind=9", ("@id", plan.TransferId)));
        Assert.Equal(52380, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ExecuteAsync(InventoryTransferPhysicalMigrationGuardV2.CommandText))).Number);
        await using var foreign = run.Store(CompanyB); Assert.Null(await foreign.Store.ReadBaseAsync(plan.TransferId));
    }
    [SqlServerFact]
    public async Task Native_base_transfer_acceptance_refuses_draft_or_changed_owner_proof_and_rolls_back_after_physical_staging()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2-ROLLBACK");
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, BaseReceiptTime,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]);
        var dispatch = BaseTransferDispatch();
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
            await stock.Store.DispatchBaseAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        }
        var accept = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", BaseReceiptTime.AddHours(2));
        await using (var stock = run.Store(CompanyA))
        {
            var error = await Assert.ThrowsAsync<InventoryTransferException>(() => stock.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId,
                accept with { ReceivedQuantity = "2" }, Metadata(run), Authorized));
            Assert.Equal(InventoryTransferReceiptDocumentV1.BindingConflict, error.Code);
        }
        await using (var stock = run.Store(CompanyA, new RejectBaseTransferAcceptanceCommand()))
            await Assert.ThrowsAsync<IOException>(() => stock.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, accept, Metadata(run), Authorized));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferAcceptances WHERE TransferId=@id", ("@id", plan.TransferId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceId=@id AND Kind=9", ("@id", plan.TransferId)));
        Assert.Equal(2L, await run.ScalarAsync<long>("SELECT Version FROM inventory.Transfers WHERE Id=@id", ("@id", plan.TransferId)));
    }
    [SqlServerFact]
    public async Task Native_base_dispatch_terminal_refusal_is_a_durable_actor_bound_receipt_without_stock_effect()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2-REFUSAL");
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, BaseReceiptTime,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]);
        var dispatch = BaseTransferDispatch(); var metadata = Metadata(run);
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
            Assert.Null(await stock.Store.RecordBaseDispatchRefusalAsync(plan.TransferId, dispatch,
                new InventoryTransferException(409, InventoryTransferCodesV1.OutgoingDocumentCancelled), metadata, Authorized));
        }
        await using (var stock = run.Store(CompanyA))
        {
            var refusal = await Assert.ThrowsAsync<InventoryTransferException>(() => stock.Store.DispatchBaseAsync(plan.TransferId, dispatch,
                EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, metadata, Authorized));
            Assert.Equal(InventoryTransferCodesV1.OutgoingDocumentCancelled, refusal.Code); Assert.True(refusal.IsReplay);
            var changed = await Assert.ThrowsAsync<InventoryTransferException>(() => stock.Store.ReplayBaseDispatchAsync(plan.TransferId,
                dispatch with { ExpectedOutgoingDocumentVersion = "2" }, metadata, Authorized));
            Assert.Equal(InventoryTransferCodesV1.IdempotencyConflict, changed.Code);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => stock.Store.RecordBaseDispatchRefusalAsync(plan.TransferId, dispatch,
                new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable), Metadata(run), Authorized));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands WHERE TargetId=@id AND CommandName='inventory.transfer.dispatch.v2'", ("@id", plan.TransferId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferDispatches WHERE TransferId=@id", ("@id", plan.TransferId)));
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT COALESCE(SUM(BaseQuantity),0) FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
    }
    [SqlServerFact]
    public async Task Native_base_dispatch_cancel_restores_exact_source_and_replays_without_a_second_physical_effect()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2-CANCEL");
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, BaseReceiptTime,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]);
        var dispatch = BaseTransferDispatch(); var cancel = new CancelInventoryTransferDispatchV1("2", BaseReceiptTime.AddHours(2), "SENTETIK fiziksel çıkış gerçekleşmedi");
        var metadata = Metadata(run);
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
            await stock.Store.DispatchBaseAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
            var cancelled = await stock.Store.CancelBaseDispatchAsync(plan.TransferId, cancel, null, null, metadata, Authorized);
            Assert.Equal("DispatchCancelled", cancelled.Transfer.Status); Assert.Equal("0", cancelled.Transfer.Lines[0].RemainingTransitQuantity);
        }
        await using (var stock = run.Store(CompanyA))
        {
            var replay = await stock.Store.CancelBaseDispatchAsync(plan.TransferId, cancel, null, null, metadata, Authorized);
            Assert.True(replay.IsReplay); Assert.Equal("3", replay.Transfer.Version);
            Assert.Equal("DispatchCancelled", (await stock.Store.ReadBaseAsync(plan.TransferId))!.Status);
        }
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT COALESCE(SUM(BaseQuantity),0) FROM inventory.Balances WHERE LabelId=@id AND LocationId=@location", ("@id", receipt.Request.LabelId), ("@location", plan.SourceLocationId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferDispatchCancellations WHERE TransferId=@id", ("@id", plan.TransferId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.MovementLines WHERE LabelId=@id AND QuantityKg IS NOT NULL", ("@id", receipt.Request.LabelId)));
    }
    [SqlServerFact]
    public async Task Native_base_cancel_commit_and_dispose_authority_loss_withholds_success_and_retains_one_cancellation_and_original_replay()
    {
        foreach (var phase in new[] { "commit", "dispose" })
        {
            await using var run = await Run.StartAsync();
            var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2-CANCEL-RELEASE-" + phase);
            var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
                await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, BaseReceiptTime,
                [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]);
            var dispatch = BaseTransferDispatch();
            await using (var seed = run.Store(CompanyA))
            {
                await seed.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
                await seed.Store.DispatchBaseAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId),
                    InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
            }
            var cancel = new CancelInventoryTransferDispatchV1("2", BaseReceiptTime.AddHours(2), "SENTETIK fiziksel çıkış gerçekleşmedi");
            var metadata = Metadata(run);
            var probe = new BaseCancelFinalReleaseProbe(phase) { Armed = true };
            await using var stock = run.Store(CompanyA, probe);
            Task Fence(CancellationToken _)
            {
                if (probe.Lost)
                {
                    Assert.Null(stock.DbContext.Database.CurrentTransaction);
                    throw new InventoryTransferException(403, InventoryTransferCodesV1.Forbidden);
                }
                return Task.CompletedTask;
            }
            var denied = await Assert.ThrowsAsync<InventoryTransferException>(() =>
                stock.Store.CancelBaseDispatchAsync(plan.TransferId, cancel, null, null, metadata, Fence));
            Assert.Equal((403, InventoryTransferCodesV1.Forbidden), (denied.Status, denied.Code));
            Assert.True(probe.Lost); Assert.Null(stock.DbContext.Database.CurrentTransaction);
            Assert.Equal("DispatchCancelled", (await stock.Store.ReadBaseAsync(plan.TransferId))!.Status);
            probe.Lost = false;
            var replayDenied = await Assert.ThrowsAsync<InventoryTransferException>(() =>
                stock.Store.CancelBaseDispatchAsync(plan.TransferId, cancel, null, null, metadata, Fence));
            Assert.Equal(403, replayDenied.Status);
            probe.Armed = false; probe.Lost = false;
            var replay = await stock.Store.CancelBaseDispatchAsync(plan.TransferId, cancel, null, null,
                metadata with { CorrelationId = "SENTETIK-later-correlation" }, Fence);
            Assert.True(replay.IsReplay); Assert.Equal(metadata.CorrelationId, replay.OriginalCorrelationId);
            Assert.Equal(("DispatchCancelled", "3"), (replay.Transfer.Status, replay.Transfer.Version));
            Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT COALESCE(SUM(BaseQuantity),0) FROM inventory.Balances WHERE LabelId=@id AND LocationId=@location",
                ("@id", receipt.Request.LabelId), ("@location", plan.SourceLocationId)));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferDispatchCancellations WHERE TransferId=@id", ("@id", plan.TransferId)));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands WHERE TargetId=@id AND CommandName=N'inventory.transfer.cancel-dispatch.v2'", ("@id", plan.TransferId)));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=@id AND EventType=N'inventory.transfer.cancel-dispatch.v2'", ("@id", plan.TransferId.ToString("D"))));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id IN (SELECT MovementId FROM inventory.TransferDispatchCancellations WHERE TransferId=@id)", ("@id", plan.TransferId)));
        }
    }

    // Actual SQL commit/disposal; current owner-authority loss is controlled by the native callback.
    private sealed class BaseCancelFinalReleaseProbe(string phase) : DbTransactionInterceptor
    {
        public bool Armed, Lost;
        public void Disposed() { if (Armed && phase == "dispose") Lost = true; }
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (Armed && phase == "commit") Lost = true;
            return Task.CompletedTask;
        }
    }

    [SqlServerFact]
    public async Task Base_partial_reverse_receipts_use_new_rooted_physical_labels_and_preserve_exact_known_cost_until_full_return()
    {
        await using var run = await Run.StartAsync();
        var downgradeGuard = Assert.IsType<SqlOperation>(new BaseUnitTransferPhysicalLabelSplits().DownOperations[0]).Sql;
        await run.ExecuteAsync(downgradeGuard);
        var receipt = await NativeBaseReceiptAsync(run, "BASE-ROOTED-RETURN", 3m, "HEAT-ROOT", "COIL-ROOT");
        await ApplyInvoiceCostCore(run, BaseReceiptCostEvent(receipt.Request, receipt.Result, 36m), new FirstCostPrerequisites());
        var labelVersion = BaseTransferTextForTest(await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId)));
        var plan = await DispatchBaseFixtureAsync(run, receipt.Request, receipt.Result, "3", labelVersion);
        var accepted = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "3", BaseReceiptTime.AddHours(2));
        InventoryTransferViewV2 original;
        await using (var owner = run.Store(CompanyA))
            original = (await owner.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, accepted, Metadata(run), Authorized)).Transfer;
        var physicalChildren = new List<Guid>();
        var cycle = 0;
        foreach (var quantity in new[] { "1", "2" })
        {
            var currentRootVersion = BaseTransferTextForTest(await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId)));
            var reverse = new ReverseInventoryTransferV2(Guid.NewGuid(), original.Version, BaseReceiptTime.AddHours(3 + cycle * 3), "SENTETIK gerçek pay geri gönderiliyor",
                [new(Guid.NewGuid(), plan.Lines[0].LineId, 1, currentRootVersion, quantity)]);
            await using (var owner = run.Store(CompanyA))
                await owner.Store.ReverseBaseAsync(plan.TransferId, reverse, Metadata(run), Authorized);
            var outgoing = BaseTransferDispatch() with { DispatchedAtUtc = BaseReceiptTime.AddHours(4 + cycle * 3) };
            var metadata = Metadata(run);
            InventoryTransferResultV2 dispatched;
            await using (var owner = run.Store(CompanyA))
            {
                dispatched = await owner.Store.DispatchBaseAsync(reverse.ReverseTransferId, outgoing,
                    EffectiveOutgoing(reverse.ReverseTransferId, outgoing, reverse.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, metadata, Authorized);
                Assert.True((await owner.Store.DispatchBaseAsync(reverse.ReverseTransferId, outgoing,
                    EffectiveOutgoing(reverse.ReverseTransferId, outgoing, reverse.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, metadata, Authorized)).IsReplay);
            }
            var child = dispatched.Transfer.Lines.Single().LabelId;
            Assert.NotEqual(receipt.Request.LabelId, child); physicalChildren.Add(child);
            var downRefusal = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(downgradeGuard));
            Assert.Equal(52381, downRefusal.Number);
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferDispatchLines WHERE TransferId=@id AND PhysicalLabelId=@label AND SplitTransformationId IS NOT NULL", ("@id", reverse.ReverseTransferId), ("@label", child)));
            var incoming = await BaseIncomingDocumentAsync(run, reverse.ReverseTransferId, reverse.Lines[0].LineId, quantity, BaseReceiptTime.AddHours(5 + cycle * 3));
            var receiptMetadata = Metadata(run);
            await using (var owner = run.Store(CompanyA))
            {
                var returned = await owner.Store.AcceptBaseAsync(reverse.ReverseTransferId, reverse.Lines[0].LineId, incoming, receiptMetadata, Authorized);
                Assert.Equal("Accepted", returned.Transfer.Status); Assert.Equal(child, returned.Transfer.Lines.Single().LabelId);
                Assert.True((await owner.Store.AcceptBaseAsync(reverse.ReverseTransferId, reverse.Lines[0].LineId, incoming, receiptMetadata, Authorized)).IsReplay);
            }
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferReversalLines WHERE TransferId=@id AND OriginalTransferId=@original AND AcceptanceSequence=1", ("@id", reverse.ReverseTransferId), ("@original", plan.TransferId)));
            cycle++;
        }
        Assert.Equal(2, physicalChildren.Distinct().Count());
        Assert.Equal(3m, await BaseRootPhysicalQuantityAsync(run, receipt.Request.LabelId, plan.SourceLocationId));
        Assert.Equal(0m, await BaseRootPhysicalQuantityAsync(run, receipt.Request.LabelId, plan.DestinationLocationId));
        await AssertBaseTransferPoolAsync(run, plan.SourceLocationId, 3m, 12m);
        await AssertBaseTransferPoolAsync(run, plan.DestinationLocationId, 0m, 12m);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM (SELECT LabelId FROM inventory.Balances WHERE BaseQuantity>0 GROUP BY LabelId HAVING COUNT(DISTINCT LocationId)>1) positions"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Labels WHERE Id IN (SELECT CONVERT(uniqueidentifier,value) FROM OPENJSON(@ids)) AND HeatNumber=N'HEAT-ROOT' AND CoilNumber=N'COIL-ROOT'", ("@ids", JsonSerializer.Serialize(physicalChildren))));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.LabelTransformations WHERE Kind=1"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.LabelTransformationInputs WHERE QuantityKg IS NOT NULL AND QuantityKind=2"));
        var excess = new ReverseInventoryTransferV2(Guid.NewGuid(), original.Version, BaseReceiptTime.AddHours(9), "SENTETIK aşan pay",
            [new(Guid.NewGuid(), plan.Lines[0].LineId, 1, labelVersion, "1")]);
        await using var last = run.Store(CompanyA);
        Assert.Equal(InventoryTransferReverseCodesV1.LineAlreadyReversed,
            (await Assert.ThrowsAsync<InventoryTransferException>(() => last.Store.ReverseBaseAsync(plan.TransferId, excess, Metadata(run), Authorized))).Code);
    }

    [SqlServerFact]
    public async Task Base_cancelled_partial_reverse_merges_only_its_same_root_children_for_full_return_and_keeps_original_cancel_replay()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "BASE-CANCELLED-ROOT");
        var plan = await DispatchBaseFixtureAsync(run, receipt.Request, receipt.Result, "3");
        var incoming = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "3", BaseReceiptTime.AddHours(2));
        InventoryTransferViewV2 original;
        await using (var owner = run.Store(CompanyA))
            original = (await owner.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, incoming, Metadata(run), Authorized)).Transfer;
        var reverse = new ReverseInventoryTransferV2(Guid.NewGuid(), original.Version, BaseReceiptTime.AddHours(3), "SENTETIK kısmi ters sevk",
            [new(Guid.NewGuid(), plan.Lines[0].LineId, 1, original.Lines[0].Acceptances!.Single().LabelVersionAfterAcceptance, "1")]);
        var outgoing = BaseTransferDispatch() with { DispatchedAtUtc = BaseReceiptTime.AddHours(4) };
        var cancel = new CancelInventoryTransferDispatchV1("2", BaseReceiptTime.AddHours(5), "SENTETIK çıkış olmadı"); var cancelMetadata = Metadata(run);
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Store.ReverseBaseAsync(plan.TransferId, reverse, Metadata(run), Authorized);
            await owner.Store.DispatchBaseAsync(reverse.ReverseTransferId, outgoing, EffectiveOutgoing(reverse.ReverseTransferId, outgoing, reverse.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
            await owner.Store.CancelBaseDispatchAsync(reverse.ReverseTransferId, cancel, null, null, cancelMetadata, Authorized);
        }
        Assert.Equal(3m, await BaseRootPhysicalQuantityAsync(run, receipt.Request.LabelId, plan.DestinationLocationId));
        var rootVersion = BaseTransferTextForTest(await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId)));
        var whole = reverse with { ReverseTransferId = Guid.NewGuid(), PlannedAtUtc = BaseReceiptTime.AddHours(6), Lines = [reverse.Lines[0] with { LineId = Guid.NewGuid(), PlannedQuantity = "3", ExpectedLabelVersion = rootVersion }] };
        var wholeDispatch = outgoing with { DispatchedAtUtc = BaseReceiptTime.AddHours(7) };
        await using (var owner = run.Store(CompanyA)) await owner.Store.ReverseBaseAsync(plan.TransferId, whole, Metadata(run), Authorized);
        await using (var race = run.Store(CompanyA, new RejectBaseTransferLabelCas()))
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => race.Store.DispatchBaseAsync(whole.ReverseTransferId, wholeDispatch,
                EffectiveOutgoing(whole.ReverseTransferId, wholeDispatch, whole.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized));
        Assert.Equal(3m, await BaseRootPhysicalQuantityAsync(run, receipt.Request.LabelId, plan.DestinationLocationId));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.LabelTransformations WHERE Kind=2"));
        await using (var owner = run.Store(CompanyA))
            await owner.Store.DispatchBaseAsync(whole.ReverseTransferId, wholeDispatch, EffectiveOutgoing(whole.ReverseTransferId, wholeDispatch, whole.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        var wholeReceipt = await BaseIncomingDocumentAsync(run, whole.ReverseTransferId, whole.Lines[0].LineId, "3", BaseReceiptTime.AddHours(8));
        await using (var owner = run.Store(CompanyA))
        {
            Assert.Equal("Accepted", (await owner.Store.AcceptBaseAsync(whole.ReverseTransferId, whole.Lines[0].LineId, wholeReceipt, Metadata(run), Authorized)).Transfer.Status);
            var replay = await owner.Store.CancelBaseDispatchAsync(reverse.ReverseTransferId, cancel, null, null,
                cancelMetadata with { CorrelationId = "SENTETIK-later" }, Authorized);
            Assert.True(replay.IsReplay); Assert.Equal(cancelMetadata.CorrelationId, replay.OriginalCorrelationId);
        }
        Assert.Equal(3m, await BaseRootPhysicalQuantityAsync(run, receipt.Request.LabelId, plan.SourceLocationId));
        Assert.Equal(0m, await BaseRootPhysicalQuantityAsync(run, receipt.Request.LabelId, plan.DestinationLocationId));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.LabelTransformations WHERE Kind=1"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.LabelTransformations WHERE Kind=2"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.MovementLines WHERE QuantityKind=2 AND QuantityKg IS NOT NULL"));
    }

    private static string BaseTransferTextForTest(long value) => value.ToString(CultureInfo.InvariantCulture);

    [SqlServerFact]
    public async Task Native_base_partial_receipt_blocks_whole_cancel_and_closed_window_receipt_survives_reload()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2-CANCEL-CLOSED");
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, BaseReceiptTime,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]);
        var dispatch = BaseTransferDispatch();
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
            await stock.Store.DispatchBaseAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        }
        var accept = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", BaseReceiptTime.AddHours(2));
        var cancel = new CancelInventoryTransferDispatchV1("3", BaseReceiptTime.AddHours(3), "SENTETIK geri alma"); var metadata = Metadata(run);
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, accept, Metadata(run), Authorized);
            var error = await Assert.ThrowsAsync<InventoryTransferException>(() => stock.Store.CancelBaseDispatchAsync(plan.TransferId, cancel, null, null, Metadata(run), Authorized));
            Assert.Equal(InventoryTransferCodesV1.TransferStateConflict, error.Code);
            var basis = InventoryTransferCancelClosureBasis.DispatchRecorded;
            Assert.Null(await stock.Store.RecordBaseCancelClosureAsync(plan.TransferId, cancel, basis, BaseReceiptTime.AddHours(3), metadata, Authorized));
        }
        await using (var stock = run.Store(CompanyA))
        {
            var refusal = await Assert.ThrowsAsync<InventoryTransferException>(() => stock.Store.ReplayBaseCancelDispatchAsync(plan.TransferId, cancel, metadata, Authorized));
            Assert.Equal(InventoryTransferCodesV1.CancelWindowClosed, refusal.Code); Assert.True(refusal.IsReplay);
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferDispatchCancellations WHERE TransferId=@id", ("@id", plan.TransferId)));
        Assert.Equal(1m, await run.ScalarAsync<decimal>("SELECT COALESCE(SUM(BaseQuantity),0) FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
    }
    [SqlServerFact]
    public async Task Native_base_partial_receipt_uses_declared_real_bucket_sequence_with_no_proportional_split()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2-BUCKETS");
        string labelVersion;
        await using (var stock = run.Store(CompanyA))
        {
            var label = (await stock.Labels.FindLabelAsync(receipt.Request.LabelId))!;
            var position = new StockPosition(CompanyA, new(StockPartyKind.Company, CompanyA), new(StockPartyKind.Company, CompanyA), receipt.Request.LocationId, label, BlockState.Free);
            await stock.Movements.RecordMovementAsync(new(Guid.NewGuid(), CompanyA, StockMovementKind.Block, BaseReceiptTime.AddMinutes(10), new("synthetic.transfer.block", Guid.NewGuid()),
                [StockMovementLine.InBaseUnit(position, StockDirection.Out, label.BaseUnitBinding!, 1m),
                 StockMovementLine.InBaseUnit(position.WithBlock(BlockState.Blocked), StockDirection.In, label.BaseUnitBinding!, 1m)], CostResult.NotCalculated), Metadata(run));
            labelVersion = (await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId))).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, BaseReceiptTime.AddMinutes(20),
            [new(Guid.NewGuid(), receipt.Request.LabelId, labelVersion, "3")]); var dispatch = BaseTransferDispatch(); int blockedSequence;
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
            var result = await stock.Store.DispatchBaseAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
            blockedSequence = result.Transfer.Lines[0].Buckets!.Single(x => x.Block == "Blocked").Sequence;
        }
        var accept = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", BaseReceiptTime.AddHours(2), [new(blockedSequence, "1")]);
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, accept, Metadata(run), Authorized);
        }
        await using (var stock = run.Store(CompanyA))
        {
            var read = (await stock.Store.ReadBaseAsync(plan.TransferId))!; var buckets = read.Lines[0].Buckets!;
            Assert.Equal(("2", "0", "2"), (buckets.Single(x => x.Block == "Free").DispatchedQuantity, buckets.Single(x => x.Block == "Free").AcceptedQuantity, buckets.Single(x => x.Block == "Free").RemainingTransitQuantity));
            Assert.Equal(("1", "1", "0"), (buckets.Single(x => x.Block == "Blocked").DispatchedQuantity, buckets.Single(x => x.Block == "Blocked").AcceptedQuantity, buckets.Single(x => x.Block == "Blocked").RemainingTransitQuantity));
        }
        Assert.Equal(1m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id AND LocationId=@location AND Block=2", ("@id", receipt.Request.LabelId), ("@location", plan.DestinationLocationId)));
        await Assert.ThrowsAsync<InventoryTransferException>(() => BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", BaseReceiptTime.AddHours(3), [new(blockedSequence, "1")]));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferAcceptances WHERE TransferId=@id AND AcceptedBucketsJson IS NOT NULL", ("@id", plan.TransferId)));
    }
    [SqlServerFact]
    public async Task Native_base_reverse_plans_inert_return_linked_to_actual_acceptance_then_dispatches_through_same_ledger()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2-REVERSE");
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, BaseReceiptTime,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]); var dispatch = BaseTransferDispatch();
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
            await stock.Store.DispatchBaseAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        }
        var accepted = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "3", BaseReceiptTime.AddHours(2));
        InventoryTransferViewV2 original;
        await using (var stock = run.Store(CompanyA)) original = (await stock.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, accepted, Metadata(run), Authorized)).Transfer;
        var source = original.Lines[0].Acceptances![0];
        var reverse = new ReverseInventoryTransferV2(Guid.NewGuid(), original.Version, BaseReceiptTime.AddHours(3), "SENTETIK kabul edilmiş mal geri gönderiliyor",
            [new(Guid.NewGuid(), plan.Lines[0].LineId, source.Sequence, source.LabelVersionAfterAcceptance, "3")]); var metadata = Metadata(run);
        await using (var stock = run.Store(CompanyA))
        {
            var nonexistent = reverse with { Lines = [reverse.Lines[0] with { OriginalAcceptanceSequence = 999 }] };
            Assert.Equal(InventoryTransferReverseCodesV1.LineNotAccepted,
                (await Assert.ThrowsAsync<InventoryTransferException>(() => stock.Store.ReverseBaseAsync(plan.TransferId, nonexistent, Metadata(run), Authorized))).Code);
            var excess = reverse with { Lines = [reverse.Lines[0] with { PlannedQuantity = "4" }] };
            Assert.Equal(InventoryTransferCodesV1.SourcePositionConflict,
                (await Assert.ThrowsAsync<InventoryTransferException>(() => stock.Store.ReverseBaseAsync(plan.TransferId, excess, Metadata(run), Authorized))).Code);
        }
        await using (var stock = run.Store(CompanyA, new RejectBaseTransferReverseCommand()))
            await Assert.ThrowsAsync<IOException>(() => stock.Store.ReverseBaseAsync(plan.TransferId, reverse, metadata, Authorized));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Transfers WHERE Id=@id", ("@id", reverse.ReverseTransferId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands WHERE TargetId=@id", ("@id", reverse.ReverseTransferId)));
        await using (var stock = run.Store(CompanyA))
        {
            var saved = await stock.Store.ReverseBaseAsync(plan.TransferId, reverse, metadata, Authorized);
            Assert.Equal("Planned", saved.Transfer.Status); Assert.Equal(plan.SourceLocationId, saved.Transfer.DestinationLocationId);
            Assert.Equal(source.ReceiptDocumentLineId, saved.Reversal.Lines[0].ReceiptDocumentLineId);
        }
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id AND LocationId=@location", ("@id", receipt.Request.LabelId), ("@location", plan.DestinationLocationId)));
        await using (var stock = run.Store(CompanyA))
        {
            Assert.True((await stock.Store.ReverseBaseAsync(plan.TransferId, reverse, metadata, Authorized)).IsReplay);
            var changed = await Assert.ThrowsAsync<InventoryTransferException>(() => stock.Store.ReplayBaseReverseAsync(plan.TransferId,
                reverse with { Reason = "SENTETIK değişmiş gövde" }, metadata, Authorized));
            Assert.Equal(InventoryTransferCodesV1.IdempotencyConflict, changed.Code);
            var back = dispatch with { DispatchedAtUtc = BaseReceiptTime.AddHours(4) };
            await stock.Store.DispatchBaseAsync(reverse.ReverseTransferId, back,
                EffectiveOutgoing(reverse.ReverseTransferId, back, reverse.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        }
        var backAccepted = await BaseIncomingDocumentAsync(run, reverse.ReverseTransferId, reverse.Lines[0].LineId, "3", BaseReceiptTime.AddHours(5));
        await using (var stock = run.Store(CompanyA))
            Assert.Equal("Accepted", (await stock.Store.AcceptBaseAsync(reverse.ReverseTransferId, reverse.Lines[0].LineId, backAccepted, Metadata(run), Authorized)).Transfer.Status);
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id AND LocationId=@location", ("@id", receipt.Request.LabelId), ("@location", plan.SourceLocationId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferReversalLines WHERE TransferId=@id AND AcceptanceSequence=1", ("@id", reverse.ReverseTransferId)));
    }
    [SqlServerFact]
    public Task Base_reverse_first_receipt_dispatches_only_its_one_unit_and_serializes_competing_reversals()
        => BaseSelectedReceiptReverseAsync(1, "1");

    [SqlServerFact]
    public Task Base_reverse_second_receipt_dispatches_only_its_two_units_and_serializes_competing_reversals()
        => BaseSelectedReceiptReverseAsync(2, "2");

    private async Task BaseSelectedReceiptReverseAsync(int sequence, string quantity)
    {
        await using var run = await Run.StartAsync();
        var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-SELECTED-REVERSE");
        var plan = await DispatchBaseFixtureAsync(run, receipt.Request, receipt.Result, "3");
        var first = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", BaseReceiptTime.AddHours(2));
        await using (var scope = run.Store(CompanyA))
            await scope.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, first, Metadata(run), Authorized);
        var second = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "2", BaseReceiptTime.AddHours(3));
        InventoryTransferViewV2 original;
        await using (var scope = run.Store(CompanyA))
            original = (await scope.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, second, Metadata(run), Authorized)).Transfer;
        var labelVersion = original.Lines[0].Acceptances!.Last().LabelVersionAfterAcceptance;
        var selected = original.Lines[0].Acceptances!.Single(x => x.Sequence == sequence);
        var reverse = new ReverseInventoryTransferV2(Guid.NewGuid(), original.Version, BaseReceiptTime.AddHours(4), "SENTETIK seçilmiş gerçek kabul geri gönderiliyor",
            [new(Guid.NewGuid(), plan.Lines[0].LineId, sequence, labelVersion, quantity)]);
        var competing = reverse with { ReverseTransferId = Guid.NewGuid(), Lines = [reverse.Lines[0] with { LineId = Guid.NewGuid() }] };
        await using (var scope = run.Store(CompanyA))
        {
            var excess = reverse with { Lines = [reverse.Lines[0] with { PlannedQuantity = "3" }] };
            Assert.Equal(InventoryTransferCodesV1.SourcePositionConflict,
                (await Assert.ThrowsAsync<InventoryTransferException>(() => scope.Store.ReverseBaseAsync(plan.TransferId, excess, Metadata(run), Authorized))).Code);
            var saved = await scope.Store.ReverseBaseAsync(plan.TransferId, reverse, Metadata(run), Authorized);
            Assert.Equal(selected.ReceiptDocumentLineId, saved.Reversal.Lines[0].ReceiptDocumentLineId);
            await scope.Store.ReverseBaseAsync(plan.TransferId, competing, Metadata(run), Authorized);
        }
        var outgoing = BaseTransferDispatch() with { DispatchedAtUtc = BaseReceiptTime.AddHours(5) };
        var metadata = Metadata(run);
        await using (var scope = run.Store(CompanyA, new RejectBaseTransferLabelCas()))
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => scope.Store.DispatchBaseAsync(reverse.ReverseTransferId, outgoing,
                EffectiveOutgoing(reverse.ReverseTransferId, outgoing, reverse.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, metadata, Authorized));
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT SUM(BaseQuantity) FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferDispatches WHERE TransferId=@id", ("@id", reverse.ReverseTransferId)));

        var competingMetadata = Metadata(run);
        async Task<(bool Success, string? Code)> DispatchAsync(ReverseInventoryTransferV2 request, InventoryCommandMetadata command)
        {
            await using var scope = run.Store(CompanyA);
            try
            {
                var result = await scope.Store.DispatchBaseAsync(request.ReverseTransferId, outgoing,
                    EffectiveOutgoing(request.ReverseTransferId, outgoing, request.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, command, Authorized);
                Assert.Equal(quantity, result.Transfer.Lines[0].DispatchedQuantity);
                return (true, null);
            }
            catch (InventoryTransferException error) { return (false, error.Code); }
        }
        var outcomes = await Task.WhenAll(DispatchAsync(reverse, metadata), DispatchAsync(competing, competingMetadata));
        Assert.Single(outcomes, x => x.Success);
        // The physical-validation guard is optimistic: a loser that met real guard contention answers the controlled
        // transfer 409 concurrent change and an explicit retry is required (same contract as the kg transfer race).
        // That retry, or a loser that already saw the winner, must refuse the second reversal of the same receipt share.
        var loserCode = Assert.Single(outcomes, x => !x.Success).Code;
        Assert.Contains(loserCode, new[] { InventoryTransferReverseCodesV1.LineAlreadyReversed, InventoryTransferCodesV1.ConcurrentChange });
        if (loserCode == InventoryTransferCodesV1.ConcurrentChange)
        {
            var loser = outcomes[0].Success ? competing : reverse;
            var retried = await DispatchAsync(loser, outcomes[0].Success ? competingMetadata : metadata);
            Assert.Equal((false, InventoryTransferReverseCodesV1.LineAlreadyReversed), retried);
        }
        Assert.Equal(3m - decimal.Parse(quantity, CultureInfo.InvariantCulture),
            await BaseRootPhysicalQuantityAsync(run, receipt.Request.LabelId, plan.DestinationLocationId));
        Assert.Equal(0m, await run.ScalarAsync<decimal>("SELECT SUM(BaseQuantity) FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
        var winner = outcomes[0].Success ? reverse : competing;
        var winnerMetadata = outcomes[0].Success ? metadata : competingMetadata;
        await using (var scope = run.Store(CompanyA))
        {
            var replay = await scope.Store.DispatchBaseAsync(winner.ReverseTransferId, outgoing,
                EffectiveOutgoing(winner.ReverseTransferId, outgoing, winner.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, winnerMetadata, Authorized);
            Assert.True(replay.IsReplay);
            Assert.Equal(winnerMetadata.CorrelationId, replay.OriginalCorrelationId);
            Assert.Equal(quantity, replay.Transfer.Lines[0].DispatchedQuantity);
            Assert.Equal(InventoryTransferReverseCodesV1.LineAlreadyReversed,
                (await Assert.ThrowsAsync<InventoryTransferException>(() => scope.Store.ReverseBaseAsync(plan.TransferId,
                    reverse with { ReverseTransferId = Guid.NewGuid() }, Metadata(run), Authorized))).Code);
            await scope.Store.CancelBaseDispatchAsync(winner.ReverseTransferId,
                new("2", BaseReceiptTime.AddHours(6), "SENTETIK seçilmiş ters çıkış fiziksel olarak yapılmadı"), null, null, Metadata(run), Authorized);
        }
        Assert.Equal(3m, await BaseRootPhysicalQuantityAsync(run, receipt.Request.LabelId, plan.DestinationLocationId));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.LabelTransformationOutputs WHERE TransformationId IN (SELECT TransformationId FROM inventory.LabelTransformationInputs WHERE LabelId=@id)", ("@id", receipt.Request.LabelId)));
        // The rooted physical split is retained on cancellation. The returned portion
        // goes back to its real child label; it must not recreate stock on the spent root.
        Assert.Equal(0m, await run.ScalarAsync<decimal>("SELECT SUM(BaseQuantity) FROM inventory.Balances WHERE LabelId=@id AND LocationId=@location",
            ("@id", receipt.Request.LabelId), ("@location", plan.DestinationLocationId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferDispatches WHERE TransferId IN (@first,@second)",
            ("@first", reverse.ReverseTransferId), ("@second", competing.ReverseTransferId)));
        Assert.Equal(decimal.Parse(quantity, CultureInfo.InvariantCulture), await run.ScalarAsync<decimal>(
            "SELECT SUM(ActualBaseQuantity) FROM inventory.TransferDispatchLines WHERE TransferId IN (@first,@second)",
            ("@first", reverse.ReverseTransferId), ("@second", competing.ReverseTransferId)));
        if (sequence == 1)
        {
            // A cancelled dispatch releases only its receipt budget. Different receipts and
            // the remaining part of one receipt can subsequently return without borrowing
            // the portions already back at the original source location.
            var returned = 0m;
            foreach (var receiptSequence in new[] { 1, 2, 2 })
            {
                var currentVersion = (await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id",
                    ("@id", receipt.Request.LabelId))).ToString(CultureInfo.InvariantCulture);
                var at = BaseReceiptTime.AddDays(1).AddHours((double)returned * 3);
                var next = reverse with { ReverseTransferId = Guid.NewGuid(), PlannedAtUtc = at,
                    Lines = [new(Guid.NewGuid(), plan.Lines[0].LineId, receiptSequence, currentVersion, "1")] };
                var command = Metadata(run);
                await using (var scope = run.Store(CompanyA))
                {
                    var prepared = await scope.Store.ReverseBaseAsync(plan.TransferId, next, Metadata(run), Authorized);
                    Assert.Equal(receiptSequence, prepared.Reversal.Lines[0].OriginalAcceptanceSequence);
                    var ship = BaseTransferDispatch() with { DispatchedAtUtc = at.AddHours(1) };
                    await scope.Store.DispatchBaseAsync(next.ReverseTransferId, ship,
                        EffectiveOutgoing(next.ReverseTransferId, ship, next.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, command, Authorized);
                    Assert.True((await scope.Store.DispatchBaseAsync(next.ReverseTransferId, ship,
                        EffectiveOutgoing(next.ReverseTransferId, ship, next.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, command, Authorized)).IsReplay);
                }
                var incoming = await BaseIncomingDocumentAsync(run, next.ReverseTransferId, next.Lines[0].LineId, "1", at.AddHours(2));
                await using (var scope = run.Store(CompanyA))
                    Assert.Equal("Accepted", (await scope.Store.AcceptBaseAsync(next.ReverseTransferId, next.Lines[0].LineId,
                        incoming, Metadata(run), Authorized)).Transfer.Status);
                returned += 1m;
                Assert.Equal(returned, await run.ScalarAsync<decimal>(
                    "SELECT COALESCE(SUM(BaseQuantity),0) FROM inventory.Balances WHERE LabelId=@id AND LocationId=@location",
                    ("@id", receipt.Request.LabelId), ("@location", plan.SourceLocationId)));
                Assert.Equal(3m - returned, await run.ScalarAsync<decimal>(
                    "SELECT COALESCE(SUM(BaseQuantity),0) FROM inventory.Balances WHERE LabelId=@id AND LocationId=@location",
                    ("@id", receipt.Request.LabelId), ("@location", plan.DestinationLocationId)));
                Assert.Equal(3m, await run.ScalarAsync<decimal>(
                    "SELECT SUM(BaseQuantity) FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
            }
            await using var exhausted = run.Store(CompanyA);
            var finalVersion = (await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id",
                ("@id", receipt.Request.LabelId))).ToString(CultureInfo.InvariantCulture);
            foreach (var receiptSequence in new[] { 1, 2 })
                Assert.Equal(InventoryTransferReverseCodesV1.LineAlreadyReversed,
                    (await Assert.ThrowsAsync<InventoryTransferException>(() => exhausted.Store.ReverseBaseAsync(plan.TransferId,
                        reverse with { ReverseTransferId = Guid.NewGuid(), PlannedAtUtc = BaseReceiptTime.AddDays(2),
                            Lines = [new(Guid.NewGuid(), plan.Lines[0].LineId, receiptSequence, finalVersion, "1")] },
                        Metadata(run), Authorized))).Code);
        }
    }

    [SqlServerFact]
    public async Task Base_transfer_history_beyond_one_thousand_receipts_completes_the_last_native_acceptance_and_replays_once()
    {
        await using var run = await Run.StartAsync();
        var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-LONG-HISTORY", 1001m);
        var plan = await DispatchBaseFixtureAsync(run, receipt.Request, receipt.Result, "1001");
        var first = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", BaseReceiptTime.AddHours(2));
        await using (var scope = run.Store(CompanyA))
            await scope.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, first, Metadata(run), Authorized);
        // Explicit bulk history setup: clone native typed receipt/document/movement shapes and retain
        // genuine canonical movement hashes. Do not execute 1,000 HTTP or owner-write round trips.
        await SeedBaseTransferHistoryAsync(run, plan, first, 1000);
        var last = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", BaseReceiptTime.AddHours(3));
        var metadata = Metadata(run);
        await using (var scope = run.Store(CompanyA))
        {
            var saved = await scope.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, last, metadata, Authorized);
            Assert.Equal("Accepted", saved.Transfer.Status);
            Assert.Equal("1001", saved.Transfer.Lines[0].AcceptedQuantity);
            Assert.Equal("0", saved.Transfer.Lines[0].RemainingTransitQuantity);
            Assert.Equal(1001, saved.Transfer.Lines[0].Acceptances!.Count);
            Assert.True((await scope.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, last, metadata, Authorized)).IsReplay);
        }
        Assert.Equal(1001m, await run.ScalarAsync<decimal>("SELECT SUM(BaseQuantity) FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(1001, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferAcceptances WHERE TransferId=@id", ("@id", plan.TransferId)));
        Assert.Equal(1001, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceId=@id AND Kind=9", ("@id", plan.TransferId)));
        await using var foreign = run.Store(CompanyB);
        Assert.Null(await foreign.Store.ReadBaseAsync(plan.TransferId));
    }

    [SqlServerFact]
    public Task Completed_base_transfer_empty_source_position_does_not_block_native_allocation() => BaseTransferEmptySourceAsync(false);
    [SqlServerFact]
    public Task Completed_base_transfer_empty_source_position_does_not_block_native_scrap() => BaseTransferEmptySourceAsync(true);
    private async Task BaseTransferEmptySourceAsync(bool scrap)
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-ZERO-SOURCE");
        var plan = await DispatchBaseFixtureAsync(run, receipt.Request, receipt.Result, "3");
        var accept = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "3", BaseReceiptTime.AddHours(2));
        await using (var scope = run.Store(CompanyA))
            await scope.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, accept, Metadata(run), Authorized);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(0m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id AND LocationId=@loc", ("@id", receipt.Request.LabelId), ("@loc", plan.SourceLocationId)));
        await using var owner = run.Store(CompanyA);
        var version = (await owner.DbContext.Labels.SingleAsync(x => x.Id == receipt.Request.LabelId)).Version.ToString(CultureInfo.InvariantCulture);
        if (scrap)
        {
            var request = new RecordInventoryStockScrapV2(Guid.NewGuid(), receipt.Request.LabelId, version, "1", BaseReceiptTime.AddHours(3), "SENTETIK hasarlı malzeme");
            var metadata = Metadata(run) with { PermissionCode = InventoryPermissionManifestV1.StockScrapRecord };
            var saved = await owner.Store.RecordBaseStockScrapAsync(request, metadata, Authorized);
            Assert.Equal("3", saved.Scrap.BookQuantity);
            var approved = await owner.Store.DecideBaseStockScrapAsync(request.ScrapId,
                new(InventoryStockScrapDecisionKindV1.Approve, "SENTETIK gerçek hurda doğrulandı"),
                Metadata(run) with { ActorId = Guid.NewGuid().ToString("D"), PermissionCode = InventoryPermissionManifestV1.StockScrapApprove }, Authorized);
            Assert.Equal("Approved", approved.Scrap.Status);
            Assert.Equal(2m, await run.ScalarAsync<decimal>("SELECT SUM(BaseQuantity) FROM inventory.Balances WHERE LabelId=@id", ("@id", request.LabelId)));
        }
        else
        {
            var request = new CreatePhysicalSalesAllocationV2(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), receipt.Request.Source.ProductId,
                receipt.Request.Source.ExpectedProductVersion, receipt.Request.LabelId, version, "2", "SENTETIK taşınmış stok tahsisi", null);
            var writer = BaseAllocationWriter(owner.Store, owner.DbContext, request, receipt.Request.Source.UnitId, "3");
            var saved = await writer.CreateBaseAsync(request, Metadata(run) with { PermissionCode = InventoryPermissionManifestV1.PhysicalAllocationWrite }, Authorized);
            Assert.Equal("2", saved.Allocation.RemainingQuantity);
            Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT SUM(BaseQuantity) FROM inventory.Balances WHERE LabelId=@id", ("@id", request.LabelId)));
        }
    }

    [SqlServerFact]
    public async Task Native_quality_only_revision_between_partial_receipts_preserves_remaining_acceptance_and_current_label_CAS()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-QUALITY");
        var plan = await DispatchBaseFixtureAsync(run, receipt.Request, receipt.Result, "3");
        var first = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", BaseReceiptTime.AddHours(2));
        await using (var scope = run.Store(CompanyA))
        {
            var accepted = await scope.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, first, Metadata(run), Authorized);
            var acceptedVersion = accepted.Transfer.Lines[0].Acceptances![^1].LabelVersionAfterAcceptance;
            var quality = await scope.Store.ClassifyAsync(receipt.Request.LabelId, new(acceptedVersion, InventoryLabelClassificationV1.SecondQuality), Metadata(run), Authorized);
            Assert.Equal("5", quality.Classification.LabelVersion);
        }
        var last = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "2", BaseReceiptTime.AddHours(3));
        await using (var scope = run.Store(CompanyA, new RejectBaseTransferLabelCas()))
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => scope.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, last, Metadata(run), Authorized));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferAcceptances WHERE TransferId=@id", ("@id", plan.TransferId)));
        var metadata = Metadata(run);
        await using (var scope = run.Store(CompanyA))
        {
            var saved = await scope.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, last, metadata, Authorized);
            Assert.Equal("Accepted", saved.Transfer.Status);
            Assert.Equal("6", saved.Transfer.Lines[0].Acceptances![^1].LabelVersionAfterAcceptance);
            Assert.True((await scope.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, last, metadata, Authorized)).IsReplay);
        }
        await using var reload = run.Store(CompanyA);
        Assert.Equal("Accepted", (await reload.Store.ReadBaseAsync(plan.TransferId))!.Status);
    }

    [SqlServerFact]
    public async Task Partial_base_transfer_unexplained_physical_version_change_still_refuses_the_remaining_receipt()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-PHYSICAL-CHANGE");
        var plan = await DispatchBaseFixtureAsync(run, receipt.Request, receipt.Result, "3");
        var first = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", BaseReceiptTime.AddHours(2));
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, first, Metadata(run), Authorized);
            var destination = (await scope.Movements.ReadMovementsAsync(receipt.Request.LabelId)).Single(x => x.Kind == StockMovementKind.TransferAccept).Lines.Single();
            var returned = new StockMovement(Guid.NewGuid(), CompanyA, StockMovementKind.Return, BaseReceiptTime.AddHours(2).AddMinutes(1),
                new StockSourceReference("test.actual-unused-return", Guid.NewGuid()), [destination]);
            Assert.Equal(InventoryWriteOutcome.Recorded, await scope.Movements.RecordMovementAsync(returned, Metadata(run)));
        }
        var last = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "2", BaseReceiptTime.AddHours(3));
        await using var owner = run.Store(CompanyA);
        var error = await Assert.ThrowsAsync<InventoryTransferException>(() => owner.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, last, Metadata(run), Authorized));
        Assert.Equal(InventoryTransferCodesV1.LabelVersionConflict, error.Code);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferAcceptances WHERE TransferId=@id", ("@id", plan.TransferId)));
    }

    [SqlServerFact]
    public async Task Base_allocation_and_scrap_still_refuse_multiple_live_positions_after_a_real_return()
    {
        var phase = "inventory_multiple_positions_arrange";
        try
        {
            await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-MULTIPLE-LIVE");
            var plan = await DispatchBaseFixtureAsync(run, receipt.Request, receipt.Result, "3");
            var accept = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "3", BaseReceiptTime.AddHours(2));
            await using var owner = run.Store(CompanyA);
            phase = "inventory_multiple_positions_accept";
            await owner.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, accept, Metadata(run), Authorized);
            var source = (await owner.Movements.ReadMovementsAsync(receipt.Request.LabelId)).Single(x => x.Kind == StockMovementKind.Receipt).Lines.Single();
            // Return to a second block bucket at the CURRENT physical location. Returning to the
            // emptied origin would violate the ledger's one-physical-place invariant before the guards under test.
            var returnPosition = source.Position.Relocate(source.Position.Custodian, plan.DestinationLocationId).WithBlock(BlockState.Blocked);
            var returned = new StockMovement(Guid.NewGuid(), CompanyA, StockMovementKind.Return, BaseReceiptTime.AddHours(3),
                new StockSourceReference("test.actual-unused-return", Guid.NewGuid()),
                [StockMovementLine.InBaseUnit(returnPosition, StockDirection.In, source.PhysicalQuantity.Binding!, 1m)]);
            phase = "inventory_multiple_positions_return";
            await owner.Movements.RecordMovementAsync(returned, Metadata(run));
            Assert.Equal(2, await owner.DbContext.PhysicalBalances.OfType<BaseUnitBalanceRow>()
                .CountAsync(row => row.LabelId == receipt.Request.LabelId && row.BaseQuantity > 0m));
            var version = (await owner.DbContext.Labels.SingleAsync(x => x.Id == receipt.Request.LabelId)).Version.ToString(CultureInfo.InvariantCulture);
            var allocation = new CreatePhysicalSalesAllocationV2(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), receipt.Request.Source.ProductId,
                receipt.Request.Source.ExpectedProductVersion, receipt.Request.LabelId, version, "1", "SENTETIK multiple live positions", null);
            phase = "inventory_multiple_positions_allocation";
            var writer = BaseAllocationWriter(owner.Store, owner.DbContext, allocation, receipt.Request.Source.UnitId, "4");
            Assert.Equal(InventoryAllocationCodesV1.InsufficientFreeStock,
                (await Assert.ThrowsAsync<InventoryAllocationException>(() => writer.CreateBaseAsync(allocation,
                    Metadata(run) with { PermissionCode = InventoryPermissionManifestV1.PhysicalAllocationWrite }, Authorized))).Code);
            phase = "inventory_multiple_positions_scrap";
            Assert.Equal(InventoryStockScrapCodesV1.PositionConflict,
                (await Assert.ThrowsAsync<InventoryStockScrapException>(() => owner.Store.RecordBaseStockScrapAsync(
                    new(Guid.NewGuid(), receipt.Request.LabelId, version, "1", BaseReceiptTime.AddHours(4), "SENTETIK multiple live positions"),
                    Metadata(run) with { PermissionCode = InventoryPermissionManifestV1.StockScrapRecord }, Authorized))).Code);
        }
        catch (Exception error)
        {
            output.WriteLine("CI_SAFE_DIAGNOSTIC:" + phase);
            NativeSqlExceptionDiagnostic.WriteFailure(output.WriteLine, error);
            throw;
        }
    }

    [SqlServerFact]
    public async Task Known_base_cost_survives_native_dispatch_partial_acceptance_rollback_and_replay_without_new_value()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-KNOWN-COST", 10m);
        await ApplyInvoiceCostCore(run, BaseReceiptCostEvent(receipt.Request, receipt.Result, 120m), new FirstCostPrerequisites());
        var version = (await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId))).ToString(CultureInfo.InvariantCulture);
        var plan = await DispatchBaseFixtureAsync(run, receipt.Request, receipt.Result, "10", version);
        await AssertBaseTransferPoolAsync(run, plan.SourceLocationId, 0m, 12m);
        var first = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "4", BaseReceiptTime.AddHours(2));
        var metadata = Metadata(run);
        await using (var failure = run.Store(CompanyA, new RejectBaseTransferAcceptanceCommand()))
            await Assert.ThrowsAsync<IOException>(() => failure.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, first, metadata, Authorized));
        await AssertBaseTransferPoolAsync(run, plan.SourceLocationId, 0m, 12m);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.ExactCostPools WHERE LocationId=@id", ("@id", plan.DestinationLocationId)));
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, first, metadata, Authorized);
            Assert.True((await owner.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, first, metadata, Authorized)).IsReplay);
        }
        await AssertBaseTransferPoolAsync(run, plan.DestinationLocationId, 4m, 12m);
        var last = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "6", BaseReceiptTime.AddHours(3));
        await using (var owner = run.Store(CompanyA))
            Assert.Equal("Accepted", (await owner.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, last, Metadata(run), Authorized)).Transfer.Status);
        await AssertBaseTransferPoolAsync(run, plan.SourceLocationId, 0m, 12m);
        await AssertBaseTransferPoolAsync(run, plan.DestinationLocationId, 10m, 12m);
        Assert.Equal(120m, await run.ScalarAsync<decimal>("SELECT SUM(s.BaseAmount) FROM inventory.MovementCostStamps s JOIN inventory.Movements m ON m.Id=s.MovementId AND m.CompanyId=s.CompanyId WHERE m.SourceId=@id AND m.Kind=9 AND s.CurrencyId=@currency", ("@id", plan.TransferId), ("@currency", GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.MovementCostStamps s JOIN inventory.Movements m ON m.Id=s.MovementId WHERE m.SourceId=@id AND (s.UnitCostPerKg IS NOT NULL OR s.Amount IS NOT NULL)", ("@id", plan.TransferId)));
    }

    [SqlServerFact]
    public async Task Known_base_dispatch_cancellation_restores_original_cost_after_stale_refusal_and_replays_once()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-CANCEL-COST", 10m);
        await ApplyInvoiceCostCore(run, BaseReceiptCostEvent(receipt.Request, receipt.Result, 120m), new FirstCostPrerequisites());
        var version = (await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId))).ToString(CultureInfo.InvariantCulture);
        var plan = await DispatchBaseFixtureAsync(run, receipt.Request, receipt.Result, "10", version);
        var cancel = new CancelInventoryTransferDispatchV1("2", BaseReceiptTime.AddHours(2), "SENTETIK physical departure cancelled");
        await using (var owner = run.Store(CompanyA))
        {
            var error = await Assert.ThrowsAsync<InventoryTransferException>(() => owner.Store.CancelBaseDispatchAsync(plan.TransferId, cancel with { ExpectedTransferVersion = "1" }, null, null, Metadata(run), Authorized));
            Assert.Equal(InventoryTransferCodesV1.TransferVersionConflict, error.Code);
        }
        await AssertBaseTransferPoolAsync(run, plan.SourceLocationId, 0m, 12m);
        var metadata = Metadata(run);
        await using (var owner = run.Store(CompanyA))
        {
            Assert.Equal("DispatchCancelled", (await owner.Store.CancelBaseDispatchAsync(plan.TransferId, cancel, null, null, metadata, Authorized)).Transfer.Status);
            Assert.True((await owner.Store.CancelBaseDispatchAsync(plan.TransferId, cancel, null, null, metadata, Authorized)).IsReplay);
        }
        await AssertBaseTransferPoolAsync(run, plan.SourceLocationId, 10m, 12m);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.ExactCostPools WHERE LocationId=@id", ("@id", plan.DestinationLocationId)));
        Assert.Equal(10m, await run.ScalarAsync<decimal>("SELECT SUM(BaseQuantity) FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
    }

    [SqlServerFact]
    public async Task Unpriced_base_transfer_acceptance_does_not_invent_a_known_pool_or_transfer_cost()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-UNKNOWN-COST");
        var plan = await DispatchBaseFixtureAsync(run, receipt.Request, receipt.Result, "3");
        var accept = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "3", BaseReceiptTime.AddHours(2));
        await using (var owner = run.Store(CompanyA))
            await owner.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, accept, Metadata(run), Authorized);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.ExactCostPools WHERE Status=1"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.MovementCostStamps s JOIN inventory.Movements m ON m.Id=s.MovementId WHERE m.SourceId=@id AND s.BaseAmount IS NOT NULL", ("@id", plan.TransferId)));
    }

    private static async Task AssertBaseTransferPoolAsync(Run run, Guid location, decimal quantity, decimal average)
    {
        await using var db = run.Context(CompanyA);
        var row = await db.ExactCostPools.SingleAsync(x => x.LocationId == location && x.CurrencyId == GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira);
        Assert.Equal((int)AverageCostStatus.Known, row.Status);
        Assert.Equal(average, row.AverageCostPerBaseUnit);
        Assert.Null(row.AverageCostPerKg);
        var ratio = JsonSerializer.Deserialize<InventoryExactCostRatioV1>(row.QuantityRatioJson!, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.Value();
        Assert.Equal(0, ratio.CompareTo(ExactCostRatio.Of(quantity)));
    }

    // Base-unit movements must use the same approved profile period as their native receipt.
    // Keep legacy kilogram fixtures on their own historical clock.
    private static DispatchInventoryTransferV1 BaseTransferDispatch() =>
        TransferDispatch() with { DispatchedAtUtc = BaseReceiptTime.AddHours(1) };

    private static async Task<PlanInventoryTransferV2> DispatchBaseFixtureAsync(Run run,
        InventoryUnorderedGoodsReceiptRequestV2 request, InventoryUnorderedGoodsReceiptResultV2 result, string quantity, string? currentLabelVersion = null)
    {
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, BaseReceiptTime,
            [new(Guid.NewGuid(), request.LabelId, currentLabelVersion ?? result.LabelVersion, quantity)]);
        var dispatch = BaseTransferDispatch();
        await using var scope = run.Store(CompanyA);
        await scope.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
        await scope.Store.DispatchBaseAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId),
            InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        return plan;
    }

    private static async Task SeedBaseTransferHistoryAsync(Run run, PlanInventoryTransferV2 plan, AcceptInventoryTransferLineV2 first, int count)
    {
        await using var scope = run.Store(CompanyA);
        var db = scope.DbContext; var lineId = plan.Lines[0].LineId;
        var original = await db.TransferAcceptances.AsNoTracking().SingleAsync(x => x.TransferId == plan.TransferId);
        var originalMovement = await db.Movements.AsNoTracking().SingleAsync(x => x.Id == original.MovementId);
        var originalLines = await db.PhysicalMovementLines.OfType<BaseUnitMovementLineRow>().AsNoTracking().Where(x => x.MovementId == original.MovementId).ToArrayAsync();
        var movement = (await scope.Movements.ReadMovementsAsync(plan.Lines[0].LabelId)).Single(x => x.Id == original.MovementId);
        var documents = await db.TransferReceiptDocumentVersions.AsNoTracking().Where(x => x.DocumentId == original.DocumentId).ToArrayAsync();
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var templateLine = JsonSerializer.Deserialize<InventoryTransferReceiptDocumentLineV2[]>(documents[0].LinesJson, json)!.Single();
        T Clone<T>(T value) where T : class => (T)db.Entry(value).CurrentValues.ToObject();
        for (var sequence = 2; sequence <= count; sequence++)
        {
            var documentId = Guid.NewGuid(); var documentLine = Guid.NewGuid(); var movementId = Guid.NewGuid();
            var at = first.AcceptedAtUtc.AddTicks(sequence);
            var request = first with { ExpectedTransferVersion = (sequence + 1).ToString(CultureInfo.InvariantCulture), AcceptedAtUtc = at,
                IncomingDocument = new(InventoryTransferReceiptDocumentV1.Kind, documentId, documentLine) };
            foreach (var template in documents)
            {
                var document = Clone(template); document.DocumentId = documentId; document.SourceTransferVersion = sequence + 1;
                document.ReceivedAtUtc = at; document.RecordedAtUtc = at;
                document.LinesJson = JsonSerializer.Serialize(new[] { templateLine with { DocumentLineId = documentLine } }, json);
                db.TransferReceiptDocumentVersions.Add(document);
            }
            var nativeMovement = new StockMovement(movementId, CompanyA, StockMovementKind.TransferAccept, at,
                new StockSourceReference(InventoryTransfer.SourceKind, plan.TransferId, documentLine), movement.Lines);
            var stored = Clone(originalMovement); stored.Id = movementId; stored.SourceLineId = documentLine;
            stored.OccurredAtUtc = at; stored.RecordedAtUtc = at; stored.PayloadHash = InventoryStore.PayloadHash(nativeMovement);
            db.Movements.Add(stored);
            foreach (var template in originalLines)
            {
                var row = Clone(template); row.MovementId = movementId; db.PhysicalMovementLines.Add(row);
            }
            var acceptance = Clone(original); acceptance.Sequence = sequence; acceptance.MovementId = movementId;
            acceptance.DocumentId = documentId; acceptance.DocumentLineId = documentLine;
            acceptance.AcceptedAtUtc = at; acceptance.RecordedAtUtc = at; acceptance.LabelVersionAfterAcceptance = checked(original.LabelVersionAfterAcceptance!.Value + sequence - 1);
            acceptance.PayloadHash = InventoryStore.GenealogyPayloadHash(new { transferId = plan.TransferId, request = new { lineId, request } });
            db.TransferAcceptances.Add(acceptance);
        }
        var header = await db.Transfers.SingleAsync(x => x.Id == plan.TransferId); header.Version = count + 2;
        var label = await db.Labels.SingleAsync(x => x.Id == plan.Lines[0].LabelId); label.Version = checked(original.LabelVersionAfterAcceptance!.Value + count - 1);
        var destination = await db.PhysicalBalances.OfType<BaseUnitBalanceRow>().SingleAsync(x => x.LabelId == label.Id && x.LocationId == plan.DestinationLocationId);
        destination.BaseQuantity = count;
        await db.SaveChangesAsync();
    }

    private sealed class RejectBaseTransferLabelCas : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken token = default)
        {
            var label = data.Context!.ChangeTracker.Entries<LabelRow>().FirstOrDefault(x => x.State == EntityState.Modified);
            if (label is not null) label.Property(x => x.Version).OriginalValue--;
            return ValueTask.FromResult(result);
        }
    }
    private static async Task<AcceptInventoryTransferLineV2> BaseIncomingDocumentAsync(Run run, Guid id, Guid line, string quantity, DateTimeOffset at, IReadOnlyList<InventoryTransferBaseBucketInputV2>? buckets = null)
    {
        await using var docs = ReceiptDocumentScope(run);
        var transfer = await ((IInventoryTransferReaderV2)docs.Transfers).ReadBaseAsync(id) ?? throw new InvalidOperationException("SENTETIK missing base transfer");
        var input = new CreateInventoryTransferReceiptDocumentV2(Guid.NewGuid(), id, transfer.Version, at, [new(Guid.NewGuid(), line, quantity, buckets)]);
        var draft = await docs.Owner.CreateBaseAsync(input, ReceiptDocumentMetadata(run, Guid.NewGuid().ToString("N")));
        var effective = await docs.Owner.FinalizeBaseAsync(input.DocumentId, new(draft.Document.Version, transfer.Version, "SENTETIK fiziksel miktar doğrulandı"), ReceiptDocumentMetadata(run, Guid.NewGuid().ToString("N")));
        return new(transfer.Version, at, new(InventoryTransferReceiptDocumentV1.Kind, input.DocumentId, effective.Document.Lines[0].DocumentLineId), effective.Document.Version, quantity, buckets);
    }
    private static async Task<decimal> BaseRootPhysicalQuantityAsync(Run run, Guid root, Guid? location = null)
    {
        await using var owner = run.Store(CompanyA);
        var genealogy = await ((IInventoryLabelGenealogyReaderV1)owner.Store).ReadAsync(root) ?? throw new InvalidOperationException("Missing native root");
        Assert.False(genealogy.WindowFull);
        Assert.All(genealogy.Edges, edge => { Assert.Null(edge.SourceQuantityKg); Assert.Null(edge.OutputQuantityKg); Assert.NotNull(edge.BaseQuantity); });
        var ids = genealogy.Edges.Select(x => x.SourceLabelId).Concat(genealogy.Edges.Select(x => x.OutputLabelId)).Append(root).Distinct().ToArray();
        return await run.ScalarAsync<decimal>("SELECT COALESCE(SUM(BaseQuantity),0) FROM inventory.Balances WHERE CompanyId=@company AND LabelId IN (SELECT CONVERT(uniqueidentifier,value) FROM OPENJSON(@ids)) AND (@location IS NULL OR LocationId=@location)",
            ("@company", CompanyA), ("@ids", JsonSerializer.Serialize(ids)), ("@location", (object?)location ?? DBNull.Value));
    }

    private sealed class RejectBaseTransferReverseCommand : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken token = default)
        {
            if (data.Context!.ChangeTracker.Entries<InventoryCommandRow>().Any(x => x.State == EntityState.Added && x.Entity.CommandName == "inventory.transfer.reverse.v2"))
                throw new IOException("SENTETIK reverse link/command failure after native plan staging");
            return ValueTask.FromResult(result);
        }
    }
    private sealed class RejectBaseTransferAcceptanceCommand : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken token = default)
        {
            if (data.Context!.ChangeTracker.Entries<InventoryCommandRow>().Any(x => x.State == EntityState.Added && x.Entity.CommandName == "inventory.transfer.accept-line.v2"))
                throw new IOException("SENTETIK audit/command persistence failure after actual partial physical staging");
            return ValueTask.FromResult(result);
        }
    }
}
