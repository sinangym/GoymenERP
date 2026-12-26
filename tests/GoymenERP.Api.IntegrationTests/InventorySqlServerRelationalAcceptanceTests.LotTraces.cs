using System.Data.Common;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryLotTraceCodesV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>ALS-D174: the origin and the supplier's declared quality of a received lot, in real SQL. The demand of the reservation is synthetic.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    private const string Documents = InventoryLotTraceV1.DocumentsPending;
    private const string Control = InventoryLotTraceV1.QualityControlPending;

    [SqlServerFact]
    public async Task A_lot_waiting_for_documents_keeps_its_reservation_and_is_linked_when_they_are_complete()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddLotTraces().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var seed = await SeedGoodsReceiptPurchaseOrderAsync(run);
        var supply = new FutureSupplyIds(seed.OrderId, seed.LineId, GoodsReceiptUnit, GoodsReceiptProduct, Guid.NewGuid(), Guid.NewGuid());
        await SeedReceiptFutureAllocationAsync(run, supply, 6m);
        var goods = await ReceiveTracedAsync(run, seed, supply, null, "S235JR", Documents);

        Assert.Equal([(BlockState.Blocked, 10m)], await LotStockAsync(run, goods.LabelId));
        Assert.Equal((6m, 0), await ReservationAsync());
        Assert.Equal((409, Codes.Hold), await RefusedAsync(() => RepackFirstFxAsync(run, InventoryLabelTransformationKindV1.Split, [goods.LabelId], [(Guid.NewGuid(), 4m), (Guid.NewGuid(), 6m)])));

        var used = await Assert.ThrowsAsync<InventoryManufacturingRealizationException>(async () => await CommitIssueAsync(run,
            IssueRequest(Guid.NewGuid(), goods.LabelId, await LabelVersionTextAsync(run, goods.LabelId), "4"), ManufacturingMetadata(run, "held-issue")));
        Assert.Equal((409, InventoryManufacturingRealizationCodesV1.ParentLabelNotReleasable), (used.Status, used.Code));

        var complete = new SetInventoryLotTraceV1(CompanyA, goods.LotId, "1", "TR", "S235JR", null, "SENTETIK belge geldi");
        Assert.Equal((409, Codes.VersionConflict), await RefusedAsync(() => TraceAsync(run, supply, complete with { ExpectedLotTraceVersion = "0" }, "stale")));
        Assert.Equal((400, Codes.ValidationFailed), await RefusedAsync(() => TraceAsync(run, supply, complete with { OriginCountryCode = null }, "half")));
        var done = await TraceAsync(run, supply, complete, "complete");
        var again = await TraceAsync(run, supply, complete, "complete");

        Assert.Equal((new InventoryLotTraceStateV1(goods.LotId, "2", "TR", "S235JR", null), false), (done.Trace, done.IsReplay));
        Assert.Equal("Converted", Assert.Single(Assert.Single(done.FutureSupply!).Conversions).Outcome);
        Assert.Equal((done.Trace, true), (again.Trace, again.IsReplay));
        Assert.Equal([(BlockState.Free, 10m)], await LotStockAsync(run, goods.LabelId));
        Assert.Equal((0m, 1), await ReservationAsync());
        Assert.Equal((409, Codes.IdempotencyConflict), await RefusedAsync(() => TraceAsync(run, supply, complete with { DeclaredQuality = "S355J2" }, "complete")));
        // Six of the ten are promised to a customer now.
        Assert.Equal((409, Codes.InUse), await RefusedAsync(() => TraceAsync(run, supply, complete with { ExpectedLotTraceVersion = "2", TraceHold = Control }, "late-hold")));
        Assert.Equal(52789, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);

        async Task<(decimal Waiting, int Linked)> ReservationAsync()
        {
            await using var context = run.Context(CompanyA);
            return ((await context.FutureSupplyAllocations.AsNoTracking().SingleAsync(row => row.PurchaseOrderLineId == seed.LineId)).RemainingQuantity,
                await context.FutureSupplyConversions.AsNoTracking().CountAsync(row => row.AcceptanceId == goods.AcceptanceId));
        }
    }

    [SqlServerFact]
    public async Task A_quality_control_ends_only_by_somebody_who_did_not_record_the_facts()
    {
        await using var run = await Run.StartAsync();
        var (supply, goods) = await ReceivedAsync(BlockState.Free);
        var match = new SetInventoryLotTraceV1(CompanyA, goods.LotId, "1", "DE", "S355J2", null, "SENTETIK beyan duzeltildi");
        Assert.Equal((409, Codes.ReleaseRequired), await RefusedAsync(() => TraceAsync(run, supply, match, "self-match")));
        // Neither does the way over "documents pending" end it.
        await TraceAsync(run, supply, match with { TraceHold = Documents }, "to-documents");
        Assert.Equal((409, Codes.ReleaseRequired), await RefusedAsync(() => TraceAsync(run, supply, match with { ExpectedLotTraceVersion = "2" }, "round-about")));
        var release = new ReleaseInventoryLotTraceHoldV1(CompanyA, goods.LotId, "2", "SENTETIK kontrol uygun");
        Assert.Equal((409, Codes.NoQualityControl), await RefusedAsync(() => ReleaseAsync(release, "too-early", "SENTETIK-controller")));
        await TraceAsync(run, supply, match with { ExpectedLotTraceVersion = "2", TraceHold = Control }, "to-control");
        release = release with { ExpectedLotTraceVersion = "3" };
        Assert.Equal((409, Codes.SelfRelease), await RefusedAsync(() => ReleaseAsync(release, "self", null)));
        Assert.Equal([(BlockState.Blocked, 10m)], await LotStockAsync(run, goods.LabelId));

        var released = await ReleaseAsync(release, "release", "SENTETIK-controller");
        Assert.Equal(new InventoryLotTraceStateV1(goods.LotId, "4", "DE", "S355J2", null), released.Trace);
        Assert.Equal([(BlockState.Free, 10m)], await LotStockAsync(run, goods.LabelId));

        // Goods the receiver blocked for a reason of their own stay blocked when the lot's wait ends.
        var (otherSupply, blocked) = await ReceivedAsync(BlockState.Blocked);
        await TraceAsync(run, otherSupply, new(CompanyA, blocked.LotId, "1", "DE", "S355J2", Control, "SENTETIK yeniden bakildi"), "still");
        await ReleaseAsync(new(CompanyA, blocked.LotId, "2", "SENTETIK kontrol uygun"), "release-blocked", "SENTETIK-controller");
        Assert.Equal([(BlockState.Blocked, 10m)], await LotStockAsync(run, blocked.LabelId));

        Task<InventoryLotTraceResultV1> ReleaseAsync(ReleaseInventoryLotTraceHoldV1 request, string key, string? actor) =>
            LotTraceSessionAsync(run, supply, session => session.ReleaseAsync(request, TraceMetadata(run, key, actor)));

        async Task<(FutureSupplyIds, InventoryGoodsReceiptRequestV1)> ReceivedAsync(BlockState block)
        {
            var seed = await SeedGoodsReceiptPurchaseOrderAsync(run);
            var ids = new FutureSupplyIds(seed.OrderId, seed.LineId, GoodsReceiptUnit, GoodsReceiptProduct, Guid.NewGuid(), Guid.NewGuid());
            return (ids, await ReceiveTracedAsync(run, seed, ids, "DE", "S235JR", Control, block));
        }
    }

    [SqlServerFact]
    public async Task Origin_and_declaration_are_read_from_the_source_through_slitting_and_production()
    {
        await using var run = await Run.StartAsync();
        var supply = new FutureSupplyIds(Guid.NewGuid(), Guid.NewGuid(), GoodsReceiptUnit, GoodsReceiptProduct, Guid.NewGuid(), Guid.NewGuid());
        var (goods, made, _) = await OrderOfBoughtGoodsAsync(run, 6000m);
        var other = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "1000", ProductionGoods);
        var (left, right) = (Guid.NewGuid(), Guid.NewGuid());
        await RepackFirstFxAsync(run, InventoryLabelTransformationKindV1.Split, [goods.LabelId], [(left, 1000m), (right, 3000m)]);
        await TraceAsync(run, supply, new(CompanyA, goods.LotId, "0", "TR", "S235JR", null, "SENTETIK belge"), "first");

        // What was made and slit before the facts came reads them too, and a correction as well.
        Assert.Equal([("TR", "S235JR", goods.AcceptanceId)], await SourcesAsync(made.LabelId));
        Assert.Equal([("TR", "S235JR", goods.AcceptanceId)], await SourcesAsync(left));
        await TraceAsync(run, supply, new(CompanyA, goods.LotId, "1", "IT", "S235JR", null, "SENTETIK mense duzeltildi"), "second");
        Assert.Equal([("IT", "S235JR", goods.AcceptanceId)], await SourcesAsync(made.LabelId));

        // Two lots never share a label, so neither do two origins.
        await TraceAsync(run, supply, new(CompanyA, other.LotId, "0", "DE", "S355J2", null, "SENTETIK belge"), "other");
        Assert.Equal((400, InventoryLabelGenealogyCodesV1.ValidationFailed), await RefusedAsync(() => RepackFirstFxAsync(run, InventoryLabelTransformationKindV1.Merge,
            [left, other.LabelId], [(Guid.NewGuid(), 2000m)])));

        // A later doubt holds what is still here of the lot, the slit roll, and no other lot.
        await TraceAsync(run, supply, new(CompanyA, other.LotId, "1", "DE", "S355J2", Control, "SENTETIK supheli beyan"), "doubt");
        Assert.Equal([(BlockState.Free, 3000m)], await LotStockAsync(run, right));
        await TraceAsync(run, supply, new(CompanyA, goods.LotId, "2", "IT", "S235JR", Control, "SENTETIK supheli beyan"), "doubt-goods");
        Assert.Equal([(BlockState.Blocked, 3000m)], await LotStockAsync(run, right));
        Assert.Equal((409, Codes.Hold), await RefusedAsync(() => RepackFirstFxAsync(run, InventoryLabelTransformationKindV1.Split, [right], [(Guid.NewGuid(), 1000m), (Guid.NewGuid(), 2000m)])));

        async Task<IReadOnlyList<(string?, string?, Guid?)>> SourcesAsync(Guid labelId)
        {
            await using var owner = run.Store(CompanyA);
            var trace = await owner.Store.ReadLabelAsync(labelId);
            Assert.True(trace!.Complete);
            return [.. trace.Sources.Select(source => (source.OriginCountryCode, source.DeclaredQuality, source.AcceptanceId))];
        }
    }

    /// <summary>Ten were bought for two reservations in an order the receiver chose; the first gives its reservation up and four go back.</summary>
    [SqlServerFact]
    public async Task Only_what_is_left_of_a_waiting_lot_is_linked_and_a_reservation_given_up_meanwhile_does_not_stop_it()
    {
        await using var run = await Run.StartAsync();
        var seed = await SeedGoodsReceiptPurchaseOrderAsync(run);
        var supply = new FutureSupplyIds(seed.OrderId, seed.LineId, GoodsReceiptUnit, GoodsReceiptProduct, Guid.NewGuid(), Guid.NewGuid());
        await SeedReceiptFutureAllocationAsync(run, supply, 2m);
        var givenUp = await WaitingIdAsync(2m);
        await SeedReceiptFutureAllocationAsync(run, supply, 8m);
        var kept = await WaitingIdAsync(8m);
        var goods = await ReceiveTracedAsync(run, seed, supply, null, "S235JR", Documents, allocationOrder: [givenUp, kept]);
        var audit = new AuditEventCollector();
        await using (var writing = run.Context(CompanyA, new AuditSaveChangesInterceptor(audit, Company(CompanyA))))
            await ReceiptFutureWriter(writing, supply, audit).ReleaseAsync(givenUp, new("1", null, "manual-release", "SENTETIK vazgecildi"),
                ReceiptMetadata(run, "SENTETIK-vazgec", "SENTETIK-vazgec"), new ReceiptPrelockFence());
        await using (var scope = run.Store(CompanyA))
        {
            var stored = (await scope.Store.FindLabelAsync(goods.LabelId))!;
            await scope.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.SupplierReturnExit, new StockSourceReference("SENTETIK-iade", Guid.NewGuid()),
                new StockMovementLine(Position(CompanyA, goods.LocationId, stored, BlockState.Blocked), StockDirection.Out, Kilograms.Positive(4m))), Metadata(run));
        }

        var done = await TraceAsync(run, supply, new(CompanyA, goods.LotId, "1", "TR", "S235JR", null, "SENTETIK belge geldi"), "complete");

        var linked = Assert.Single(Assert.Single(done.FutureSupply!).Conversions);
        Assert.Equal((kept, "Converted", "6", "6"), (linked.FutureAllocationId, linked.Outcome, linked.Quantity, linked.PhysicalQuantityKg));
        await using var context = run.Context(CompanyA);
        Assert.Equal(2m, (await context.FutureSupplyAllocations.AsNoTracking().SingleAsync(row => row.Id == kept)).RemainingQuantity);

        async Task<Guid> WaitingIdAsync(decimal quantity)
        {
            await using var read = run.Context(CompanyA);
            return (await read.FutureSupplyAllocations.AsNoTracking().SingleAsync(row => row.PurchaseOrderLineId == seed.LineId && row.RemainingQuantity == quantity)).Id;
        }
    }

    /// <summary>400 kg of one label: 250 kg came back from a customer and wait for a decision, 150 kg are free, and the lot is held.</summary>
    [SqlServerFact]
    public async Task The_end_of_a_lots_wait_frees_the_rest_of_the_label_and_leaves_a_customers_return_to_its_decision()
    {
        foreach (var hold in new[] { Documents, Control })
        {
            await using var run = await Run.StartAsync();
            var (label, returned) = await HeldWithReturnAsync(run, hold);

            await EndWaitAsync(run, hold, "2");
            Assert.Equal((150m, 250m), await FreeAndBlockedAsync(run, label.LabelId));
            Assert.Equal(15, await run.ScalarAsync<int>("SELECT PieceCount FROM inventory.Balances WHERE LabelId = @id AND Block = @block",
                ("@id", label.LabelId), ("@block", (int)BlockState.Free)));

            await DecideReturnAsync(run, returned, new(Guid.NewGuid(), "1", "250", "0", "SENTETIK kabul", 25, 0), Decider(run));
            Assert.Equal((400m, 0m), await FreeAndBlockedAsync(run, label.LabelId));
        }
    }

    [SqlServerFact]
    public async Task A_return_decided_while_its_lot_waits_hears_of_the_wait_and_is_accepted_after_it()
    {
        foreach (var hold in new[] { Documents, Control })
        {
            await using var run = await Run.StartAsync();
            var (label, returned) = await HeldWithReturnAsync(run, hold);

            Assert.Equal((409, Codes.Hold), await DecisionRefusalAsync(run, returned, new(Guid.NewGuid(), "1", "200", "50", "SENTETIK kabul", 20, 5), Decider(run)));
            // What is rejected becomes no free stock, so it does not have to wait.
            await DecideReturnAsync(run, returned, new(Guid.NewGuid(), "1", "0", "50", "SENTETIK ret", 0, 5), Decider(run));
            Assert.Equal((0m, 400m), await FreeAndBlockedAsync(run, label.LabelId));

            await EndWaitAsync(run, hold, "2");
            Assert.Equal((150m, 250m), await FreeAndBlockedAsync(run, label.LabelId));
            await DecideReturnAsync(run, returned, new(Guid.NewGuid(), "2", "200", "0", "SENTETIK kabul", 20, 0), Decider(run));
            Assert.Equal((350m, 50m), await FreeAndBlockedAsync(run, label.LabelId));
        }
    }

    [SqlServerFact]
    public async Task Goods_of_a_waiting_lot_are_neither_sent_nor_used_nor_freed_by_another_movement()
    {
        await using var run = await Run.StartAsync();
        var label = await SeedPieceSourceAsync(run, "SYN-TRACE-WAIT", 400m, 40, 30m);
        await HoldAsync(run, Documents);
        await using (var scope = run.Store(CompanyA))
        {
            var stored = (await scope.Store.FindLabelAsync(label.LabelId))!;
            var location = await run.LocationOfAsync(CompanyA);
            var (held, free) = (Position(CompanyA, location, stored, BlockState.Blocked), Position(CompanyA, location, stored, BlockState.Free));
            StockMovementLine Line(StockPosition position, StockDirection direction) => new(position, direction, Kilograms.Positive(10m), PieceCount.Of(1));
            foreach (var movement in new[]
            {
                Movement(CompanyA, StockMovementKind.Release, new StockSourceReference("SENTETIK-serbest", Guid.NewGuid()), Line(held, StockDirection.Out), Line(free, StockDirection.In)),
                Movement(CompanyA, StockMovementKind.TransferDispatch, new StockSourceReference("SENTETIK-sevk", Guid.NewGuid()), Line(held, StockDirection.Out)),
            })
                Assert.Equal(Codes.Hold, (await Assert.ThrowsAsync<InventoryStoreException>(() => scope.Store.RecordMovementAsync(movement, Metadata(run)))).Code);
            // Blocked goods are no material at all: such a movement cannot even be written down.
            Assert.Throws<InventoryRuleException>(() => Movement(CompanyA, StockMovementKind.Issue, new StockSourceReference("SENTETIK-tuketim", Guid.NewGuid()),
                Line(held, StockDirection.Out)));
        }

        Assert.Equal((0m, 400m), await FreeAndBlockedAsync(run, label.LabelId));
        await EndWaitAsync(run, Documents, "1");
        Assert.Equal((400m, 0m), await FreeAndBlockedAsync(run, label.LabelId));
    }

    private static async Task<(PhysicalSource Label, Guid CustomerReturnId)> HeldWithReturnAsync(Run run, string hold)
    {
        var label = await SeedPieceSourceAsync(run, "SYN-TRACE-RETURN", 400m, 40, 30m);
        var allocation = AllocationRequest(label, "250") with { PieceCount = 25 };
        await using (var scope = run.Store(CompanyA)) await scope.Store.CreateAsync(allocation, AllocationMetadata(run));
        var (shipmentId, instructionId) = (Guid.NewGuid(), Guid.NewGuid());
        await ShipPiecesAsync(run, await CurrentAsync(run, label), allocation.AllocationId, shipmentId, "250", 25, instructionId: instructionId);
        var request = new InventoryCustomerReturnRequestV1(CompanyA, Guid.NewGuid(), shipmentId, instructionId, Guid.NewGuid(), "250", At.AddMinutes(1), 25);
        await CommitReturnAsync(run, request, AllocationMetadata(run) with { ActorId = "SENTETIK-depocu" });
        Assert.Equal((150m, 250m), await FreeAndBlockedAsync(run, label.LabelId));
        await TraceAsync(run, AnySupply(), new(CompanyA, LotA, "0", "TR", "S235JR", null, "SENTETIK belge"), "facts");
        await HoldAsync(run, hold, "1");
        Assert.Equal((0m, 400m), await FreeAndBlockedAsync(run, label.LabelId));
        return (label, request.CustomerReturnId);
    }

    private static Task<InventoryLotTraceResultV1> HoldAsync(Run run, string hold, string version = "0") =>
        TraceAsync(run, AnySupply(), new(CompanyA, LotA, version, "TR", "S235JR", hold, "SENTETIK bekletme"), "hold");

    private static Task<InventoryLotTraceResultV1> EndWaitAsync(Run run, string hold, string version) => hold == Control
        ? LotTraceSessionAsync(run, AnySupply(), session => session.ReleaseAsync(new(CompanyA, LotA, version, "SENTETIK kontrol uygun"),
            TraceMetadata(run, "end", "SENTETIK-controller")))
        : TraceAsync(run, AnySupply(), new(CompanyA, LotA, version, "TR", "S235JR", null, "SENTETIK belge geldi"), "end");

    private static InventoryCommandMetadata Decider(Run run) => AllocationMetadata(run) with { ActorId = "SENTETIK-ikinci-kisi" };

    private static FutureSupplyIds AnySupply() => new(Guid.NewGuid(), Guid.NewGuid(), GoodsReceiptUnit, GoodsReceiptProduct, Guid.NewGuid(), Guid.NewGuid());

    private static async Task<InventoryGoodsReceiptRequestV1> ReceiveTracedAsync(Run run, GoodsReceiptAcceptanceSeed seed, FutureSupplyIds supply, string? origin,
        string? quality, string? hold, BlockState block = BlockState.Free, IReadOnlyList<Guid>? allocationOrder = null)
    {
        var receipt = Receipt(seed, Guid.NewGuid(), "10", await run.LocationOfAsync(CompanyA)) with
        { InitialBlock = block, OriginCountryCode = origin, DeclaredQuality = quality, TraceHold = hold };
        var key = $"SENTETIK-trace-receipt-{receipt.AcceptanceId:N}";
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (DbTransaction)await connection.BeginTransactionAsync();
        await using var purchase = await PurchaseAcceptanceParticipant.EnlistAsync(connection, transaction, CompanyA);
        await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(connection, transaction, CompanyA, GoodsReceiptSettings(run));
        var accepted = await purchase.StageAsync(GoodsReceiptPurchaseRequest(seed, receipt.AcceptanceId, "10"), GoodsReceiptPurchaseEnvelope(run, key, run.Correlation));
        receipt = receipt with { PurchaseOrderVersionAfter = accepted.PurchaseOrderVersion };
        var stored = await inventory.StageAsync(receipt, ReceiptMetadata(run, key, run.Correlation));
        await using var session = await TraceSupply(supply).EnlistAsync(connection, transaction);
        var conversion = await session.ConvertAsync(new(CompanyA, receipt.AcceptanceId, seed.OrderId, seed.LineId, stored.PurchaseUnitId, stored.ProductId,
            stored.ProductVersion, stored.LabelId, "10", stored.QuantityKg, false, allocationOrder), ReceiptMetadata(run, key, run.Correlation));
        Assert.Empty(conversion.Conversions);
        await transaction.CommitAsync();
        return receipt;
    }

    private static InventoryGoodsReceiptFutureSupplyPort TraceSupply(FutureSupplyIds supply) => new(Company(CompanyA),
        new PurchaseLineSerializationLockHostBinder(Company(CompanyA)), new ReceiptPrelockDemand(supply), new ReceiptPrelockKilograms(), TimeProvider.System);

    private static Task<InventoryLotTraceResultV1> TraceAsync(Run run, FutureSupplyIds supply, SetInventoryLotTraceV1 request, string key) =>
        LotTraceSessionAsync(run, supply, session => session.SetAsync(request, TraceMetadata(run, key)));

    private static InventoryCommandMetadata TraceMetadata(Run run, string key, string? actor = null) =>
        ReceiptMetadata(run, $"SENTETIK-trace-{key}", run.Correlation) is var metadata && actor is not null ? metadata with { ActorId = actor } : metadata;

    private static async Task<InventoryLotTraceResultV1> LotTraceSessionAsync(Run run, FutureSupplyIds supply,
        Func<IInventoryLotTraceSessionV1, Task<InventoryLotTraceResultV1>> command)
    {
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (DbTransaction)await connection.BeginTransactionAsync();
        await using var session = await new InventoryLotTracePort(Company(CompanyA), GoodsReceiptSettings(run), TraceSupply(supply), TimeProvider.System)
            .EnlistAsync(connection, transaction);
        var result = await command(session);
        await transaction.CommitAsync();
        return result;
    }

    private static async Task<IReadOnlyList<(BlockState, decimal)>> LotStockAsync(Run run, Guid labelId)
    {
        await using var context = run.Context(CompanyA);
        return [.. (await context.Balances.AsNoTracking().Where(row => row.LabelId == labelId && row.QuantityKg > 0m).OrderBy(row => row.Block).ToListAsync())
            .Select(row => ((BlockState)row.Block, row.QuantityKg))];
    }

    private static async Task<(int, string)> RefusedAsync(Func<Task> work) => await Record.ExceptionAsync(work) switch
    {
        InventoryLotTraceException refused => (refused.Status, refused.Code),
        InventoryLabelGenealogyException refused => (refused.Status, refused.Code),
        var other => throw new InvalidOperationException("Another answer than a refusal.", other),
    };
}
