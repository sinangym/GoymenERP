using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;

namespace GoymenERP.Logistics.UnitTests;

/// <summary>AG-006 (Q-14, ROL-D60): the shared Logistics gate and its pages. SENTETIK / NOT_ENV.</summary>
public sealed class LogisticsRecordVisibilityTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private const string Representative = "SENTETIK-representative";
    private const string Warehouse = "SENTETIK-warehouse";

    [Fact]
    public async Task Until_the_name_is_catalogued_everything_stays_visible_and_nobody_is_asked()
    {
        Assert.False(ErpPermissions.IsKnown(LogisticsRecordVisibilityV1.ProposedRecordsAllRead));
        var world = new LogisticsVisibilityTestGate { Actor = Warehouse };
        var gate = new LogisticsRecordVisibilityV1(world, world, world, world);

        Assert.Equal(RecordVisibilityV1.NotActivated, await gate.MeasureAsync(Company, Warehouse, default));
        Assert.True(await gate.SeesInstructionAsync(Company, Warehouse, Guid.NewGuid(), default));
        Assert.True(await gate.SeesDispatchNoteAsync(Company, Warehouse, Guid.NewGuid(), default));
        Assert.True(await gate.SeesSalesOrdersAsync(Company, Warehouse, [Guid.NewGuid()], default));
        Assert.Equal((0, 0), (world.Measures, world.OwnerReads));
        // Without an authority a catalogued name is unavailable, never open.
        Assert.Equal(503, (await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() =>
            LogisticsVisibilityTestGate.Bound(new LogisticsRecordVisibilityV1(null)).SeesInstructionAsync(Company, Warehouse, Guid.NewGuid(), default))).Status);
    }

    [Fact]
    public async Task An_instruction_and_what_is_made_from_it_belong_to_its_preparer_and_to_the_people_of_its_orders()
    {
        var world = new LogisticsVisibilityTestGate();
        var (instruction, own, others, note) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        world.Instructions[instruction] = new(Warehouse, [others, own]);
        world.InstructionOf[note] = instruction;
        world.Orders.Add((Representative, own));
        var gate = world.Gate();
        foreach (var (actor, sees) in new[] { (Representative, true), (Warehouse, true), (LogisticsVisibilityTestGate.Manager, true), ("SENTETIK-nobody", false) })
        {
            world.Actor = actor;
            Assert.Equal(sees, await gate.SeesInstructionAsync(Company, actor, instruction, default));
            Assert.Equal(sees, await gate.SeesDispatchNoteAsync(Company, actor, note, default));
            Assert.Equal(sees, await gate.SeesPlanExcessAsync(Company, actor, note, default));
            Assert.Equal(sees, await gate.SeesWeighingDifferenceAsync(Company, actor, note, default));
            // A record that does not exist is hidden from an own-only actor and left to the owner's own 404 for the others.
            Assert.Equal(actor == LogisticsVisibilityTestGate.Manager, await gate.SeesInstructionAsync(Company, actor, Guid.NewGuid(), default));
        }

        // Preparing an instruction does not show its order, and one hidden order of several hides the request that names it.
        world.Actor = Warehouse;
        Assert.False(await gate.SeesSalesOrdersAsync(Company, Warehouse, [own], default));
        world.Actor = Representative;
        Assert.True(await gate.SeesSalesOrdersAsync(Company, Representative, [own], default));
        Assert.False(await gate.SeesSalesOrdersAsync(Company, Representative, [own, others], default));
    }

    [Fact]
    public async Task An_own_only_actor_without_the_owners_or_with_an_owner_outage_is_unavailable_never_shown()
    {
        var world = new LogisticsVisibilityTestGate { Actor = Warehouse };
        await Assert503Async(() => world.Gate(withOwners: false).SeesInstructionAsync(Company, Warehouse, Guid.NewGuid(), default));
        await Assert503Async(() => world.Gate(withOwners: false).SeesDispatchNoteAsync(Company, Warehouse, Guid.NewGuid(), default));
        await Assert503Async(() => world.Gate(withOwners: false).SeesSalesOrdersAsync(Company, Warehouse, [Guid.NewGuid()], default));
        world.Fails = true;
        await Assert503Async(() => world.Gate().SeesInstructionAsync(Company, Warehouse, Guid.NewGuid(), default));

        static async Task Assert503Async(Func<Task> act)
        {
            var refused = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(act);
            Assert.Equal((503, "service_unavailable"), (refused.Status, refused.Code));
        }
    }

    [Fact]
    public async Task A_page_is_filled_from_visible_rows_without_losing_repeating_or_announcing_hidden_ones()
    {
        var world = new LogisticsVisibilityTestGate { Actor = Representative };
        // 40 rows; every third one is the representative's.
        var rows = Enumerable.Range(0, 40).Select(_ => Guid.NewGuid()).ToArray();
        for (var n = 0; n < rows.Length; n++) world.Instructions[rows[n]] = new(n % 3 == 0 ? Representative : Warehouse, []);
        var seen = new List<Guid>();
        string? cursor = null;
        do
        {
            var page = await PageAsync(world, 5, cursor);
            Assert.InRange(page.Items.Count, 0, 5);
            Assert.True(page.NextCursor is null || page.Items.Count == 5);
            seen.AddRange(page.Items);
            cursor = page.NextCursor;
        }
        while (cursor is not null);
        Assert.Equal(rows.Where((_, n) => n % 3 == 0), seen);

        // The one who sees all reads each source page once, unchanged.
        world.Actor = LogisticsVisibilityTestGate.Manager;
        var reads = 0;
        var whole = await PageAsync(world, 5, null, () => reads++);
        Assert.Equal(rows[..5], whole.Items);
        Assert.Equal(("5", 1), (whole.NextCursor, reads));

        async Task<(IReadOnlyList<Guid> Items, string? NextCursor)> PageAsync(LogisticsVisibilityTestGate gate, int size, string? from, Action? read = null)
        {
            var records = gate.Gate();
            return await records.ReadPageAsync(Company, gate.Actor, size, from, (take, at) =>
            {
                read?.Invoke();
                var start = at is null ? 0 : int.Parse(at, System.Globalization.CultureInfo.InvariantCulture);
                var end = Math.Min(start + take, rows.Length);
                return Task.FromResult<(IReadOnlyList<Guid>, string?)>((rows[start..end],
                    end < rows.Length ? end.ToString(System.Globalization.CultureInfo.InvariantCulture) : null));
            }, id => id, records.VisibleInstructionsAsync, default);
        }
    }

    [Fact]
    public async Task A_long_hidden_run_ends_in_a_short_page_with_its_cursor_and_a_scope_changed_while_reading_releases_nothing()
    {
        var world = new LogisticsVisibilityTestGate { Actor = Representative };
        var gate = world.Gate();
        var reads = 0;
        var page = await gate.ReadPageAsync(Company, Representative, 2, null, Endless, id => id, gate.VisibleInstructionsAsync, default);
        Assert.Equal((0, "20", 20), (page.Items.Count, page.NextCursor, reads));

        world.Holders.Add(Representative);
        world.AfterMeasure = _ => world.Holders.Remove(Representative);
        var refused = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() =>
            gate.ReadPageAsync(Company, Representative, 2, null, Endless, id => id, gate.VisibleInstructionsAsync, default));
        Assert.Equal((403, "forbidden"), (refused.Status, refused.Code));

        Task<(IReadOnlyList<Guid>, string?)> Endless(int size, string? cursor) =>
            Task.FromResult<(IReadOnlyList<Guid>, string?)>(([Guid.NewGuid()], (++reads).ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }
}
