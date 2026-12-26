using GoymenERP.BuildingBlocks.Quantities;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Services;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-031 part 5 (ALS-D140, ALS-D158, ALS-D164) on real SQL Server: the lines of a service order bound to an
/// order are decided in separate saves, the order's own approval drops the refused lines in the documents' one save, and every reload replays
/// the recorded steps. SENTETIK actors, prices and limits.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_refused_line_of_a_bound_service_order_is_dropped_by_the_orders_approval_in_one_save()
    {
        await using Run run = await Run.StartAsync();
        var draft = ServiceDraft(run);
        var f = await MixedLineSourcesAsync(run, draft with { Lines = [draft.Lines[0], draft.Lines[0] with { LineId = Guid.NewGuid() }] });
        var (order, goods, kept, refused) = (f.Parent.Order.Id, f.Parent.Order.Lines[0].Id, f.Service.Lines[0].LineId, f.Service.Lines[1].LineId);
        await ClassifyAsync(run, "service-line-kind-1", order, kept);
        await ClassifyAsync(run, "service-line-kind-2", order, refused);
        await DecideAsync(run, "service-line-goods", order, goods, OrderApprover, approved: true);
        await DecideAsync(run, "service-line-kept", order, kept, LineDepartmentApprover, approved: true);
        var last = await DecideAsync(run, "service-line-refused", order, refused, LineDepartmentApprover, approved: false);
        Assert.Equal((PurchaseOrderStatus.Draft, 8L), (last.Status, last.Version));

        var receipt = await CompleteAsync(run, f, "service-line-complete", 8);

        var child = Assert.Single(receipt.Original.Children).After;
        Assert.Equal((PurchaseServiceOrderStatus.Approved, false), (child.Status, child.IsDropped));
        Assert.Equal([false, true], child.Lines.Select(line => line.Rejected));
        await using (StoreScope a = run.Store(CompanyA))
        {
            var reloaded = (await a.Store.FindOrderWithServiceLinesAsync(order))!.Order;
            Assert.Equal((PurchaseOrderStatus.Approved, 9L, 3), (reloaded.Status, reloaded.Version, reloaded.LineDecisionHistory.Count));
            Assert.Equal([false, false, true], reloaded.ApprovalLines().Select(line => line.IsDropped));
        }

        await using (var service = ServiceScope(run, CompanyA))
            Assert.Equal([false, true], (await service.Store.ReadAsync(f.Service.OrderId, default))!.Lines.Select(line => line.Rejected));
        Assert.Equal(4, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrderServiceLineApprovalEvents WHERE OrderId = @id", ("@id", order)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrderLineApprovalEvents WHERE OrderId = @id", ("@id", order)));
        await using (StoreScope a = run.Store(CompanyA))
        {
            // The same lookup "Onaylarım" opens a service line with.
            var text = refused.ToString("D");
            Assert.Equal(order, await (from member in a.Context.OrderServiceMemberships.AsNoTracking()
                                       join revision in a.Context.ServiceOrderRevisions.AsNoTracking()
                                           on new { member.CompanyId, OrderId = member.ServiceOrderId } equals new { revision.CompanyId, revision.OrderId }
                                       where member.CompanyId == CompanyA && revision.SnapshotJson.Contains(text)
                                       select (Guid?)member.OrderId).Distinct().SingleOrDefaultAsync());
        }

        await using StoreScope b = run.Store(CompanyB);
        Assert.Null(await b.Store.FindOrderWithServiceLinesAsync(order));
    }

    [SqlServerFact]
    public async Task One_refused_line_of_a_bound_subcontract_drops_the_whole_document_and_the_order_goes_on()
    {
        await using Run run = await Run.StartAsync();
        var draft = ServiceDraft(run);
        var line = draft.Lines[0] with { Tax = new(true, 20m, null, false, null, null, 1) };
        var f = await MixedLineSourcesAsync(run, draft with { Kind = PurchaseServiceOrderKind.OwnMaterialSubcontract,
            Lines = [line, line with { LineId = Guid.NewGuid() }],
            Materials = [new(Guid.NewGuid(), "1", Guid.NewGuid(), "1", 10m)], ExpectedOutputs = [new(Guid.NewGuid(), "1", 9m)] });
        var order = f.Parent.Order.Id;
        foreach (var (item, index) in f.Service.Lines.Select((item, index) => (item, index))) await ClassifyAsync(run, "fason-kind-" + index, order, item.LineId);
        await DecideAsync(run, "fason-goods", order, f.Parent.Order.Lines[0].Id, OrderApprover, approved: true);
        await DecideAsync(run, "fason-refused", order, f.Service.Lines[0].LineId, LineDepartmentApprover, approved: false);
        Assert.True(await run.ScalarAsync<bool>("SELECT WholeDocument FROM purchasing.PurchaseOrderServiceLineApprovalEvents WHERE OrderId = @id AND Decision = 1", ("@id", order)));

        var receipt = await CompleteAsync(run, f, "fason-complete", 7);

        Assert.True(Assert.Single(receipt.Original.Children).After.IsDropped);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id AND Reason LIKE N'%bütün fason belge düştü%'",
            ("@id", f.Service.OrderId.ToString("D"))));
        await using StoreScope a = run.Store(CompanyA);
        var reloaded = (await a.Store.FindOrderWithServiceLinesAsync(order))!.Order;
        Assert.Equal(PurchaseOrderStatus.Approved, reloaded.Status);
        Assert.Equal([false, true, true], reloaded.ApprovalLines().Select(item => item.IsDropped));
    }

    [SqlServerFact]
    public async Task Who_prepared_or_revised_a_bound_service_order_is_refused_and_a_refusal_with_a_waiting_sibling_returns_the_order()
    {
        const string serviceMaker = "SENTETIK-service-maker", taxEditor = "SENTETIK-tax-editor";
        await using Run run = await Run.StartAsync();
        var draft = ServiceDraft(run);
        var line = draft.Lines[0] with { Tax = new(true, 20m, null, false, null, null, 1) };
        var f = await MixedLineSourcesAsync(run, draft with { Kind = PurchaseServiceOrderKind.OwnMaterialSubcontract, PreparedBy = serviceMaker,
            Lines = [line, line with { LineId = Guid.NewGuid() }],
            Materials = [new(Guid.NewGuid(), "1", Guid.NewGuid(), "1", 10m)], ExpectedOutputs = [new(Guid.NewGuid(), "1", 9m)] });
        var (order, goods, refused, waiting) = (f.Parent.Order.Id, f.Parent.Order.Lines[0].Id, f.Service.Lines[0].LineId, f.Service.Lines[1].LineId);
        await using (var child = ServiceScope(run, CompanyA))
        {
            var tax = new PurchaseServiceTax(true, 10m, null, false, null, null, 1) { Change = new("1", null, null, taxEditor, "SENTETIK", DateTimeOffset.UtcNow) };
            await child.Store.WriteAsync(f.Service.OrderId, PurchaseServiceOrderCommandsV1.ReviseTax, run.Envelope("author-tax", actor: taxEditor), Hash("author-tax"), "SENTETIK",
                (old, _) => Task.FromResult(PurchaseServiceOrder.ReviseTax(old!, 1, refused, tax, taxEditor, "SENTETIK", DateTimeOffset.UtcNow)), _ => Task.CompletedTask, default);
        }

        await ClassifyAsync(run, "author-kind-1", order, refused);
        await ClassifyAsync(run, "author-kind-2", order, waiting);
        foreach (var author in new[] { serviceMaker, taxEditor })
            Assert.Equal(PurchasingRuleCodes.OrderSameActor, (await Assert.ThrowsAsync<PurchasingRuleException>(() =>
                DecideAsync(run, "author-" + author, order, refused, author, approved: true))).Code);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrderServiceLineApprovalEvents WHERE OrderId = @id AND Decision = 1", ("@id", order)));

        await DecideAsync(run, "author-goods", order, goods, OrderApprover, approved: false);
        var returned = await DecideAsync(run, "author-refused", order, refused, LineDepartmentApprover, approved: false);
        Assert.Equal(LineDepartmentApprover, returned.Rejection!.RejectedBy);
        Assert.Equal(serviceMaker, await run.ScalarAsync<string>("SELECT ServicePreparedBy FROM purchasing.PurchaseOrderServiceLineApprovalEvents WHERE OrderId = @id AND Decision = 1", ("@id", order)));
        await using StoreScope a = run.Store(CompanyA);
        var reloaded = (await a.Store.FindOrderWithServiceLinesAsync(order))!.Order;
        Assert.Equal((PurchaseOrderStatus.Draft, PurchaseOrderLineDecisionOutcome.OrderRejected), (reloaded.Status, reloaded.LineDecisionHistory[^1].Outcome));
        Assert.Contains(taxEditor, reloaded.AuthorsOf(reloaded.FindApprovalLine(waiting)!));
    }

    [SqlServerFact]
    public async Task A_bound_service_order_that_was_approved_before_a_revision_reopened_it_is_not_dropped_by_a_refusal()
    {
        await using Run run = await Run.StartAsync();
        var f = await MixedLineSourcesAsync(run, ServiceDraft(run));
        var (order, line) = (f.Parent.Order.Id, f.Service.Lines[0].LineId);
        // SENTETIK history: the version before this draft was approved.
        await run.ExecuteAsync("INSERT INTO purchasing.ServiceOrderRevisions (CompanyId, OrderId, Version, SnapshotJson) SELECT CompanyId, OrderId, 2, "
            + "JSON_MODIFY(JSON_MODIFY(JSON_MODIFY(SnapshotJson, '$.version', 2), '$.status', @approved), '$.approvedBy', N'SENTETIK-other') "
            + "FROM purchasing.ServiceOrderRevisions WHERE OrderId = @id AND Version = 1", ("@id", f.Service.OrderId), ("@approved", ApprovedStatus(f.Service)));
        await ClassifyAsync(run, "started-kind", order, line);

        Assert.Equal(PurchasingRuleCodes.LineServiceStarted, (await Assert.ThrowsAsync<PurchasingRuleException>(() =>
            DecideAsync(run, "started-refused", order, line, LineDepartmentApprover, approved: false))).Code);

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrderServiceLineApprovalEvents WHERE OrderId = @id", ("@id", order)));
    }

    /// <summary>The status as the store writes it: a name or a number, whatever its JSON options say.</summary>
    private static object ApprovedStatus(PurchaseServiceOrderState service)
    {
        var status = System.Text.Json.JsonSerializer.SerializeToElement(service with { Status = PurchaseServiceOrderStatus.Approved, ApprovedBy = "SENTETIK-other" },
            PurchaseServiceOrderStoreV1.Json).GetProperty("status");
        return status.ValueKind == System.Text.Json.JsonValueKind.Number ? status.GetInt32() : status.GetString()!;
    }

    [SqlServerFact]
    public async Task The_service_line_approval_migrations_Down_passes_without_steps_and_refuses_while_a_step_exists()
    {
        await using Run run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddPurchaseOrderServiceLineApprovals().DownOperations[0]).Sql;
        var f = await MixedLineSourcesAsync(run, ServiceDraft(run));
        await run.ExecuteAsync(guard);

        await ClassifyAsync(run, "service-line-down", f.Parent.Order.Id, f.Service.Lines[0].LineId);

        Assert.Equal(52684, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        const string insert = "INSERT INTO purchasing.PurchaseOrderServiceLineApprovalEvents (CompanyId, OrderId, OrderVersionAfter, ServiceOrderId, ServiceOrderVersion, "
            + "WholeDocument, ServicePreparedBy, LineId, Decision, Kind, DepartmentId, Step, Approved, Outcome, Reason, PreparedBy, RecordedBy, RecordedAtUtc, CorrelationId) "
            + "SELECT CompanyId, OrderId, 99, ServiceOrderId, ServiceOrderVersion, {0}, N'SENTETIK-service-maker', LineId, 1, Kind, DepartmentId, 1, 1, {1}, NULL, PreparedBy, {2}, RecordedAtUtc, "
            + "CorrelationId FROM purchasing.PurchaseOrderServiceLineApprovalEvents WHERE OrderId = @id";
        // The preparer's own decision; an approval that drops a document; a line decision that approves a mixed order by itself.
        foreach (var (sql, check) in new[] { (string.Format(null, insert, "0", "1", "PreparedBy"), "_Event"), (string.Format(null, insert, "1", "1", "N'SENTETIK-other'"), "_Service"),
            (string.Format(null, insert, "0", "2", "N'SENTETIK-other'"), "_Service"),
            // Who prepared the service order decides its line.
            (string.Format(null, insert, "0", "1", "N'SENTETIK-service-maker'"), "_Service") })
        {
            var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(sql, ("@id", f.Parent.Order.Id)));
            Assert.Contains("CK_PurchaseOrderServiceLineApprovalEvents" + check, refused.Message, StringComparison.Ordinal);
        }
    }

    private static async Task<MembershipSources> MixedLineSourcesAsync(Run run, PurchaseServiceOrderState draft)
    {
        var owners = Owners.For(CompanyA);
        draft = draft with { CompanyId = CompanyA, OrderId = Guid.NewGuid(), SupplierPartyId = owners.Party, CompanyAccountId = owners.Account,
            Money = draft.Money with { CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira, CurrencyCode = "TRY" } };
        PurchaseServiceOrderState service;
        await using (var child = ServiceScope(run, CompanyA))
            service = (await child.Store.WriteAsync(draft.OrderId, PurchaseServiceOrderCommandsV1.Create, run.Envelope("line-child-" + draft.OrderId.ToString("N")),
                Hash("line-child-" + draft.OrderId.ToString("N")), "SENTETIK", (_, _) => Task.FromResult(draft), _ => Task.CompletedTask, default))!.Order!;
        var sources = await MembershipSourcesAsync(run, CompanyA, sharedService: service);
        await StageMembershipFixtureAsync(run, sources);
        return sources;
    }

    private static async Task<PurchaseMixedOrderApprovalReceiptV1> CompleteAsync(Run run, MembershipSources f, string key, long version)
    {
        await using var scope = MixedApprovalScope(run);
        var request = MixedRequest(f) with { ExpectedVersion = version.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        return (await MixedApprove(scope, f, request, run.Envelope(key, actor: OrderApprover))).Receipt!;
    }
}
