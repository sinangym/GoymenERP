using System.Text.Json;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SendBackCodes = GoymenERP.Modules.Inventory.Application.InventoryCustomerReturnSendBackCodesV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SAT-D546 on real SQL: 400 kg, 40 pieces at 30 TL came back and part of them is sent back to the customer. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Rejected_goods_go_back_in_parts_at_their_own_cost_and_a_cancelled_sending_returns_them_blocked()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddCustomerReturnSendBacks().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var (label, returned, _) = await ReturnedGoodsAsync(run, "SYN-SEND-BACK");
        await CostedLabelAsync(run, await run.LocationOfAsync(CompanyA), 100m, 50m, 10m);
        Assert.Equal(34m, await AverageAsync(run)); // (400 kg x 30 + 100 kg x 50) / 500
        var actor = AllocationMetadata(run);
        InventoryCustomerReturnSendBackRequestV1 Send(string kilograms, int? pieces) =>
            new(CompanyA, Guid.NewGuid(), returned, Guid.NewGuid(), kilograms, At.AddMinutes(9), pieces);

        Assert.Equal((409, SendBackCodes.NotRejected), await SendRefusalAsync(run, Send("10", 1)));
        await DecideReturnAsync(run, returned, new(Guid.NewGuid(), "1", "200", "200", "SENTETIK yarısı ret", 20, 20),
            actor with { ActorId = "SENTETIK-ikinci-kisi" });
        Assert.Equal((409, SendBackCodes.ExceedsRejected), await SendRefusalAsync(run, Send("201", 20)));
        Assert.Equal((400, SendBackCodes.QuantityInvalid), await SendRefusalAsync(run, Send("120", null)));
        Assert.Equal((404, SendBackCodes.InvalidReference), await SendRefusalAsync(run, Send("120", 12) with { CustomerReturnId = Guid.NewGuid() }));
        Assert.Equal((404, SendBackCodes.InvalidReference), await SendRefusalAsync(run, Send("120", 12) with { CompanyId = CompanyB }));

        var first = Send("120", 12);
        var key = Fresh(actor);
        await SendAsync(run, first, key, commit: false);
        Assert.Equal((200m, 200m), await FreeAndBlockedAsync(run, label.LabelId));
        var sent = await SendAsync(run, first, key);
        Assert.Equal((false, "120", 12, "80", 8), (sent.IsReplay, sent.QuantityKg, sent.PieceCount, sent.RemainingRejectedKg, sent.RemainingRejectedPieces));
        Assert.True((await SendAsync(run, first, key)).IsReplay);
        Assert.Equal((409, SendBackCodes.IdempotencyConflict), await SendRefusalAsync(run, first with { InventoryMovementId = Guid.NewGuid() }));
        // The free half never moved; the goods left with the 30 TL they came back with, not with the average.
        Assert.Equal((200m, 80m), await FreeAndBlockedAsync(run, label.LabelId));
        Assert.Equal((30m, 3600m), await SentCostAsync(run, sent.OutboxMessageId));
        Assert.Equal(35.2632m, await AverageAsync(run)); // (17.000 - 3.600) / 380

        var second = Send("80", 8);
        await SendAsync(run, second, Fresh(actor));
        Assert.Equal((200m, 0m), await FreeAndBlockedAsync(run, label.LabelId));
        Assert.Equal((409, SendBackCodes.NotRejected), await SendRefusalAsync(run, Send("1", 1)));
        Assert.Empty((await OpenReturnsAsync(run, CompanyA)).Items);

        // The second dispatch is cancelled once: its goods are rejected, blocked goods again, at the same cost.
        var cancel = new InventoryCustomerReturnSendBackCancellationRequestV1(CompanyA, second.SendBackId, Guid.NewGuid(), At.AddMinutes(10));
        var cancelKey = Fresh(actor);
        var cancelled = await CancelSendAsync(run, cancel, cancelKey);
        Assert.Equal(("80", "80", 8), (cancelled.QuantityKg, cancelled.RemainingRejectedKg, cancelled.RemainingRejectedPieces));
        Assert.True((await CancelSendAsync(run, cancel, cancelKey)).IsReplay);
        Assert.Equal((200m, 80m), await FreeAndBlockedAsync(run, label.LabelId));
        Assert.Equal((30m, 2400m), await SentCostAsync(run, cancelled.OutboxMessageId));
        Assert.Equal(SendBackCodes.AlreadyCancelled, (await Assert.ThrowsAsync<InventoryCustomerReturnSendBackException>(() =>
            CancelSendAsync(run, cancel with { InventoryMovementId = Guid.NewGuid() }, Fresh(actor)))).Code);
        Assert.Equal(SendBackCodes.InvalidReference, (await Assert.ThrowsAsync<InventoryCustomerReturnSendBackException>(() =>
            CancelSendAsync(run, cancel with { SendBackId = Guid.NewGuid() }, Fresh(actor)))).Code);

        // Neither a sale nor a second return came of it, and the readers of the label still agree with its stock.
        Assert.Equal((1, 1), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Kind = 2"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Kind = 5")));
        await using (var context = run.Context(CompanyA))
        {
            var disposition = await InventoryLabelDispositionReader.ReadAsync(context, CompanyA, label.LabelId, CancellationToken.None);
            Assert.Equal((400m, 280m, 80m), (disposition.ShippedKg, disposition.CustomerReturnedKg, disposition.BlockedKg));
            var lineage = await InventoryCostLineageReader.ReadAsync(context, CompanyA, Product, label.LabelId, CancellationToken.None);
            Assert.Equal((InventoryCostLineageOutcome.Value, 280m), (lineage.Outcome, lineage.CustomerReturnedKg!.Round(3)));
        }

        // Two sendings and one cancellation reach Accounting and wait there.
        await AssertAccountingKeepsStockEventsAsync(run,
            (InventoryCustomerReturnSendBackContractV1.RecordedEventType, AccountingStockEventHoldV1.ReturnSendBackPending),
            (InventoryCustomerReturnSendBackContractV1.RecordedEventType, AccountingStockEventHoldV1.ReturnSendBackPending),
            (InventoryCustomerReturnSendBackContractV1.CancelledEventType, AccountingStockEventHoldV1.ReturnSendBackPending));
        Assert.Equal(52727, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    [SqlServerFact]
    public async Task Goods_sent_back_may_come_back_again_and_that_sending_can_then_no_longer_be_cancelled()
    {
        await using var run = await Run.StartAsync();
        var (label, returned, receiver) = await ReturnedGoodsAsync(run, "SYN-SEND-AGAIN");
        await DecideReturnAsync(run, returned, new(Guid.NewGuid(), "1", "0", "400", "SENTETIK ret", 0, 40),
            Fresh(receiver) with { ActorId = "SENTETIK-ikinci-kisi" });
        var stock = await ReturnStockAsync(run, returned);
        var instruction = await run.ScalarAsync<Guid>("SELECT SourceLineId FROM inventory.Movements WHERE Kind = 2");
        InventoryCustomerReturnRequestV1 Again() => new(CompanyA, Guid.NewGuid(), stock.SourceShipmentId, instruction, Guid.NewGuid(), "400",
            At.AddMinutes(12), 40);
        Assert.Equal(InventoryCustomerReturnCodesV1.ReturnExceedsShipment, (await Assert.ThrowsAsync<InventoryCustomerReturnException>(() =>
            CommitReturnAsync(run, Again(), Fresh(receiver)))).Code);

        var send = new InventoryCustomerReturnSendBackRequestV1(CompanyA, Guid.NewGuid(), returned, Guid.NewGuid(), "400", At.AddMinutes(9), 40);
        await SendAsync(run, send, Fresh(receiver));
        // The label is empty; its only cost left with the goods and nothing stays behind.
        Assert.Equal((0m, 0m), await FreeAndBlockedAsync(run, label.LabelId));
        Assert.Equal(0m, await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.AverageCostLedger"));
        var again = Again();
        await CommitReturnAsync(run, again, Fresh(receiver));
        Assert.Equal((0m, 400m), await FreeAndBlockedAsync(run, label.LabelId));
        Assert.Equal("400", (await ReturnStockAsync(run, again.CustomerReturnId)).WaitingKg);
        Assert.Equal(SendBackCodes.ReturnedAgain, (await Assert.ThrowsAsync<InventoryCustomerReturnSendBackException>(() => CancelSendAsync(run,
            new(CompanyA, send.SendBackId, Guid.NewGuid(), At.AddMinutes(13)), Fresh(receiver)))).Code);
    }

    [SqlServerFact]
    public async Task Goods_sent_back_leave_at_the_average_when_the_stock_no_longer_holds_their_value()
    {
        await using var run = await Run.StartAsync();
        var (_, returned, receiver) = await ReturnedGoodsAsync(run, "SYN-SEND-VALUE");
        var location = await run.LocationOfAsync(CompanyA);
        var other = await CostedLabelAsync(run, location, 100m, 10m, 5m);
        await DecideReturnAsync(run, returned, new(Guid.NewGuid(), "1", "0", "400", "SENTETIK ret", 0, 40),
            Fresh(receiver) with { ActorId = "SENTETIK-ikinci-kisi" });
        // (12.000 + 1.000) / 500 = 26; the other 100 kg leave at 26 and 10.400 TL stay for 400 kg that came back with 12.000.
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Issue, new StockSourceReference("SENTETIK-cikis", Guid.NewGuid()),
                Out(Position(CompanyA, location, other, BlockState.Free), 100m)), Fresh(receiver));
        }

        var sent = await SendAsync(run, new(CompanyA, Guid.NewGuid(), returned, Guid.NewGuid(), "400", At.AddMinutes(9), 40), Fresh(receiver));
        Assert.Equal((26m, 10400m), await SentCostAsync(run, sent.OutboxMessageId));
        Assert.Equal(0m, await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.AverageCostLedger"));
    }

    private static async Task<InventoryCustomerReturnSendBackResultV1> SendAsync(Run run, InventoryCustomerReturnSendBackRequestV1 request,
        InventoryCommandMetadata metadata, bool commit = true)
    {
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var participant = await InventoryCustomerReturnSendBackParticipant.EnlistAsync(connection, transaction, request.CompanyId,
            Settings(run, request.CompanyId));
        var result = await participant.StageAsync(request, metadata);
        if (commit) await transaction.CommitAsync(); else await transaction.RollbackAsync();
        return result;
    }

    private static async Task<(int Status, string Code)> SendRefusalAsync(Run run, InventoryCustomerReturnSendBackRequestV1 request)
    {
        var refused = await Assert.ThrowsAsync<InventoryCustomerReturnSendBackException>(() => SendAsync(run, request, Fresh(AllocationMetadata(run))));
        return (refused.Status, refused.Code);
    }

    private static async Task<InventoryCustomerReturnSendBackResultV1> CancelSendAsync(Run run,
        InventoryCustomerReturnSendBackCancellationRequestV1 request, InventoryCommandMetadata metadata)
    {
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var participant = await InventoryCustomerReturnSendBackParticipant.EnlistAsync(connection, transaction, CompanyA,
            Settings(run, CompanyA));
        var result = await participant.CancelAsync(request, metadata);
        await transaction.CommitAsync();
        return result;
    }

    private static Task<decimal> AverageAsync(Run run) => run.ScalarAsync<decimal>("SELECT AverageCostPerKg FROM inventory.AverageCostLedger");

    private static async Task<(decimal? Unit, decimal? Amount)> SentCostAsync(Run run, Guid eventId)
    {
        var payload = JsonSerializer.Deserialize<InventoryCustomerReturnSendBackRecordedV1>(await run.ScalarAsync<string>(
            "SELECT PayloadJson FROM inventory.OutboxMessages WHERE Id = @id", ("@id", eventId)), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.False(string.IsNullOrWhiteSpace(payload.RecordedBy));
        return (payload.TlUnitCostPerKg, payload.TlAmount);
    }
}
