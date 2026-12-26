using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using ReturnCodes = GoymenERP.Modules.Inventory.Application.InventoryCustomerReturnStockCodesV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SAT-D546 on real SQL: 400 kg, 40 pieces were sold and came back. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Returned_goods_enter_blocked_and_only_a_second_person_frees_the_accepted_part()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddCustomerReturnStocks().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var (label, returned, receiver) = await ReturnedGoodsAsync(run, "SYN-RETURN-BLOCK", requestedBy: "SENTETIK-iade-isteyen");
        var before = await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances");
        Assert.Equal((0m, 400m), await FreeAndBlockedAsync(run, label.LabelId));
        Assert.Equal(("400", "0", "0", "1"), Figures(await ReturnStockAsync(run, returned)));

        var second = AllocationMetadata(run) with { ActorId = "SENTETIK-ikinci-kisi" };
        DecideInventoryCustomerReturnStockV1 Decision(string version, string acceptedKg, int accepted, string rejectedKg, int rejected) =>
            new(Guid.NewGuid(), version, acceptedKg, rejectedKg, "SENTETIK muayene", accepted, rejected);
        var part = Decision("1", "250", 25, "50", 5);
        Assert.Equal((409, ReturnCodes.SelfApproval), await DecisionRefusalAsync(run, returned, part, Fresh(receiver)));
        Assert.Equal((409, ReturnCodes.SelfApproval), await DecisionRefusalAsync(run, returned, part,
            Fresh(second) with { ActorId = "SENTETIK-iade-isteyen" }));
        Assert.Equal((404, ReturnCodes.NotFound), await DecisionRefusalAsync(run, returned, part, Fresh(second), CompanyB));
        Assert.Equal((409, ReturnCodes.VersionConflict), await DecisionRefusalAsync(run, returned, part with { ExpectedVersion = "2" }, Fresh(second)));
        Assert.Equal((409, ReturnCodes.ExceedsWaiting), await DecisionRefusalAsync(run, returned, Decision("1", "401", 40, "0", 0), Fresh(second)));
        Assert.Equal((400, ReturnCodes.ValidationFailed), await DecisionRefusalAsync(run, returned, part with { AcceptedPieces = null }, Fresh(second)));
        Assert.Equal((400, ReturnCodes.ValidationFailed), await DecisionRefusalAsync(run, returned, part with { Reason = " " }, Fresh(second)));
        Assert.Equal((0m, 400m), await FreeAndBlockedAsync(run, label.LabelId));

        var decided = await DecideReturnAsync(run, returned, part, second);
        Assert.Equal((false, ("100", "250", "50", "2")), (decided.IsReplay, Figures(decided.Stock)));
        var replay = await DecideReturnAsync(run, returned, part, second with { CorrelationId = "SENTETIK-tekrar" });
        Assert.Equal((true, second.CorrelationId, "2"), (replay.IsReplay, replay.OriginalCorrelationId, replay.Stock.Version));
        Assert.Equal((409, ReturnCodes.IdempotencyConflict), await DecisionRefusalAsync(run, returned, part with { Reason = "SENTETIK başka" }, second));
        Assert.Equal((250m, 150m), await FreeAndBlockedAsync(run, label.LabelId));
        Assert.Equal(before, await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances"));

        // The rest is accepted: 50 kg stay blocked for the customer, and the return stays open until they are sent back.
        var last = await DecideReturnAsync(run, returned, Decision("2", "100", 10, "0", 0), Fresh(second));
        Assert.Equal((("0", "350", "50", "3"), "50", 5, 2), (Figures(last.Stock), last.Stock.RemainingRejectedKg,
            last.Stock.RemainingRejectedPieces, last.Stock.Decisions.Count));
        Assert.Equal((409, ReturnCodes.ExceedsWaiting), await DecisionRefusalAsync(run, returned, Decision("3", "50", 5, "0", 0), Fresh(second)));
        Assert.Equal((350m, 50m), await FreeAndBlockedAsync(run, label.LabelId));
        Assert.Equal((1, 0), ((await OpenReturnsAsync(run, CompanyA)).Items.Count, (await OpenReturnsAsync(run, CompanyB)).Items.Count));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = 'inventory.customer-return-stock.decided.v1'"));
        await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync("UPDATE inventory.CustomerReturnStocks SET AcceptedKg = 400"));
        await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync("UPDATE inventory.CustomerReturnStockDecisions SET DecidedBy = ReceivedBy"));
        Assert.Equal(52724, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    [SqlServerFact]
    public async Task Returned_goods_that_were_not_accepted_leave_by_no_other_command_and_a_count_only_corrects_them()
    {
        await using var run = await Run.StartAsync();
        var (label, returned, receiver) = await ReturnedGoodsAsync(run, "SYN-RETURN-HELD");
        var second = AllocationMetadata(run) with { ActorId = "SENTETIK-ikinci-kisi" };
        await RefuseEveryWayOutAsync(run, label, receiver);
        await DecideReturnAsync(run, returned, new(Guid.NewGuid(), "1", "0", "400", "SENTETIK ret", 0, 40), second);
        await RefuseEveryWayOutAsync(run, label, receiver);
        Assert.Equal((0m, 400m), await FreeAndBlockedAsync(run, label.LabelId));

        var count = new RecordInventoryStockCountV1(Guid.NewGuid(), label.LabelId, (await CurrentAsync(run, label)).LabelVersion.ToString(),
            "390", At.AddMinutes(5), "SENTETIK sayım", 40);
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.RecordStockCountAsync(count, Fresh(receiver), NoFence);
            await scope.Store.DecideStockCountAsync(count.CountId, new(InventoryStockCountDecisionKindV1.Approve, "SENTETIK sayım doğru"),
                Fresh(second), NoFence);
        }

        Assert.Equal((0m, 390m), await FreeAndBlockedAsync(run, label.LabelId));
        await RefuseEveryWayOutAsync(run, label, receiver);
    }

    [SqlServerFact]
    public async Task Two_decisions_at_once_free_the_returned_goods_once()
    {
        await using var run = await Run.StartAsync();
        var (label, returned, _) = await ReturnedGoodsAsync(run, "SYN-RETURN-RACE");
        var second = AllocationMetadata(run) with { ActorId = "SENTETIK-ikinci-kisi" };
        async Task<string> TryAsync()
        {
            try
            {
                await DecideReturnAsync(run, returned, new(Guid.NewGuid(), "1", "400", "0", "SENTETIK kabul", 40, 0), Fresh(second));
                return "decided";
            }
            catch (InventoryCustomerReturnStockException exception)
            {
                Assert.Equal(409, exception.Status);
                return exception.Code;
            }
        }

        var answers = await Task.WhenAll(TryAsync(), TryAsync());
        Assert.Single(answers, "decided");
        Assert.Contains(answers.Single(answer => answer != "decided"), new[] { ReturnCodes.VersionConflict, ReturnCodes.ConcurrentChange });
        Assert.Equal((400m, 0m), await FreeAndBlockedAsync(run, label.LabelId));
        Assert.Empty((await OpenReturnsAsync(run, CompanyA)).Items);
    }

    private static async Task RefuseEveryWayOutAsync(Run run, PhysicalSource label, InventoryCommandMetadata actor)
    {
        var current = await CurrentAsync(run, label);
        await using (var scope = run.Store(CompanyA))
        {
            var stored = (await scope.Store.FindLabelAsync(label.LabelId))!;
            var location = await run.LocationOfAsync(CompanyA);
            var held = Position(CompanyA, location, stored, BlockState.Blocked);
            foreach (var kind in new[] { StockMovementKind.TransferDispatch, StockMovementKind.SupplierReturnExit, StockMovementKind.Scrap })
            {
                var refused = await Assert.ThrowsAsync<InventoryStoreException>(() => scope.Store.RecordMovementAsync(Movement(CompanyA, kind,
                    new StockSourceReference("SENTETIK-cikis", Guid.NewGuid()),
                    new StockMovementLine(held, StockDirection.Out, Kilograms.Positive(10m), PieceCount.Of(1))), Fresh(actor)));
                Assert.Equal(ReturnCodes.Held, refused.Code);
            }

            // Another block movement cannot free them either.
            var free = Position(CompanyA, location, stored, BlockState.Free);
            Assert.Equal(ReturnCodes.Held, (await Assert.ThrowsAsync<InventoryStoreException>(() => scope.Store.RecordMovementAsync(
                Movement(CompanyA, StockMovementKind.Release, new StockSourceReference("SENTETIK-serbest", Guid.NewGuid()),
                    new StockMovementLine(held, StockDirection.Out, Kilograms.Positive(10m), PieceCount.Of(1)),
                    new StockMovementLine(free, StockDirection.In, Kilograms.Positive(10m), PieceCount.Of(1))), Fresh(actor)))).Code);
        }

        await using (var scope = run.Store(CompanyA))
        {
            var scrap = await Assert.ThrowsAsync<InventoryStockScrapException>(() => scope.Store.RecordStockScrapAsync(new(Guid.NewGuid(),
                label.LabelId, current.LabelVersion.ToString(), "10", At.AddMinutes(4), "SENTETIK hurda", 1), Fresh(actor), NoFence));
            Assert.Equal((409, ReturnCodes.Held), (scrap.Status, scrap.Code));
        }

        await using (var scope = run.Store(CompanyA))
        {
            var kilograms = await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LabelId = @id", ("@id", label.LabelId));
            var split = await Assert.ThrowsAsync<InventoryLabelGenealogyException>(() => scope.Store.TransformAsync(new(Guid.NewGuid(),
                InventoryLabelTransformationKindV1.Split, [new(label.LabelId, current.LabelVersion.ToString())],
                [new(Guid.NewGuid(), "SYN-HELD-A", "100", 10), new(Guid.NewGuid(), "SYN-HELD-B", Kilograms.Of(kilograms - 100m).ToString(), 30)],
                At.AddMinutes(4), "SENTETIK bölme"), Fresh(actor)));
            Assert.Equal((409, ReturnCodes.Held), (split.Status, split.Code));
        }

        await using (var scope = run.Store(CompanyA))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => scope.Store.CreateAsync(
                AllocationRequest(current, "10") with { PieceCount = 1 }, Fresh(actor)));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE LabelId = @id AND Status = 1", ("@id", label.LabelId)));
    }

    /// <summary>The whole label is shipped to a customer and comes back.</summary>
    private static async Task<(PhysicalSource Label, Guid CustomerReturnId, InventoryCommandMetadata Receiver)> ReturnedGoodsAsync(Run run,
        string code, string? requestedBy = null)
    {
        var label = await SeedPieceSourceAsync(run, code, 400m, 40, 30m);
        var allocation = AllocationRequest(label, "400") with { PieceCount = 40 };
        await using (var scope = run.Store(CompanyA)) await scope.Store.CreateAsync(allocation, AllocationMetadata(run));
        var (shipmentId, instructionId) = (Guid.NewGuid(), Guid.NewGuid());
        await ShipPiecesAsync(run, await CurrentAsync(run, label), allocation.AllocationId, shipmentId, "400", 40, instructionId: instructionId);
        var request = new InventoryCustomerReturnRequestV1(CompanyA, Guid.NewGuid(), shipmentId, instructionId, Guid.NewGuid(), "400",
            At.AddMinutes(1), 40, requestedBy);
        var receiver = AllocationMetadata(run) with { ActorId = "SENTETIK-depocu" };
        await CommitReturnAsync(run, request, receiver);
        return (label, request.CustomerReturnId, receiver);
    }

    private static async Task<(decimal Free, decimal Blocked)> FreeAndBlockedAsync(Run run, Guid labelId)
    {
        Task<decimal> At(BlockState block) => run.ScalarAsync<decimal>(
            "SELECT COALESCE(SUM(QuantityKg), 0) FROM inventory.Balances WHERE LabelId = @id AND Block = @block", ("@id", labelId), ("@block", (int)block));
        return (await At(BlockState.Free), await At(BlockState.Blocked));
    }

    private static (string Waiting, string Accepted, string Rejected, string Version) Figures(InventoryCustomerReturnStockV1 stock) =>
        (stock.WaitingKg, stock.AcceptedKg, stock.RejectedKg, stock.Version);

    private static async Task<InventoryCustomerReturnStockV1> ReturnStockAsync(Run run, Guid customerReturnId)
    {
        await using var scope = run.Store(CompanyA);
        return (await scope.Store.ReadCustomerReturnStockAsync(customerReturnId))!;
    }

    private static async Task<InventoryOpenCustomerReturnStocksV1> OpenReturnsAsync(Run run, Guid company)
    {
        await using var scope = run.Store(company);
        return await scope.Store.ReadOpenCustomerReturnStocksAsync();
    }

    private static async Task<InventoryCustomerReturnStockResultV1> DecideReturnAsync(Run run, Guid customerReturnId,
        DecideInventoryCustomerReturnStockV1 decision, InventoryCommandMetadata metadata, Guid? company = null)
    {
        await using var scope = run.Store(company ?? CompanyA);
        return await scope.Store.DecideCustomerReturnStockAsync(customerReturnId, decision, metadata, NoFence);
    }

    private static async Task<(int Status, string Code)> DecisionRefusalAsync(Run run, Guid customerReturnId,
        DecideInventoryCustomerReturnStockV1 decision, InventoryCommandMetadata metadata, Guid? company = null)
    {
        var refused = await Assert.ThrowsAsync<InventoryCustomerReturnStockException>(() =>
            DecideReturnAsync(run, customerReturnId, decision, metadata, company));
        return (refused.Status, refused.Code);
    }
}
