using GoymenERP.Modules.Logistics.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;

namespace GoymenERP.Logistics.UnitTests;

public sealed partial class LogisticsInstructionServiceTests
{
    [Fact]
    public async Task The_representative_sees_the_instructions_of_their_orders_the_all_holder_every_one_and_warehouse_only_its_own()
    {
        var (world, visibility) = VisibilityWorld();
        const string representative = "SENTETIK-representative", loader = "SENTETIK-loader", other = "SENTETIK-other-loader";
        // 40 instructions: 15 of the representative's order; the loader prepared 3 of the other order's 25.
        var theirs = Guid.NewGuid();
        visibility.Orders.Add((representative, theirs));
        for (var n = 0; n < 40; n++)
        {
            var id = (await world.Service().CreateInstructionAsync(Request(), Metadata("vis-" + n))).Detail.Instruction.Id;
            visibility.Instructions[id] = new(n is >= 15 and < 18 ? loader : other, [n < 15 ? theirs : Guid.NewGuid()]);
        }

        world.Visibility = visibility.Gate();
        foreach (var (actor, count) in new[] { (representative, 15), (LogisticsVisibilityTestGate.Manager, 40), (loader, 3), ("SENTETIK-nobody", 0) })
        {
            world.User.CurrentActor = visibility.Actor = actor;
            Assert.Equal(count, (await world.Service().GetInstructionListAsync(new LoadingInstructionListQuery(100))).Items.Count);
        }
    }

    [Fact]
    public async Task Every_command_and_read_of_a_hidden_instruction_answers_a_missing_one_before_replay_version_and_state()
    {
        var (world, visibility) = VisibilityWorld();
        var created = (await world.Service().CreateInstructionAsync(Request(), Metadata("vis-create"))).Detail;
        visibility.Instructions[created.Instruction.Id] = new("SENTETIK-other", [Guid.NewGuid()]);
        world.Visibility = visibility.Gate();
        visibility.Actor = Actor;
        var (replays, envelopes) = (world.Store.Replays, world.Store.Envelopes.Count);
        world.ResetOwnerCalls();
        var line = Assert.Single(created.Lines).LineId;
        var service = world.Service();
        foreach (var id in new[] { created.Instruction.Id, Guid.NewGuid() })
        foreach (var act in new Func<Task>[]
                 {
                     () => service.GetInstructionDetailAsync(id),
                     // A stale version (99) of a hidden instruction says nothing about its version.
                     () => service.IssueInstructionAsync(id, new IssueLoadingInstructionRequest("99"), Metadata("vis-issue")),
                     () => service.CancelInstructionAsync(id, new CancelInstructionRequest("99", "SENTETIK"), Metadata("vis-cancel")),
                     () => service.RecordLoadAsync(id, line, new RecordLoadRequest("99", Guid.NewGuid(), "1", "Measured"), Metadata("vis-load")),
                     () => service.RecordShipmentAsync(id, line, new RecordShipmentRequest("99", Guid.NewGuid(), Guid.NewGuid(), "1", "1", Guid.NewGuid(), "1", DateTimeOffset.UtcNow), Metadata("vis-ship")),
                     () => service.ApproveDispatchNoteAsync(id, Guid.NewGuid(), new ApproveDispatchNoteRequest("99"), Metadata("vis-approve")),
                     () => service.GetApprovedDispatchInvoiceSourceAsync(id),
                 })
        {
            var refused = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(act);
            Assert.Equal((404, "not_found", 0), (refused.Status, refused.Code, refused.Errors.Count));
        }

        Assert.Equal((replays, envelopes, 0, 0), (world.Store.Replays, world.Store.Envelopes.Count, world.Store.Refusals.Count, world.OrderLines.Calls));

        // Seeing its order opens it again, whoever prepared it; the command's own permission still decides the command.
        var order = visibility.Instructions[created.Instruction.Id].SalesOrderIds.Single();
        visibility.Orders.Add((Actor, order));
        Assert.Equal(created.Instruction.Id, (await service.GetInstructionDetailAsync(created.Instruction.Id)).Instruction.Id);
    }

    [Fact]
    public async Task An_instruction_cannot_be_opened_from_a_hidden_order_and_the_answer_is_that_of_an_unknown_one()
    {
        var (world, visibility) = VisibilityWorld();
        visibility.Actor = Actor;
        world.Visibility = visibility.Gate();
        var hidden = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() => world.Service().CreateInstructionAsync(Request(), Metadata("vis-hidden")));
        Assert.Equal(0, world.OrderLines.Calls);
        Assert.Empty((await world.Service().GetApprovedOrderLinesAsync(new LogisticsApprovedOrderLinesQuery())).Items);

        visibility.Orders.Add((Actor, Order));
        world.OrderLines.Fault = "not-found";
        var missing = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() => world.Service().CreateInstructionAsync(Request(), Metadata("vis-missing")));
        Assert.Equal((missing.Status, missing.Code, Assert.Single(missing.Errors)), (hidden.Status, hidden.Code, Assert.Single(hidden.Errors)));
        world.OrderLines.Fault = "";
        Assert.NotEmpty((await world.Service().GetApprovedOrderLinesAsync(new LogisticsApprovedOrderLinesQuery())).Items);
        await world.Service().CreateInstructionAsync(Request(), Metadata("vis-visible"));
    }

    private static (World World, LogisticsVisibilityTestGate Visibility) VisibilityWorld() => (new World(), new LogisticsVisibilityTestGate());
}
