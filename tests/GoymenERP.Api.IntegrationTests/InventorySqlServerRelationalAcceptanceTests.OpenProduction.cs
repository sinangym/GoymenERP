using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>What is still in production (152) at the end of a day, for Accounting's period end. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Open_production_orders_are_read_as_they_stood_at_the_end_of_the_day_and_a_cost_that_is_missing_stays_unknown()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var today = InventoryBusinessDays.DayOf(DateTimeOffset.UtcNow);

        // 100 kg at 10 TL in, 20 kg back, 60 kg out; the closing is not costed yet.
        var slitting = Guid.NewGuid();
        var coil = await CostedLabelAsync(run, location, 100m, 10m, 1m);
        var issued = await CommitIssueAsync(run, IssueRequest(slitting, coil.Id, "2", "100"), ManufacturingMetadata(run, "open-issue"));
        var returned = await CommitReturnAsync(run, ReturnRequest(slitting, coil.Id, issued.ParentLabelVersion, "20"), ManufacturingMetadata(run, "open-return"));
        var strip = OutputRequest(slitting, coil.Id, returned.ParentLabelVersion, location, "60");
        await CommitOutputAsync(run, strip, ManufacturingMetadata(run, "open-strip"));

        // Ours without a cost, and a customer's.
        var (waiting, tolling, customer) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var bought = await SeedManufacturingParentAsync(run, "SYN-OPEN-WAITING", 50m);
        await CommitIssueAsync(run, IssueRequest(waiting, bought.Label.Id, "2", "10"), ManufacturingMetadata(run, "open-waiting"));
        var theirs = await SeedManufacturingParentAsync(run, "SYN-OPEN-CUSTOMER", 50m, StockPartyKind.Counterparty, customer);
        await CommitIssueAsync(run, IssueRequest(tolling, theirs.Label.Id, "2", "10"), ManufacturingMetadata(run, "open-customer"));

        var orders = await OpenOrdersAsync(run, today);
        Assert.Equal(new[] { slitting, waiting, tolling }.Order(), orders.Select(order => order.OrderId).Order());
        Assert.All(orders, order => Assert.Null(order.OrderNumber));
        var open = orders.Single(order => order.OrderId == slitting);
        Assert.Equal(new InventoryOpenProductionMaterialV1(Product, location, "Company", CompanyA, 100m, 1000m, 20m, 200m, 80m, 800m, 800m, 0m),
            Assert.Single(open.Materials));
        Assert.Equal(new InventoryOpenProductionOutputV1(Product, location, "Company", CompanyA, 60m), Assert.Single(open.Outputs));
        Assert.Equal(new InventoryOpenProductionMaterialV1(Product, bought.LocationId, "Company", CompanyA, 10m, null, 0m, 0m, 10m, null, 0m, 10m),
            Assert.Single(orders.Single(order => order.OrderId == waiting).Materials));
        Assert.Equal(new InventoryOpenProductionMaterialV1(Product, theirs.LocationId, "Counterparty", customer, 10m, null, 0m, null, 10m, null, null, 0m),
            Assert.Single(orders.Single(order => order.OrderId == tolling).Materials));

        // All of that was two days ago; the closing gets its cost today, and is opened again today.
        await using (var context = run.Context(CompanyA))
            await context.Database.ExecuteSqlRawAsync("UPDATE inventory.OutboxMessages SET RecordedAtUtc = DATEADD(day, -2, RecordedAtUtc); "
                + "UPDATE inventory.Movements SET RecordedAtUtc = DATEADD(day, -2, RecordedAtUtc);");
        Assert.Empty(await OpenOrdersAsync(run, today.AddDays(-3)));
        Assert.Equal(3, (await OpenOrdersAsync(run, today.AddDays(-1))).Count);
        var cost = Closing(slitting, strip, 60m, 13.3333m, 800m, new(800m, 20m, []), DateTimeOffset.UtcNow);
        var recognized = await StageCostGenerationAsync(run, cost, ManufacturingMetadata(run, "open-cost"), commit: true);
        Assert.DoesNotContain(await OpenOrdersAsync(run, today), order => order.OrderId == slitting);
        var before = (await OpenOrdersAsync(run, today.AddDays(-1))).Single(order => order.OrderId == slitting);
        Assert.Equal(open.Materials, before.Materials);

        // The cost was in force yesterday and the order is opened again today: yesterday stays settled.
        await using (var context = run.Context(CompanyA))
            await context.Database.ExecuteSqlRawAsync("UPDATE inventory.OutboxMessages SET RecordedAtUtc = DATEADD(day, -1, RecordedAtUtc); "
                + "UPDATE inventory.ManufacturingCostGenerations SET CreatedAtUtc = DATEADD(day, -1, CreatedAtUtc), UpdatedAtUtc = DATEADD(day, -1, UpdatedAtUtc);");
        await ReverseClosingAsync(run, slitting, cost.GenerationId, recognized.GenerationVersion);
        Assert.DoesNotContain(await OpenOrdersAsync(run, today.AddDays(-1)), order => order.OrderId == slitting);
        Assert.Equal(800m, Assert.Single((await OpenOrdersAsync(run, today)).Single(order => order.OrderId == slitting).Materials).RemainingTl);

        // A day that has not begun and another company's question are never an empty list.
        Assert.Equal((InventoryDayReadOutcomeV1.Unreadable, true), await Outcome(CompanyA, CompanyA, today.AddDays(1)));
        Assert.Equal((InventoryDayReadOutcomeV1.Unreadable, true), await Outcome(CompanyB, CompanyA, today));
        Assert.Equal((InventoryDayReadOutcomeV1.Available, false), await Outcome(CompanyB, CompanyB, today));

        async Task<(InventoryDayReadOutcomeV1, bool)> Outcome(Guid context, Guid asked, DateOnly day)
        {
            await using var db = run.Context(context);
            var answer = await new InventoryOpenProductionReadPort(db, Company(context), TimeProvider.System).ReadAsync(asked, day);
            return (answer.Outcome, answer.Orders is null);
        }
    }

    private static async Task<IReadOnlyList<InventoryOpenProductionOrderV1>> OpenOrdersAsync(Run run, DateOnly day)
    {
        await using var context = run.Context(CompanyA);
        var answer = await new InventoryOpenProductionReadPort(context, Company(CompanyA), TimeProvider.System).ReadAsync(CompanyA, day);
        Assert.Equal((InventoryDayReadOutcomeV1.Available, day), (answer.Outcome, answer.Day));
        return answer.Orders!;
    }
}
