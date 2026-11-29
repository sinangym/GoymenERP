using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
namespace GoymenERP.Api.IntegrationTests;
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_base_transfer_preserves_same_ledger_quantities_partial_transit_document_proof_and_original_replay()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2");
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, At,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]);
        var planMetadata = Metadata(run); var dispatch = TransferDispatch(); var dispatchMetadata = Metadata(run);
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
        var first = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", At.AddHours(2));
        var firstMetadata = Metadata(run);
        await using (var stock = run.Store(CompanyA))
        {
            var accepted = await stock.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, first, firstMetadata, Authorized);
            Assert.Equal("PartiallyAccepted", accepted.Transfer.Status);
            Assert.Equal(("1", "2"), (accepted.Transfer.Lines[0].AcceptedQuantity, accepted.Transfer.Lines[0].RemainingTransitQuantity));
        }
        Assert.Equal(1m, await run.ScalarAsync<decimal>("SELECT COALESCE(SUM(BaseQuantity),0) FROM inventory.Balances WHERE LabelId=@id AND LocationId=@location", ("@id", receipt.Request.LabelId), ("@location", plan.DestinationLocationId)));
        var last = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "2", At.AddHours(3));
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
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, At,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]);
        var dispatch = TransferDispatch();
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
            await stock.Store.DispatchBaseAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        }
        var accept = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", At.AddHours(2));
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
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, At,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]);
        var dispatch = TransferDispatch(); var metadata = Metadata(run);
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
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, At,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]);
        var dispatch = TransferDispatch(); var cancel = new CancelInventoryTransferDispatchV1("2", At.AddHours(2), "SENTETIK fiziksel çıkış gerçekleşmedi");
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
    public async Task Native_base_partial_receipt_blocks_whole_cancel_and_closed_window_receipt_survives_reload()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2-CANCEL-CLOSED");
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, At,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]);
        var dispatch = TransferDispatch();
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
            await stock.Store.DispatchBaseAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        }
        var accept = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", At.AddHours(2));
        var cancel = new CancelInventoryTransferDispatchV1("3", At.AddHours(3), "SENTETIK geri alma"); var metadata = Metadata(run);
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, accept, Metadata(run), Authorized);
            var error = await Assert.ThrowsAsync<InventoryTransferException>(() => stock.Store.CancelBaseDispatchAsync(plan.TransferId, cancel, null, null, Metadata(run), Authorized));
            Assert.Equal(InventoryTransferCodesV1.TransferStateConflict, error.Code);
            var basis = InventoryTransferCancelClosureBasis.DispatchRecorded;
            Assert.Null(await stock.Store.RecordBaseCancelClosureAsync(plan.TransferId, cancel, basis, At.AddHours(3), metadata, Authorized));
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
            await stock.Movements.RecordMovementAsync(new(Guid.NewGuid(), CompanyA, StockMovementKind.Block, At.AddMinutes(10), new("synthetic.transfer.block", Guid.NewGuid()),
                [StockMovementLine.InBaseUnit(position, StockDirection.Out, label.BaseUnitBinding!, 1m),
                 StockMovementLine.InBaseUnit(position.WithBlock(BlockState.Blocked), StockDirection.In, label.BaseUnitBinding!, 1m)], CostResult.NotCalculated), Metadata(run));
            labelVersion = (await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId))).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, At.AddMinutes(20),
            [new(Guid.NewGuid(), receipt.Request.LabelId, labelVersion, "3")]); var dispatch = TransferDispatch(); int blockedSequence;
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
            var result = await stock.Store.DispatchBaseAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
            blockedSequence = result.Transfer.Lines[0].Buckets!.Single(x => x.Block == "Blocked").Sequence;
        }
        var accept = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", At.AddHours(2), [new(blockedSequence, "1")]);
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
        await Assert.ThrowsAsync<InventoryTransferException>(() => BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "1", At.AddHours(3), [new(blockedSequence, "1")]));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferAcceptances WHERE TransferId=@id AND AcceptedBucketsJson IS NOT NULL", ("@id", plan.TransferId)));
    }
    [SqlServerFact]
    public async Task Native_base_reverse_plans_inert_return_linked_to_actual_acceptance_then_dispatches_through_same_ledger()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2-REVERSE");
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, At,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]); var dispatch = TransferDispatch();
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
            await stock.Store.DispatchBaseAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        }
        var accepted = await BaseIncomingDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, "3", At.AddHours(2));
        InventoryTransferViewV2 original;
        await using (var stock = run.Store(CompanyA)) original = (await stock.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId, accepted, Metadata(run), Authorized)).Transfer;
        var source = original.Lines[0].Acceptances![0];
        var reverse = new ReverseInventoryTransferV2(Guid.NewGuid(), original.Version, At.AddHours(3), "SENTETIK kabul edilmiş mal geri gönderiliyor",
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
            var back = dispatch with { DispatchedAtUtc = At.AddHours(4) };
            await stock.Store.DispatchBaseAsync(reverse.ReverseTransferId, back,
                EffectiveOutgoing(reverse.ReverseTransferId, back, reverse.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        }
        var backAccepted = await BaseIncomingDocumentAsync(run, reverse.ReverseTransferId, reverse.Lines[0].LineId, "3", At.AddHours(5));
        await using (var stock = run.Store(CompanyA))
            Assert.Equal("Accepted", (await stock.Store.AcceptBaseAsync(reverse.ReverseTransferId, reverse.Lines[0].LineId, backAccepted, Metadata(run), Authorized)).Transfer.Status);
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id AND LocationId=@location", ("@id", receipt.Request.LabelId), ("@location", plan.SourceLocationId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferReversalLines WHERE TransferId=@id AND AcceptanceSequence=1", ("@id", reverse.ReverseTransferId)));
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
