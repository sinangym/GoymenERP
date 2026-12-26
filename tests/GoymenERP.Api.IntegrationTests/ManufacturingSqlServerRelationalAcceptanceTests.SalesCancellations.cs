using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Plans;
using GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;
using GoymenERP.Modules.Manufacturing.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// URT-D113 on a REAL SQL Server: Sales's cancellation makes the linked production wait in the cancellation's own transaction. What started
/// goes on, what did not start waits, and the plan's own commands carry the planner's decision.
/// </summary>
public sealed partial class ManufacturingSqlServerRelationalAcceptanceTests
{
    private static readonly Guid NextSalesOrder = Guid.Parse("50000000-0000-0000-0000-00000000b004");

    /// <summary>What Sales's store does: its open connection and transaction, given to the participant.</summary>
    private static async Task<int> CancelSalesOrderAsync(Run run, Guid company, bool commit = true, Func<Task>? beforeCommit = null)
    {
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        var context = new CompanyContext();
        context.Set(company);
        var held = await new ManufacturingSalesCancellationParticipant(TimeProvider.System, new SalesOrderLineSerializationLockHostBinder(context))
            .HoldLinkedProductionAsync(connection, transaction, company, LinkedSalesOrder, [OtherSalesLine, LinkedSalesLine], Metadata(run));
        if (beforeCommit is not null) await beforeCommit();
        if (commit) await transaction.CommitAsync();
        else await transaction.RollbackAsync();
        return held;
    }

    private static async Task LinkAsync(Run run, params Guid[] plans)
    {
        await using var store = run.Store(CompanyA);
        foreach (var id in plans)
            await store.SalesOrderLinks.ChangeSalesOrderLinkAsync(id, (await store.Plans.FindPlanAsync(id))!.Version, 0, SalesLink(run, LinkedSalesLine), Metadata(run));
    }

    private static async Task<ManufacturingWriteOutcome> IssueAsync(Run run, Guid orderId, long version)
    {
        await using var store = run.Store(CompanyA);
        return await store.Orders.IssueInputAsync(orderId, version, Guid.NewGuid(), RollA, Kg(1_000m), At.AddHours(2), Metadata(run));
    }

    private static async Task RequireUndecidedAsync(Func<Task> step) =>
        Assert.Equal(ManufacturingRuleCodes.PlanSalesCancellationUndecided, (await Assert.ThrowsAsync<ManufacturingRuleException>(step)).Code);

    [SqlServerFact]
    public async Task Production_of_a_cancelled_sales_order_goes_on_when_started_and_waits_for_its_planner_when_not()
    {
        await using var run = await Run.StartAsync();
        var workCenter = await run.WorkCenterOfAsync(CompanyA);
        ProductionPlan draft = NewPlan(CompanyA, workCenter), unwanted = NewPlan(CompanyA, workCenter), unlinked = NewPlan(CompanyA, workCenter);
        await using (var store = run.Store(CompanyA))
            foreach (var plan in new[] { draft, unwanted, unlinked })
            {
                await store.Plans.SavePlanAsync(plan, Metadata(run));
                await store.DueDates.ChangeDueDateAsync(plan.Id, 1, 0, TerminDay, TerminToday, Metadata(run));
            }

        var (waiting, waitingOrder) = await run.ApprovedOrderAsync(CompanyA);
        var (started, startedOrder) = await run.ApprovedOrderAsync(CompanyA);
        await LinkAsync(run, draft.Id, unwanted.Id, waiting.Id, started.Id);
        await IssueAsync(run, startedOrder, 1);

        // Another company's cancellation and one that rolls back leave nothing behind.
        Assert.Equal(0, await CancelSalesOrderAsync(run, CompanyB));
        Assert.Equal(4, await CancelSalesOrderAsync(run, CompanyA, commit: false));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.SalesCancellations"));
        Assert.Equal(4, await CancelSalesOrderAsync(run, CompanyA));
        Assert.Equal(0, await CancelSalesOrderAsync(run, CompanyA));

        await using (var store = run.Store(CompanyA))
        {
            var read = await store.Corrections.ReadUndecidedSalesCancellationsAsync(null);
            Assert.False(read.HasMore);
            Assert.Equal(new[] { (draft.Id, (Guid?)null, false), (unwanted.Id, null, false), (waiting.Id, waitingOrder, false), (started.Id, startedOrder, true) }
                    .OrderBy(item => item.Item1), read.Items.Select(item => (item.PlanId, item.OrderId, item.ProductionStarted)).OrderBy(item => item.PlanId));
            Assert.All(read.Items, item => Assert.Equal((LinkedSalesOrder, LinkedSalesLine), (item.SalesOrderId, item.SalesOrderLineId)));
            Assert.Equal(waitingOrder, Assert.Single((await store.Corrections.ReadUndecidedSalesCancellationsAsync(waiting.Id)).Items).OrderId);
        }

        await using (var other = run.Store(CompanyB))
            Assert.Empty((await other.Corrections.ReadUndecidedSalesCancellationsAsync(null)).Items);

        // What started goes on; an approval and a first issue wait. A plan of no order is not touched.
        await IssueAsync(run, startedOrder, 2);
        await RequireUndecidedAsync(() => IssueAsync(run, waitingOrder, 1));
        await using (var store = run.Store(CompanyA))
            await RequireUndecidedAsync(() => store.Plans.ApprovePlanAsync(draft.Id, 1, run.Approver, At, Metadata(run)));
        await using (var store = run.Store(CompanyA))
            await store.Plans.ApprovePlanAsync(unlinked.Id, 1, run.Approver, At, Metadata(run));

        // Another order: transferred. Stock: the link removed. Released: the plan cancelled.
        await using (var store = run.Store(CompanyA))
        {
            await store.SalesOrderLinks.ChangeSalesOrderLinkAsync(draft.Id, 1, 1, SalesLink(run, OtherSalesLine) with { SalesOrderId = NextSalesOrder }, Metadata(run));
            await store.Plans.ApprovePlanAsync(draft.Id, 1, run.Approver, At, Metadata(run));
            await store.Orders.CreateOrderAsync(Guid.NewGuid(), draft.Id, Metadata(run));
            await store.SalesOrderLinks.ChangeSalesOrderLinkAsync(waiting.Id, waiting.Version, 1, null, Metadata(run));
            await store.Lifecycle.CancelPlanAsync(unwanted.Id, 1, run.Actor, At, "SENTETIK sipariş iptali", Metadata(run));
        }

        await IssueAsync(run, waitingOrder, 1);
        foreach (var (plan, decision) in new[] { (draft.Id, ManufacturingSalesCancellationDecisionV1.Transferred), (waiting.Id, ManufacturingSalesCancellationDecisionV1.KeptForStock),
                     (unwanted.Id, ManufacturingSalesCancellationDecisionV1.Released) })
            Assert.Equal((int)decision, await run.ScalarAsync<int>(
                "SELECT Decision FROM manufacturing.SalesCancellations WHERE PlanId = @p AND DecidedAtUtc IS NOT NULL AND DecidedBy = @a",
                ("@p", plan), ("@a", run.Actor.ToString("D"))));
        await using (var store = run.Store(CompanyA))
            Assert.Equal(started.Id, Assert.Single((await store.Corrections.ReadUndecidedSalesCancellationsAsync(null)).Items).PlanId);
        Assert.Equal((4, 3), (await AuditCountAsync(run, "manufacturing.plan.sales-order-cancelled.v1"), await AuditCountAsync(run, "manufacturing.plan.sales-cancellation-decided.v1")));
    }

    [SqlServerFact]
    public async Task A_first_issue_racing_the_cancellation_never_starts_the_production()
    {
        await using var run = await Run.StartAsync();
        var (plan, orderId) = await run.ApprovedOrderAsync(CompanyA);
        await LinkAsync(run, plan.Id);
        Task<ManufacturingWriteOutcome>? issue = null;
        await CancelSalesOrderAsync(run, CompanyA, beforeCommit: async () =>
        {
            issue = IssueAsync(run, orderId, 1);
            // It read the order before the cancellation committed and waits for the row; a slower one meets the rule itself.
            await Task.WhenAny(issue, Task.Delay(TimeSpan.FromSeconds(2)));
        });
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => issue!);
        Assert.True(refused is ManufacturingStoreException { Code: ManufacturingStoreCodes.ConcurrentChange }
            or ManufacturingRuleException { Code: ManufacturingRuleCodes.PlanSalesCancellationUndecided }, refused.ToString());
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.Facts"));
    }

    /// <summary>URT-D113: a plan linked while its order is being cancelled either waits for its planner or is not linked at all.</summary>
    [SqlServerFact]
    public async Task A_plan_linked_while_the_order_is_cancelled_never_escapes_in_either_order()
    {
        await using var run = await Run.StartAsync();
        ProductionPlan first = NewPlan(CompanyA, await run.WorkCenterOfAsync(CompanyA)), second = NewPlan(CompanyA, await run.WorkCenterOfAsync(CompanyA));
        await using (var store = run.Store(CompanyA))
            foreach (var plan in new[] { first, second }) await store.Plans.SavePlanAsync(plan, Metadata(run));

        // The link holds the line: the cancellation waits for it and then finds the plan.
        Task<int>? cancellation = null;
        await LinkUnderLockAsync(first, async () =>
        {
            cancellation = CancelSalesOrderAsync(run, CompanyA);
            Assert.NotSame(cancellation, await Task.WhenAny(cancellation, Task.Delay(TimeSpan.FromSeconds(1))));
        });
        Assert.Equal(1, await cancellation!);

        // The cancellation holds the line: the link waits for it and then sees a cancelled order.
        Task? link = null;
        var cancelled = false;
        await CancelSalesOrderAsync(run, CompanyA, beforeCommit: async () =>
        {
            link = LinkUnderLockAsync(second, () => cancelled
                ? throw new ManufacturingRuleException(ManufacturingRuleCodes.PlanSalesOrderLineNotApproved, "SENTETIK iptal") : Task.CompletedTask);
            Assert.NotSame(link, await Task.WhenAny(link, Task.Delay(TimeSpan.FromSeconds(1))));
            cancelled = true;
        });
        Assert.Equal(ManufacturingRuleCodes.PlanSalesOrderLineNotApproved, (await Assert.ThrowsAsync<ManufacturingRuleException>(() => link!)).Code);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.Plans WHERE Id = @p AND SalesOrderId IS NOT NULL", ("@p", second.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.SalesCancellations"));

        async Task LinkUnderLockAsync(ProductionPlan plan, Func<Task> underLock)
        {
            await using var store = run.Store(CompanyA);
            await store.SalesOrderLinks.ChangeSalesOrderLinkAsync(plan.Id, 1, 0, SalesLink(run, LinkedSalesLine), Metadata(run), _ => underLock());
        }
    }

    [SqlServerFact]
    public async Task The_sales_cancellation_migrations_Down_passes_without_a_cancellation_and_refuses_while_one_is_recorded()
    {
        await using var run = await Run.StartAsync();
        var (plan, _) = await run.ApprovedOrderAsync(CompanyA);
        await LinkAsync(run, plan.Id);
        var guard = Assert.IsType<SqlOperation>(new AddSalesCancellationDecisions().DownOperations[0]).Sql;
        Assert.Equal(1, await run.ScalarAsync<int>(guard + "; SELECT 1"));
        await CancelSalesOrderAsync(run, CompanyA);
        Assert.Equal(52802, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT 1"))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.SalesCancellations"));
    }

    private static Task<int> AuditCountAsync(Run run, string type) =>
        run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = @t", ("@t", type));
}
