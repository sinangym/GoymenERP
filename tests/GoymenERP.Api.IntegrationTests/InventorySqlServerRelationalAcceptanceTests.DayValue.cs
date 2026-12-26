using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>Kilograms and lira of the stock at the end of a day, for Accounting's period end. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_later_invoice_changes_the_value_of_its_own_day_and_never_the_days_before()
    {
        await using var run = await Run.StartAsync();
        var (today, clock) = (InventoryBusinessDays.DayOf(DateTimeOffset.UtcNow), new LaterClock(3));

        // 100 kg came in at 3,000 TL. Three days later their invoice says 3,200 TL.
        var receipt = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100");
        await ApplyInvoiceCostAtAsync(run, InvoiceCostEvent(receipt, 100m, 3200m), clock);

        Assert.Empty((await DayValueAsync(run, today.AddDays(-1), clock)).Values!);
        foreach (var (day, lira) in new[] { (today, 3000m), (today.AddDays(2), 3000m), (today.AddDays(3), 3200m) })
        {
            var value = Assert.Single((await DayValueAsync(run, day, clock)).Values!);
            Assert.Equal((receipt.ProductId, receipt.LocationId, 100m, (decimal?)lira, 0m, InventoryDayValueStatusV1.Known),
                (value.ProductId, value.LocationId, value.Kg, value.Tl, value.UnknownCostKg, value.Status));
        }

        await using var context = run.Context(CompanyA);
        Assert.Equal(InventoryDayReadOutcomeV1.Unreadable,
            (await new InventoryDayValueReadPort(context, Company(CompanyA), clock).ReadAsync(CompanyA, today.AddDays(4))).Outcome);
        Assert.Equal((InventoryDayReadOutcomeV1.Unreadable, true), Answer(await new InventoryDayValueReadPort(context, Company(CompanyB), clock).ReadAsync(CompanyA, today)));
        await using var foreign = run.Context(CompanyB);
        Assert.Equal((InventoryDayReadOutcomeV1.Available, false), Answer(await new InventoryDayValueReadPort(foreign, Company(CompanyB), clock).ReadAsync(CompanyB, today)));

        // A pool the records do not add up to gives its kilograms and no lira.
        await context.Database.ExecuteSqlRawAsync("UPDATE inventory.ExactCostPools SET AverageCostPerKg = AverageCostPerKg + 1;");
        Assert.Equal((100m, null, InventoryDayValueStatusV1.Unreadable), Assert.Single((await DayValueAsync(run, today, clock)).Values!) is var broken
            ? (broken.Kg, broken.Tl, broken.Status) : default);

        static (InventoryDayReadOutcomeV1, bool) Answer(InventoryDayValueAnswerV1 answer) => (answer.Outcome, answer.Values is null);
    }

    [SqlServerFact]
    public async Task The_value_of_a_past_day_survives_splits_sales_and_transfers_and_names_what_is_away_not_costed_or_not_ours()
    {
        await using var run = await Run.StartAsync();
        var today = InventoryBusinessDays.DayOf(DateTimeOffset.UtcNow);
        var way = await SubcontractWay.StartAsync(run);
        var location = await run.LocationOfAsync(CompanyA);
        var coil = await CostedLabelAsync(run, location, 100m, 10m, 1m);
        await using (var context = run.Context(CompanyA))
            await context.Database.ExecuteSqlRawAsync("UPDATE inventory.Movements SET RecordedAtUtc = DATEADD(day, -2, RecordedAtUtc); "
                + "UPDATE inventory.MovementCostStamps SET RecordedAtUtc = DATEADD(day, -2, RecordedAtUtc);");

        // Today: 60 + 40, 25 of the 60 are sold, the 40 go to a subcontractor, who splits them into 30 and 10.
        var (sold, sent) = (Guid.NewGuid(), Guid.NewGuid());
        await way.SplitAsync(coil.Id, (sold, 60m), (sent, 40m));
        await using (var owner = run.Store(CompanyA))
            await owner.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Issue,
                new StockSourceReference(InventoryLabelDispositionReader.DefiniteShipmentSourceKind, Guid.NewGuid(), Guid.NewGuid()),
                Out(Position(CompanyA, location, (await owner.Labels.FindLabelAsync(sold))!, BlockState.Free), 25m)), Metadata(run));
        way.Add(sent, Product);
        var plan = await way.PlanAsync(sent, 40m, back: false);
        await way.DispatchAsync(plan, back: false);
        Assert.Equal([(InventoryDayValuePlaceV1.InHand, 35m, (decimal?)350m), (InventoryDayValuePlaceV1.InTransit, 40m, (decimal?)400m)], await TodayAsync());
        await way.AcceptAsync(plan);
        await way.SplitAsync(sent, (Guid.NewGuid(), 30m), (Guid.NewGuid(), 10m));
        Assert.Equal([(InventoryDayValuePlaceV1.InHand, 35m, (decimal?)350m), (InventoryDayValuePlaceV1.WithOthers, 40m, (decimal?)400m)], await TodayAsync());

        // The day it came in and yesterday are as they were.
        foreach (var day in new[] { today.AddDays(-2), today.AddDays(-1) })
        {
            var past = Assert.Single((await DayValueAsync(run, day)).Values!);
            Assert.Equal((location, InventoryDayValuePlaceV1.InHand, 100m, (decimal?)1000m, InventoryDayValueStatusV1.Known),
                (past.LocationId, past.Place, past.Kg, past.Tl, past.Status));
        }

        // Goods without a cost join the same pool: the value is that of the priced part. A customer's goods never have one.
        await SeedManufacturingParentAsync(run, "SYN-DAY-WAITING", 50m);
        var customer = Guid.NewGuid();
        await SeedManufacturingParentAsync(run, "SYN-DAY-CUSTOMER", 20m, StockPartyKind.Counterparty, customer);
        var values = (await DayValueAsync(run, today)).Values!;
        Assert.Equal((85m, (decimal?)350m, 50m, InventoryDayValueStatusV1.Partly), values.Where(value => value.Status == InventoryDayValueStatusV1.Partly)
            .Select(value => (value.Kg, value.Tl, value.UnknownCostKg, value.Status)).Single());
        Assert.Equal((20m, (decimal?)null, customer, "Counterparty"), values.Where(value => value.Status == InventoryDayValueStatusV1.NotOurs)
            .Select(value => (value.Kg, value.Tl, value.OwnerId, value.OwnerKind)).Single());

        async Task<IReadOnlyList<(InventoryDayValuePlaceV1, decimal, decimal?)>> TodayAsync() =>
            [.. (await DayValueAsync(run, today)).Values!.OrderBy(value => value.Place).Select(value => (value.Place, value.Kg, value.Tl))];
    }

    private static async Task<InventoryDayValueAnswerV1> DayValueAsync(Run run, DateOnly day, TimeProvider? clock = null)
    {
        await using var context = run.Context(CompanyA);
        var answer = await new InventoryDayValueReadPort(context, Company(CompanyA), clock ?? TimeProvider.System).ReadAsync(CompanyA, day);
        Assert.Equal((InventoryDayReadOutcomeV1.Available, day, 0), (answer.Outcome, answer.Day, answer.LabelsInOtherUnits));
        return answer;
    }

    private sealed class LaterClock(int days) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => System.GetUtcNow().AddDays(days);
    }
}
