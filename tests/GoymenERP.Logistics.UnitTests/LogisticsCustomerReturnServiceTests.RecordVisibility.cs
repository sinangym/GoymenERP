using GoymenERP.Modules.Logistics.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;

namespace GoymenERP.Logistics.UnitTests;

public sealed partial class LogisticsCustomerReturnServiceTests
{
    [Fact]
    public async Task A_return_whose_instruction_is_hidden_answers_a_missing_one_and_its_refusal_is_not_recorded()
    {
        var state = new FaultState();
        var pending = PendingReturn();
        var store = new FakeStore(state) { Pending = pending };
        var stock = new FakeStock(state);
        var visibility = new LogisticsVisibilityTestGate { Actor = "approver" };
        visibility.Instructions[pending.LoadingInstructionId] = new("SENTETIK-other", [pending.SourceOrderId]);
        var service = CreateService(new FakeScope(state), store, new FakeRunner(state, stock), new FakeSource(pending), visibility.Gate());

        foreach (var act in new Func<Task>[]
                 {
                     () => service.ApproveAsync(pending.Id, new("99", Guid.NewGuid()), Metadata()),
                     () => service.RejectAsync(pending.Id, new("99", "SENTETIK", "SENTETIK raf", "SENTETIK sorumlu"), Metadata()),
                     () => service.RecordWeighingAsync(pending.Id, new("99", Guid.NewGuid(), "GrossFirst", "1013.125", "1000"), Metadata()),
                     () => service.RequestAsync(pending.LoadingInstructionId, pending.LoadingInstructionLineId,
                         new(Guid.NewGuid(), pending.SourceDeliveryId, "99", "1", "SENTETIK", DateTimeOffset.UtcNow), Metadata()),
                 })
        {
            var refused = await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(act);
            Assert.Equal((404, "not_found"), (refused.Status, refused.Code));
        }

        Assert.Null(await service.GetAsync(pending.Id));
        Assert.Equal((0, 0, 0, 0), (store.RecordRefusalCalls, store.StoreRequestCalls, store.StoreDecisionCalls, stock.StageCalls));

        // The people of the order it was delivered from see it.
        visibility.Orders.Add(("approver", pending.SourceOrderId));
        Assert.Equal(pending.Id, (await service.GetAsync(pending.Id))!.CustomerReturnId);
        // Its requester sees it without the order, and an outage of the gate is an outage, never a missing record.
        visibility.Orders.Clear();
        visibility.Actor = pending.RequestedBy;
        visibility.Fails = true;
        Assert.Equal(503, (await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(() => service.GetAsync(pending.Id))).Status);
    }
}
