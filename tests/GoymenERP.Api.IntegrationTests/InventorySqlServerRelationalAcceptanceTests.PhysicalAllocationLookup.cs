using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Physical_allocation_lookup_and_active_paging_reach_every_allocation_beyond_the_window()
    {
        await using var run = await Run.StartAsync();
        var orderId = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var source = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-ALLOC-AG178", 500m);
        await using (var write = run.Store(CompanyA))
        {
            for (var index = 0; index < 150; index++)
            {
                var version = await run.ScalarAsync<long>(
                    "SELECT Version FROM inventory.Labels WHERE Id = @label", ("@label", source.LabelId));
                await write.Store.CreateAsync(
                    ReadRequest(Guid.NewGuid(), orderId, lineId, source with { LabelVersion = version }, "1"),
                    Metadata(run));
            }
        }

        await using var context = run.Context(CompanyA);
        var service = PhysicalAllocationReads(context, CompanyA);
        var all = new List<Guid>();
        Guid? after = null;
        while (true)
        {
            var page = await service.SearchAsync(new(orderId, lineId, 100, ActiveOnly: true, AfterAllocationId: after));
            all.AddRange(page.Items.Select(item => item.Allocation.AllocationId));
            if (!page.SearchWindowFull)
            {
                break;
            }

            after = all[^1];
        }

        Assert.Equal(150, all.Distinct().Count());
        foreach (var position in new[] { 99, 100, 101, 150 })
        {
            var found = await service.FindAsync(orderId, lineId, all[position - 1]);
            Assert.Equal(all[position - 1], found!.Allocation.AllocationId);
        }

        Assert.Null(await service.FindAsync(Guid.NewGuid(), lineId, all[100]));
        Assert.Null(await service.FindAsync(orderId, Guid.NewGuid(), all[100]));
        await using var other = run.Context(CompanyB);
        Assert.Null(await PhysicalAllocationReads(other, CompanyB).FindAsync(orderId, lineId, all[100]));

        // 100 closed in front of the others: the default read keeps its window, the active read skips them.
        for (var index = 0; index < 149; index++)
        {
            await ExecuteAsync(run,
                "UPDATE inventory.Allocations SET Status = 3, RemainingKg = 0, ReleasedAtUtc = UpdatedAtUtc, "
                + "ReleaseReason = 'SYN closed' WHERE Id = @id", ("@id", all[index]));
        }

        var window = await service.SearchAsync(new(orderId, lineId));
        Assert.True(window.SearchWindowFull);
        Assert.DoesNotContain(window.Items, item => item.Allocation.AllocationId == all[149]);
        var active = await service.SearchAsync(new(orderId, lineId, 100, ActiveOnly: true));
        Assert.Equal(all[149], Assert.Single(active.Items).Allocation.AllocationId);
        Assert.False(active.SearchWindowFull);
        // A closed anchor still marks its place; an unknown one is refused.
        Assert.Single((await service.SearchAsync(new(orderId, lineId, 100, true, all[10]))).Items);
        var unknown = await Assert.ThrowsAsync<InventoryPhysicalAllocationReadException>(() =>
            service.SearchAsync(new(orderId, lineId, 100, true, Guid.NewGuid())));
        Assert.Equal(400, unknown.StatusCode);
    }
}
