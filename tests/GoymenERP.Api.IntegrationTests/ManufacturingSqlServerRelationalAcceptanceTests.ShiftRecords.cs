using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Orders;
using GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;
using GoymenERP.Modules.Manufacturing.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class ManufacturingSqlServerRelationalAcceptanceTests
{
    /// <summary>URT-D125 with the host's own store and Organization's default calendar (Monday to Friday 08:00-16:00 Istanbul).</summary>
    [SqlServerFact]
    public async Task Facts_of_every_order_of_a_line_are_read_by_the_shift_they_happened_in()
    {
        await using var run = await Run.StartAsync();
        var workCenter = await run.WorkCenterOfAsync(CompanyA);
        var (_, first) = await run.ApprovedOrderAsync(CompanyA);
        var (_, second) = await run.ApprovedOrderAsync(CompanyA);
        var day = DateOnly.FromDateTime(At.UtcDateTime).AddDays(1);
        while (day.DayOfWeek != DayOfWeek.Monday) day = day.AddDays(1);
        DateTimeOffset Utc(int hour) => new(day.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero);
        var guard = Assert.IsType<SqlOperation>(new AddProductionFactShifts().DownOperations[0]).Sql;
        Guid worked = Guid.NewGuid(), output = Guid.NewGuid(), overtime = Guid.NewGuid(), unknown = Guid.NewGuid();

        // Recorded without a calendar, as every fact before this migration.
        await using (var store = run.Store(CompanyA))
            await store.Orders.IssueInputAsync(second, 1, unknown, RollB, Kg(100m), Utc(8), Metadata(run));
        Assert.Equal(1, await run.ScalarAsync<int>(guard + "; SELECT 1"));

        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var store = scope.ServiceProvider.GetRequiredService<ManufacturingStore>();
            await store.IssueInputAsync(first, 1, worked, RollA, Kg(1_000m), Utc(6), Metadata(run));
            await store.DeclareOutputAsync(first, 2, output, RollA, OutputClass.GoodProduct, Kg(400m), Utc(7), Metadata(run));
            await store.IssueInputAsync(first, 3, overtime, RollA, Kg(50m), Utc(15), Metadata(run));
        }

        await using (var store = run.Store(CompanyA))
        {
            var facts = await store.Corrections.ReadShiftFactsAsync(workCenter, day, Utc(0).AddHours(-3), Utc(21), 10);
            Assert.Equal(new[] { (worked, first, "InputIssue", 1_000m), (output, first, "OutputDeclaration", 400m), (unknown, second, "InputIssue", 100m), (overtime, first, "InputIssue", 50m) },
                facts.Select(fact => (fact.FactId, fact.OrderId, fact.Kind, fact.Kg)));
            Assert.Equal([new TimeOnly(8, 0), new TimeOnly(8, 0), null, null], facts.Select(fact => fact.Shift?.Start));
            Assert.Null(facts[2].Shift);
            Assert.Equal((day, (TimeOnly?)null), (facts[3].Shift!.Day, facts[3].Shift!.End));
            Assert.All(facts, fact => Assert.True(fact.RecordedAtUtc != fact.OccurredAtUtc));
            Assert.Empty(await store.Corrections.ReadShiftFactsAsync(workCenter, day.AddDays(1), Utc(21), Utc(21).AddDays(1), 10));
            Assert.Empty(await store.Corrections.ReadShiftFactsAsync(Guid.NewGuid(), day, Utc(0).AddHours(-3), Utc(21), 10));
        }

        await using (var other = run.Store(CompanyB))
            Assert.Empty(await other.Corrections.ReadShiftFactsAsync(workCenter, day, Utc(0).AddHours(-3), Utc(21), 10));
        Assert.Equal(52803, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT 1"))).Number);
    }
}
