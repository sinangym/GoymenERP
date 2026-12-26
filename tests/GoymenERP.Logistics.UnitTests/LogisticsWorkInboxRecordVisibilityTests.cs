using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using GoymenERP.Modules.Logistics.Infrastructure.WorkInbox;
using F = GoymenERP.Logistics.UnitTests.LogisticsWorkInboxTestFixture;

namespace GoymenERP.Logistics.UnitTests;

/// <summary>AG-006 (Q-14): the Logistics approvals waiting for a decision are listed and opened only for who sees their instruction. SENTETIK / NOT_ENV.</summary>
public sealed class LogisticsWorkInboxRecordVisibilityTests
{
    [Fact]
    public async Task Waiting_returns_follow_their_instruction_and_their_requester_and_the_maximum_counts_visible_ones_only()
    {
        var visibility = new LogisticsVisibilityTestGate { Actor = F.Approver };
        var fixture = new F();
        var fence = new LogisticsWorkInboxFence(fixture.Company, fixture.User, fixture.Authority, visibility.Gate());
        visibility.Instructions[F.Id(1)] = new("SENTETIK-other", [F.Id(70)]);
        visibility.Instructions[F.Id(2)] = new("SENTETIK-other", [F.Id(71)]);
        visibility.Orders.Add((F.Approver, F.Id(70)));
        // Oldest first: hidden, requested by the actor, hidden, of the actor's order.
        Return(31, 2, F.Maker, 1);
        Return(32, 2, F.Approver, 2);
        Return(33, 2, F.Maker, 3);
        Return(34, 1, F.Maker, 4);
        var source = new LogisticsCustomerReturnWorkInboxSourceV1(fixture.Rows, fence);

        var two = await source.ListPendingAsync(fixture.Context(), 2, default);
        Assert.Equal([F.Id(32), F.Id(34)], two.Items!.Select(item => item.ItemId));
        Assert.False(two.HasMore);
        var one = await source.ListPendingAsync(fixture.Context(), 1, default);
        Assert.Equal([F.Id(32)], one.Items!.Select(item => item.ItemId));
        Assert.True(one.HasMore);
        foreach (var (id, seen) in new[] { (31, false), (32, true), (33, false), (34, true) })
            Assert.Equal(seen, await ((IWorkApprovalDecisionSourceV1)source).ReadDecisionAsync(fixture.Context(), F.Id(id), default) is not null);

        visibility.Holders.Add(F.Approver);
        Assert.Equal(4, (await source.ListPendingAsync(fixture.Context(), 10, default)).Items!.Count);

        // The scope narrowed while the rows were read, or its owner cannot answer: nothing is released.
        var before = visibility.Measures;
        visibility.AfterMeasure = count => { if (count == before + 1) visibility.Holders.Remove(F.Approver); };
        Assert.Equal(NativeApprovalQueueOutcomeV1.Unavailable, (await source.ListPendingAsync(fixture.Context(), 10, default)).Outcome);
        visibility.Fails = true;
        Assert.Equal(NativeApprovalQueueOutcomeV1.Unavailable, (await source.ListPendingAsync(fixture.Context(), 10, default)).Outcome);

        void Return(int id, int instruction, string requester, int minutes) => fixture.Rows.CustomerReturnRows.Add(ReturnRow(F.Id(id), F.Id(instruction), requester, minutes));
    }

    [Fact]
    public async Task A_waiting_note_is_followed_up_only_with_who_would_see_it_and_without_any_caller()
    {
        var (seer, stranger, preparer) = (F.Id(901), F.Id(902), F.Id(903));
        var visibility = new LogisticsVisibilityTestGate();
        var fixture = new F();
        var source = new LogisticsDispatchNoteWorkInboxSourceV1(fixture.Rows,
            new LogisticsWorkInboxFence(fixture.Company, fixture.User, fixture.Authority, visibility.Gate()));
        for (var n = 1; n <= 2; n++)
        {
            fixture.Instruction(F.Id(n));
            fixture.Rows.DispatchNoteRows.Add(new DispatchNoteRow
            {
                CompanyId = F.CompanyA, InstructionId = F.Id(n), DispatchNoteId = F.Id(20 + n), NoteNo = 1, Status = 1, SharesBefore = 1,
                CreatedBy = F.Maker, CreatedAtUtc = F.T0.AddMinutes(n), CreatedStep = 1,
            });
            visibility.Instructions[F.Id(n)] = new(n == 1 ? preparer.ToString("D") : F.Maker, [F.Id(70 + n)]);
        }

        visibility.Orders.Add((seer.ToString("D"), F.Id(71)));
        Guid[] asked = [F.Id(21), F.Id(22), F.Id(99)];

        Assert.Equal([F.Id(21)], (await source.OwnItemsAsync(F.CompanyA, seer, asked, default))!);
        Assert.Equal([F.Id(21)], (await source.OwnItemsAsync(F.CompanyA, preparer, asked, default))!);
        Assert.Empty((await source.OwnItemsAsync(F.CompanyA, stranger, asked, default))!);
        Assert.Equal(0, visibility.Measures);
        Assert.Null(await source.OwnItemsAsync(F.Id(4242), seer, asked, default));
        visibility.Fails = true;
        Assert.Null(await source.OwnItemsAsync(F.CompanyA, seer, asked, default));
    }

    [Fact]
    public async Task A_waiting_plan_excess_of_a_hidden_instruction_is_neither_listed_nor_opened()
    {
        var visibility = new LogisticsVisibilityTestGate { Actor = F.Approver };
        var fixture = new F();
        var fence = new LogisticsWorkInboxFence(fixture.Company, fixture.User, fixture.Authority, visibility.Gate());
        for (var n = 1; n <= 2; n++)
        {
            fixture.Instruction(F.Id(n));
            visibility.Instructions[F.Id(n)] = new(n == 1 ? F.Approver : F.Maker, [F.Id(70 + n)]);
            fixture.Rows.LineRows.Add(new LoadingInstructionLineRow { LineId = F.Id(30 + n), CompanyId = F.CompanyA, InstructionId = F.Id(n), Instructed = 100m });
            fixture.Rows.PlanExcessRows.Add(new LogisticsPlanExcessRow
            {
                ExceptionId = F.Id(40 + n), CompanyId = F.CompanyA, InstructionId = F.Id(n), LineId = F.Id(30 + n), Status = 1, Version = 1,
                Quantity = 5m, Reason = "SENTETIK", ProposedBy = F.Maker, ProposedAtUtc = F.T0,
            });
        }

        var source = new LogisticsPlanExcessWorkInboxSourceV1(fixture.Rows, fence);
        Assert.Equal([F.Id(41)], (await source.ListPendingAsync(fixture.Context(), 10, default)).Items!.Select(item => item.ItemId));
        Assert.Null(await ((IWorkApprovalDecisionSourceV1)source).ReadDecisionAsync(fixture.Context(), F.Id(42), default));
        visibility.Holders.Add(F.Approver);
        Assert.Equal(2, (await source.ListPendingAsync(fixture.Context(), 10, default)).Items!.Count);
    }

    private static CustomerReturnRow ReturnRow(Guid id, Guid instruction, string requester, int minutes) => new()
    {
        CompanyId = F.CompanyA, CustomerReturnId = id, LoadingInstructionId = instruction, LoadingInstructionLineId = F.Id(500),
        SourceDeliveryId = F.Id(501), SourceShipmentId = F.Id(502), SourceOrderId = F.Id(503), SourceOrderLineId = F.Id(504), UnitId = F.Id(505),
        QuantityUnit = 1, Quantity = 10m, SourceDeliveredQuantity = 100m, Reason = "SENTETIK", RequestedBy = requester, OccurredAtUtc = F.T0.ToUniversalTime(),
        RequestedAtUtc = F.T0.AddMinutes(minutes).ToUniversalTime(), Status = 1, Version = 1,
    };
}
