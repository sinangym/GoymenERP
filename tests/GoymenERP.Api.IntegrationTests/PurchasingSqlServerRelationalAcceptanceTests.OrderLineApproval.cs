using GoymenERP.BuildingBlocks.Quantities;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Quantity = GoymenERP.BuildingBlocks.Quantities.Quantity<GoymenERP.Modules.Purchasing.Domain.Quantities.PurchasingQuantityRefusals>;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-031 (ALS-D140, ALS-D141) on real SQL Server: the lines of a mixed order are decided in separate saves, the last decision approves the
/// order and drops the rejected line in the same save; the reload replays every step; the table refuses the preparer's decision on a direct
/// write; the migration's Down refuses (THROW 52667) while a step exists. SENTETIK actors, prices and limits.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    private const string LineDepartmentApprover = "SENTETIK-bolum-sorumlusu";
    private static readonly Guid LineDepartment = Guid.Parse("99000000-0000-4000-8000-000000000031");
    private static readonly PurchasingMutationAudit LineClassifiedAudit =
        new("purchasing.purchase-order.line-classified.v1", "ClassifyLine", "SENTETIK satır türü seçildi");
    private static readonly PurchasingMutationAudit LineDecidedAudit =
        new("purchasing.purchase-order.line-decided.v1", "DecideLine", "SENTETIK satıra karar verildi");

    [SqlServerFact]
    public async Task Line_decisions_approve_the_order_only_when_every_line_is_decided_and_drop_the_rejected_line()
    {
        await using Run run = await Run.StartAsync();
        var (order, goods, expense) = await StoreMixedLineOrderAsync(run, "line-ok");
        await ClassifyAsync(run, "line-ok-classify", order, expense);

        var waiting = await DecideAsync(run, "line-ok-goods", order, goods, OrderApprover, approved: true);
        Assert.Equal((PurchaseOrderStatus.Draft, 5L), (waiting.Status, waiting.Version));

        await using (StoreScope a = run.Store(CompanyA))
        {
            var early = await Assert.ThrowsAsync<PurchasingRuleException>(() => a.Store.MutateOrderAsync(run.Envelope("line-ok-preparer"),
                Hash("line-ok-preparer"), PurchasingCommands.OrderLineDecideV1, order, (item, now) => DecideLine(item, expense, run.Actor, true, now),
                LineDecidedAudit));
            Assert.Equal(PurchasingRuleCodes.OrderSameActor, early.Code);
        }

        var approved = await DecideAsync(run, "line-ok-expense", order, expense, LineDepartmentApprover, approved: false);
        Assert.Equal((PurchaseOrderStatus.Approved, 6L, OrderApprover), (approved.Status, approved.Version, approved.Approval!.ApprovedBy));

        Assert.Equal(4m, await run.ScalarAsync<decimal>("SELECT Cancelled FROM purchasing.PurchaseOrderLines WHERE LineId = @id", ("@id", expense)));
        Assert.Equal(0m, await run.ScalarAsync<decimal>("SELECT Cancelled FROM purchasing.PurchaseOrderLines WHERE LineId = @id", ("@id", goods)));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrderLineApprovalEvents WHERE OrderId = @id", ("@id", order)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'purchasing.purchase-order.line-decided.v1' "
            + "AND EntityId = @id", ("@id", order.ToString("D"))));
        await using (StoreScope a = run.Store(CompanyA))
        {
            var reloaded = (await a.Store.FindOrderAsync(order))!.Order;
            Assert.True(reloaded.Lines.Single(line => line.Id == expense).IsDropped);
            Assert.Equal(["SENTETIK gerek yok"], reloaded.LineDecisionHistory.Where(item => !item.Approved).Select(item => item.Reason));
        }

        await using (StoreScope b = run.Store(CompanyB))
            Assert.Null(await b.Store.FindOrderAsync(order));
    }

    [SqlServerFact]
    public async Task An_order_whose_lines_are_all_rejected_returns_to_its_preparer_in_the_last_decisions_save()
    {
        await using Run run = await Run.StartAsync();
        var (order, goods, expense) = await StoreMixedLineOrderAsync(run, "line-no");
        await ClassifyAsync(run, "line-no-classify", order, expense);
        await DecideAsync(run, "line-no-goods", order, goods, OrderApprover, approved: false);

        var returned = await DecideAsync(run, "line-no-expense", order, expense, LineDepartmentApprover, approved: false);

        Assert.Equal((PurchaseOrderStatus.Draft, LineDepartmentApprover), (returned.Status, returned.Rejection!.RejectedBy));
        await using StoreScope a = run.Store(CompanyA);
        var reloaded = (await a.Store.FindOrderAsync(order))!.Order;
        Assert.Equal(returned.Rejection, reloaded.Rejection);
        Assert.All(reloaded.Lines, line => Assert.True(line.CancelledQuantity.IsZero));
    }

    [SqlServerFact]
    public async Task A_new_delivery_date_between_two_line_decisions_keeps_the_recorded_one()
    {
        await using Run run = await Run.StartAsync();
        var (order, goods, expense) = await StoreMixedLineOrderAsync(run, "line-date");
        await ClassifyAsync(run, "line-date-classify", order, expense);
        await DecideAsync(run, "line-date-goods", order, goods, OrderApprover, approved: true);
        await using (StoreScope a = run.Store(CompanyA))
            await a.Store.MutateOrderAsync(run.Envelope("line-date-schedule"), Hash("line-date-schedule"), PurchasingCommands.OrderLineScheduleV1, order,
                (item, now) => item.SetLineDeliverySchedule(item.Version, goods, [KgSlice(10m, ScheduleD2)], run.Actor, now), LineScheduleSet);

        var approved = await DecideAsync(run, "line-date-expense", order, expense, LineDepartmentApprover, approved: true);

        Assert.Equal(PurchaseOrderStatus.Approved, approved.Status);
        await using StoreScope reload = run.Store(CompanyA);
        Assert.Equal(2, (await reload.Store.FindOrderAsync(order))!.Order.LineDecisionHistory.Count);
    }

    [SqlServerFact]
    public async Task One_approval_of_the_whole_order_drops_the_line_rejected_before_the_setting_was_turned_off()
    {
        await using Run run = await Run.StartAsync();
        var (order, goods, expense) = await StoreMixedLineOrderAsync(run, "line-off");
        await ClassifyAsync(run, "line-off-classify", order, expense);
        await DecideAsync(run, "line-off-expense", order, expense, LineDepartmentApprover, approved: false);

        await using (StoreScope a = run.Store(CompanyA))
            await a.Store.MutateOrderAsync(run.Envelope("line-off-approve", actor: OrderApprover), Hash("line-off-approve"), PurchasingCommands.OrderApproveV1,
                order, (item, now) => item.Approve(item.Version, OrderApprover, now, item.Money!.CurrencyId,
                    new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>()), LineDecidedAudit);

        Assert.Equal(4m, await run.ScalarAsync<decimal>("SELECT Cancelled FROM purchasing.PurchaseOrderLines WHERE LineId = @id", ("@id", expense)));
        Assert.Equal(0m, await run.ScalarAsync<decimal>("SELECT Cancelled FROM purchasing.PurchaseOrderLines WHERE LineId = @id", ("@id", goods)));
        await using StoreScope reload = run.Store(CompanyA);
        var reloaded = (await reload.Store.FindOrderAsync(order))!.Order;
        Assert.Equal((PurchaseOrderStatus.Approved, true), (reloaded.Status, reloaded.Lines.Single(line => line.Id == expense).IsDropped));
    }

    [SqlServerFact]
    public async Task Two_approvers_deciding_at_the_same_version_record_one_decision()
    {
        await using Run run = await Run.StartAsync();
        var (order, goods, expense) = await StoreMixedLineOrderAsync(run, "line-race");
        await ClassifyAsync(run, "line-race-classify", order, expense);

        var outcomes = await Task.WhenAll(Attempt("line-race-a", goods, OrderApprover), Attempt("line-race-b", expense, LineDepartmentApprover));

        Assert.Single(outcomes, failure => failure is null);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM purchasing.PurchaseOrderLineApprovalEvents WHERE OrderId = @id AND Decision = 1", ("@id", order)));

        async Task<Exception?> Attempt(string key, Guid line, string actor)
        {
            await using StoreScope a = run.Store(CompanyA);
            return await Record.ExceptionAsync(() => a.Store.MutateOrderAsync(run.Envelope(key, actor: actor), Hash(key),
                PurchasingCommands.OrderLineDecideV1, order, (item, now) => item.DecideLine(4, line, PurchaseOrderLineApprovalStep.Owner, true, actor,
                    null, now, new(1000m, 5000m), item.Money!.CurrencyId, new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>()), LineDecidedAudit));
        }
    }

    [SqlServerFact]
    public async Task The_line_approval_migrations_Down_passes_without_steps_and_refuses_while_a_step_exists()
    {
        await using Run run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddPurchaseOrderLineApprovals().DownOperations[0]).Sql;
        var (order, _, expense) = await StoreMixedLineOrderAsync(run, "line-down");
        await run.ExecuteAsync(guard);

        await ClassifyAsync(run, "line-down-classify", order, expense);

        Assert.Equal(52667, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        const string decide = "INSERT INTO purchasing.PurchaseOrderLineApprovalEvents (CompanyId, OrderId, OrderVersionAfter, LineId, Decision, Kind, "
            + "DepartmentId, Step, Approved, Outcome, Reason, PreparedBy, RecordedBy, RecordedAtUtc, CorrelationId) SELECT CompanyId, OrderId, 99, "
            + "LineId, 1, Kind, DepartmentId, 1, {0}, 1, NULL, PreparedBy, {1}, RecordedAtUtc, CorrelationId "
            + "FROM purchasing.PurchaseOrderLineApprovalEvents WHERE OrderId = @id";
        // The preparer's own decision, and a rejection without a reason.
        foreach (var sql in new[] { string.Format(null, decide, "1", "PreparedBy"), string.Format(null, decide, "0", "N'SENTETIK-other'") })
        {
            var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(sql, ("@id", order)));
            Assert.Contains("CK_PurchaseOrderLineApprovalEvents_Event", refused.Message, StringComparison.Ordinal);
        }
    }

    private static async Task<(Guid Order, Guid Goods, Guid Expense)> StoreMixedLineOrderAsync(Run run, string key)
    {
        Owners owners = Owners.For(CompanyA);
        var now = DateTimeOffset.UtcNow;
        var order = PurchaseOrder.Create(Guid.NewGuid(), CompanyA, owners.Party,
            PurchaseOrderMoney.Of(Guid.NewGuid(), "SNT", Guid.NewGuid(), 1, 2), now, run.Actor);
        var price = new PurchaseOrderLinePrice(5m, KgUnit);
        var goods = order.AddLine(1, Guid.NewGuid(), Guid.NewGuid(), KgUnit, Quantity.Of(10m, QuantityUnit.Kilogram), null, price, now).Id;
        var expense = order.AddLine(2, Guid.NewGuid(), Guid.NewGuid(), KgUnit, Quantity.Of(4m, QuantityUnit.Kilogram), null, price, true, now).Id;
        await using StoreScope a = run.Store(CompanyA);
        await a.Store.StoreOrderAsync(run.Envelope(key + "-create"), Hash(key + "-create"), owners.Account, Day, () => order, VersionsOf(order));
        return (order.Id, goods, expense);
    }

    private static async Task ClassifyAsync(Run run, string key, Guid order, Guid line)
    {
        await using StoreScope a = run.Store(CompanyA);
        await a.Store.MutateOrderAsync(run.Envelope(key), Hash(key), PurchasingCommands.OrderLineClassifyV1, order,
            (item, now) => item.ClassifyLine(item.Version, line, PurchaseOrderLineApprovalKind.Department, LineDepartment, run.Actor, now), LineClassifiedAudit);
    }

    private static async Task<PurchaseOrder> DecideAsync(Run run, string key, Guid order, Guid line, string actor, bool approved)
    {
        await using StoreScope a = run.Store(CompanyA);
        return (await a.Store.MutateOrderGuardedAsync(run.Envelope(key, actor: actor), Hash(key), PurchasingCommands.OrderLineDecideV1, order,
            (item, now) => DecideLine(item, line, actor, approved, now), LineDecidedAudit, _ => Task.CompletedTask))!.Order.Order;
    }

    private static void DecideLine(PurchaseOrder order, Guid line, string actor, bool approved, DateTimeOffset now) =>
        order.DecideLine(order.Version, line, PurchaseOrderLineApprovalStep.Owner, approved, actor, approved ? null : "SENTETIK gerek yok", now,
            new(1000m, 5000m), order.Money!.CurrencyId, new Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms>());
}
