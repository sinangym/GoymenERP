using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Returns;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class LogisticsCustomerReturnSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Refused_goods_leave_in_parts_replay_once_cancel_once_and_block_the_down_migration()
    {
        await using var run = await Run.StartAsync();
        var source = await run.CreateDeliveredSourceAsync(100m);
        await using var frame = run.DecisionFrame();
        var returnId = Guid.NewGuid();
        frame.User.Actor = "SYNTHETIC-requester";
        await frame.Service.RequestAsync(source.InstructionId, source.LineId,
            new(returnId, source.DeliveryId, "6", "40", "SYNTHETIC return", T0), ReturnMetadata("send-request"));
        frame.User.Actor = "safety-decider";

        var pending = await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(() =>
            frame.SendBacks.RecordAsync(returnId, SendBack("1"), ReturnMetadata("send-early")));
        Assert.Equal((409, CustomerReturnSendBackRuleCodesV1.ReturnNotRejected), (pending.Status, pending.Code));
        await frame.Service.RejectAsync(returnId, new("1", "SYNTHETIC reason", "SYNTHETIC rack", "SYNTHETIC keeper"),
            ReturnMetadata("send-reject"));

        var request = SendBack("25");
        var first = await frame.SendBacks.RecordAsync(returnId, request, ReturnMetadata("send-first"));
        var replay = await frame.SendBacks.RecordAsync(returnId, request, ReturnMetadata("send-first"));
        Assert.Equal((false, true, first.SendBack.SendBackId), (first.IsReplay, replay.IsReplay, replay.SendBack.SendBackId));
        var tooMuch = await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(() =>
            frame.SendBacks.RecordAsync(returnId, SendBack("15.001"), ReturnMetadata("send-too-much")));
        Assert.Equal(CustomerReturnSendBackRuleCodesV1.ExceedsRejected, tooMuch.Code);

        var cancel = new CancelCustomerReturnSendBackV1("1", "SYNTHETIC vehicle did not leave");
        var cancelled = await frame.SendBacks.CancelAsync(first.SendBack.SendBackId, cancel, ReturnMetadata("send-cancel"));
        var cancelReplay = await frame.SendBacks.CancelAsync(first.SendBack.SendBackId, cancel, ReturnMetadata("send-cancel"));
        Assert.Equal(("Cancelled", "2", true), (cancelled.SendBack.Status, cancelled.SendBack.Version, cancelReplay.IsReplay));
        var again = await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(() =>
            frame.SendBacks.CancelAsync(first.SendBack.SendBackId, cancel with { ExpectedVersion = "2" }, ReturnMetadata("send-cancel-2")));
        Assert.Equal(CustomerReturnSendBackRuleCodesV1.AlreadyCancelled, again.Code);

        await run.SerializableAsync(async store => Assert.Single(await store.ListHeldAsync(10)));
        await run.SerializableAsync(async store =>
        {
            var shipment = (await store.FindAsync(returnId))!.SourceShipmentId;
            Assert.Equal(returnId, Assert.Single(await store.ListByShipmentsAsync([shipment])).Id);
            Assert.Empty(await store.ListByShipmentsAsync([Guid.NewGuid()]));
        });
        await frame.SendBacks.RecordAsync(returnId, SendBack("40"), ReturnMetadata("send-all"));
        await run.SerializableAsync(async store => Assert.Empty(await store.ListHeldAsync(10)));
        var list = await frame.SendBacks.ListAsync(returnId);
        Assert.Equal(("Rejected", "40", "40", 2), (list.ReturnStatus, list.ReturnQuantity, list.SentBackQuantity, list.Documents.Count));

        var guard = Assert.IsType<SqlOperation>(new AddCustomerReturnSendBacks().DownOperations[0]).Sql;
        var refusal = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(async () =>
        {
            await using var connection = new Microsoft.Data.SqlClient.SqlConnection(run.ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = guard;
            await command.ExecuteNonQueryAsync();
        });
        Assert.Equal(52728, refusal.Number);
    }

    [SqlServerFact]
    public async Task Sending_back_goods_that_entered_stock_asks_the_stock_owner_and_saves_nothing_when_it_refuses()
    {
        await using var run = await Run.StartAsync();
        var source = await run.CreateDeliveredSourceAsync(100m);
        var returnId = Guid.NewGuid();
        await using (var approved = run.DecisionFrame(syntheticStock: true))
        {
            approved.User.Actor = "SYNTHETIC-requester";
            await approved.Service.RequestAsync(source.InstructionId, source.LineId,
                new(returnId, source.DeliveryId, "6", "40", "SYNTHETIC return", T0), ReturnMetadata("entered-request"));
            approved.User.Actor = "safety-decider";
            await approved.Service.ApproveAsync(returnId, new("1", Guid.NewGuid(), null), ReturnMetadata("entered-approve"));
        }

        // The real participant in the real transaction: the synthetic approval left no stock record, so Inventory refuses.
        await using var frame = run.DecisionFrame();
        var refused = await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(() =>
            frame.SendBacks.RecordAsync(returnId, SendBack("10"), ReturnMetadata("entered-send")));

        Assert.Equal((404, "inventory_customer_return_send_back_invalid_reference"), (refused.Status, refused.Code));
        Assert.Empty((await frame.SendBacks.ListAsync(returnId)).Documents);
    }

    private static RecordCustomerReturnSendBackV1 SendBack(string quantity) =>
        new(Guid.NewGuid(), quantity, "SYNTHETIC back to the customer", DateTimeOffset.UtcNow.AddMinutes(-1));
}
