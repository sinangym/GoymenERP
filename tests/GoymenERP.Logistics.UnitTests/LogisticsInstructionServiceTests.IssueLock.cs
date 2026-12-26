using GoymenERP.Modules.Logistics.Application.Contracts;

namespace GoymenERP.Logistics.UnitTests;

/// <summary>SAT-D547: an instruction is issued under its order lines' locks, against the order as it is at that moment.</summary>
public sealed partial class LogisticsInstructionServiceTests
{
    [Fact]
    public async Task An_instruction_is_issued_under_the_lock_of_its_order_line_and_a_replay_takes_no_lock()
    {
        var (world, id) = await DraftWorldAsync();
        var runner = new FakeRealizationRunner();
        var calls = world.OrderLines.Calls;

        var issued = await world.Service(runner).IssueInstructionAsync(id, new("2"), Metadata("k-issue-lock"));
        var replay = await world.Service(runner).IssueInstructionAsync(id, new("2"), Metadata("k-issue-lock"));

        Assert.Equal(("Issued", false, true), (issued.Detail.Instruction.Status, issued.IsReplay, replay.IsReplay));
        Assert.Equal([OrderLine], runner.Stock.Locked);
        Assert.Equal((1, 1), (runner.ShipmentRuns, runner.Commits));
        Assert.Equal(calls + 1, world.OrderLines.Calls);
    }

    [Theory]
    [InlineData("not-approved", 409, "not_approved")]
    [InlineData("not-found", 409, "invalid_reference")]
    [InlineData("remainder-cancelled", 409, "remainder_cancelled")]
    [InlineData("other-customer", 409, "source_changed")]
    [InlineData("revision", 409, "source_changed")]
    [InlineData("other-company", 503, null)]
    [InlineData("throws", 503, null)]
    public async Task An_order_that_changed_or_cannot_be_read_stops_the_issue_without_a_record_and_the_same_key_works_later(
        string fault, int status, string? error)
    {
        var (world, id) = await DraftWorldAsync();
        var runner = new FakeRealizationRunner();
        if (fault == "revision") world.OrderLines.Revision = 1;
        else world.OrderLines.Fault = fault;

        var refused = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() =>
            world.Service(runner).IssueInstructionAsync(id, new("2"), Metadata("k-issue-changed")));

        Assert.Equal((status, error), (refused.Status, refused.Errors.Count == 0 ? null : refused.Errors[0].Code));
        Assert.Empty(world.Store.Refusals);
        Assert.Equal(0, runner.Commits);

        (world.OrderLines.Fault, world.OrderLines.Revision) = ("", 0);
        var issued = await world.Service(runner).IssueInstructionAsync(id, new("2"), Metadata("k-issue-changed"));
        Assert.Equal(("Issued", false), (issued.Detail.Instruction.Status, issued.IsReplay));
    }

    [Fact]
    public async Task A_higher_order_version_alone_does_not_stop_the_issue()
    {
        var (world, id) = await DraftWorldAsync();
        world.OrderLines.Fault = "limit-version-race"; // the same revision, order version 7 -> 8

        var issued = await world.Service(new FakeRealizationRunner()).IssueInstructionAsync(id, new("2"), Metadata("k-issue-version"));

        Assert.Equal("Issued", issued.Detail.Instruction.Status);
    }

    private static async Task<(World World, Guid Id)> DraftWorldAsync()
    {
        var world = new World();
        var created = await world.Service().CreateInstructionAsync(Request(), Metadata("k-create-issue-lock"));
        return (world, created.Detail.Instruction.Id);
    }
}
