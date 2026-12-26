using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>Inventory's production cost events in Accounting's own table. Every value is SENTETIK.</summary>
public sealed partial class ManufacturingCostDifferenceSqlServerRelationalAcceptanceTests
{
    private static readonly Guid CostOrder = Guid.Parse("a7260000-0000-4000-8000-000000000001"), CostMovement = Guid.Parse("a7260000-0000-4000-8000-000000000002"),
        CostGeneration = Guid.Parse("a7260000-0000-4000-8000-000000000003"), CostPart = Guid.Parse("a7260000-0000-4000-8000-000000000004");

    /// <summary>
    /// 600 kg wait for their cost; revision 2 brings 18,000 TL which the close gives out. Replays change nothing, a contradiction is refused,
    /// the other company sees nothing, no journal is made and the migration does not roll back over the facts.
    /// </summary>
    [SqlServerFact]
    public async Task Production_costs_are_kept_once_a_revision_completes_them_and_no_voucher_is_made()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddProductionCostFacts().DownOperations[0]).Sql;
        Assert.Equal(1, await run.Scalar<int>(guard + "\nSELECT 1;"));

        var close = CostClose();
        await Deliver(close);
        var waiting = CostMaterial(1, null);
        await Deliver(waiting); await Deliver(waiting);
        var held = Assert.Single((await Read(TestCompanyIds.CompanyA)).Orders);
        Assert.Equal([ProductionCostReasons.Cost, ProductionCostReasons.Left, ProductionCostReasons.Material], held.Reasons);

        await Deliver(CostMaterial(2, 18000));
        var view = await Read(TestCompanyIds.CompanyA);
        Assert.Equal(("0.00", false), (view.WorkInProgress, view.HasUnknownCost));
        Assert.Equal(("600", "18000.00", "18000.00", 0), (view.Orders[0].IssuedKg, view.Orders[0].Material, view.Orders[0].Closed, view.Orders[0].Reasons.Count));

        foreach (var conflict in new[] { CostMaterial(2, 17000), CostMaterial(3, 18000, kg: "601"), CostMaterial(3, 18000, order: Guid.NewGuid()), waiting with { PayloadJson = CostMaterial(1, 5).PayloadJson } })
            Assert.Equal("production_cost_source_conflict", (await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => Deliver(conflict))).Code);
        await Deliver(close);
        Assert.Equal((3, 0), (await run.Count("accounting.ProductionCostFacts"), await run.Count("accounting.Journals")));
        Assert.Empty((await Read(TestCompanyIds.CompanyB)).Orders);

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.Scalar<int>(guard + "\nSELECT 1;"));
        Assert.Equal((52726, 3), (refused.Number, await run.Count("accounting.ProductionCostFacts")));

        Task Deliver(WorkInboxEventV1 envelope) => DeliverCost(run, envelope);

        async Task<AccountingProductionCostOverviewV1> Read(Guid company)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(company);
            return await scope.ServiceProvider.GetRequiredService<IAccountingProductionCostStoreV1>().ReadAsync();
        }
    }

    /// <summary>
    /// Revision 1 does not know the class; revisions 2 and 3 arrive together and contradict each other. One stands, the other is refused, however
    /// they meet. The real migrator then stops over the facts and goes down and up again without them.
    /// </summary>
    [SqlServerFact]
    public async Task Racing_revisions_that_contradict_each_other_leave_one_and_the_migration_goes_down_and_up_only_when_empty()
    {
        await using var run = await Run.StartAsync();
        await DeliverCost(run, CostMaterial(1, null, accountClass: "Unknown"));
        var answers = await Task.WhenAll(
            Record.ExceptionAsync(() => Task.Run(() => DeliverCost(run, CostMaterial(2, 18000, accountClass: "Trade")))),
            Record.ExceptionAsync(() => Task.Run(() => DeliverCost(run, CostMaterial(3, 18000, accountClass: "Production")))));
        Assert.Single(answers, answer => answer is null);
        Assert.Equal("production_cost_source_conflict", Assert.IsType<OutboxPermanentFailureException>(Assert.Single(answers, answer => answer is not null)).Code);
        Assert.Equal(2, await run.Count("accounting.ProductionCostFacts"));

        await using var scope = run.Scope();
        var migrations = scope.Db.Database.GetMigrations().ToArray();
        var before = migrations[Array.IndexOf(migrations, "20261223173602_AddProductionCostFacts") - 1];
        var migrator = scope.Db.GetService<IMigrator>();
        Assert.Equal(52726, (await Assert.ThrowsAsync<SqlException>(() => migrator.MigrateAsync(before))).Number);
        Assert.Equal(2, await run.Count("accounting.ProductionCostFacts"));
        await run.Scalar<int>("DELETE FROM accounting.ProductionCostFacts; SELECT 1;");
        await migrator.MigrateAsync(before);
        Assert.Equal(0, await Tables());
        await migrator.MigrateAsync();
        Assert.Equal(1, await Tables());

        Task<int> Tables() => run.Scalar<int>("SELECT COUNT(*) FROM sys.tables WHERE object_id = OBJECT_ID(N'accounting.ProductionCostFacts')");
    }

    private static async Task DeliverCost(Run run, WorkInboxEventV1 envelope)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(envelope.CompanyId);
        await scope.ServiceProvider.GetRequiredService<AccountingProductionCostInboxConsumerV1>().HandleAsync(envelope, CancellationToken.None);
    }

    private static class ProductionCostReasons
    {
        internal const string Cost = "manufacturing_cost_pending", Material = "manufacturing_material_cost_pending", Left = "manufacturing_left_unexplained";
    }

    private static WorkInboxEventV1 CostMaterial(long revision, int? tl, string kg = "600", Guid? order = null, string accountClass = "Production") => CostEvent(AccountingProductionCostInboxV1.MaterialEventType, new
    {
        companyId = TestCompanyIds.CompanyA, orderId = order ?? CostOrder, movementId = CostMovement, revision, direction = "Issue", sourceMovementId = (Guid?)null, labelId = CostPart,
        productId = CostPart, locationId = CostPart, ownerKind = "Company", ownerId = TestCompanyIds.CompanyA, quantityKg = kg, tlStatus = tl is null ? "Waiting" : "Known",
        tlAmount = tl is null ? null : new { numerator = $"{tl}", denominator = "1" }, tlAmountRounded = tl is null ? null : $"{tl}.0000", accountClass, origin = "Period",
        occurredAtUtc = "2026-12-24T10:00:00Z", correlationId = "SENTETIK",
    });

    private static WorkInboxEventV1 CostClose() => CostEvent(AccountingProductionCostInboxV1.OutputEventType, new
    {
        companyId = TestCompanyIds.CompanyA, orderId = CostOrder, generationId = CostGeneration, revision = 1, state = "Recognized", costScope = "MaterialOnly", inputTotalTl = "18000.00",
        inputs = new[] { new { movementId = CostMovement, direction = "Issue", quantityKg = "600" } },
        outputs = new[] { new { outputId = CostPart, movementId = CostPart, labelId = CostPart, productId = CostPart, accountClass = "FinishedProduced", quantityKg = "580", tlAmount = "18000.00" } },
        scrap = Array.Empty<object>(), consumedTlDifference = "0.00", occurredAtUtc = "2026-12-24T12:00:00Z", correlationId = "SENTETIK",
    });

    private static WorkInboxEventV1 CostEvent(string type, object body) => new(AccountingProductionCostInboxV1.SourceName, Guid.NewGuid(), TestCompanyIds.CompanyA, type, 1,
        JsonSerializer.Serialize(body), new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero), "SENTETIK", null);
}
