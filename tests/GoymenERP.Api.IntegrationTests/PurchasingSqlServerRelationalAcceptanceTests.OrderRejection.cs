using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// KLN-D130 (SINAN-CEVAP #1189 7698644929) on real SQL Server: an approver's rejection marks the Draft order with the last rejection
/// (who, when, reason) and its return history in one save with its audit; the order does not approve while marked, the preparer's
/// resubmission clears the mark, the reload replays both steps; <c>CK_PurchaseOrders_Rejection</c> refuses the preparer as rejecter
/// and half a mark on a direct write; the migration's Down refuses (THROW 52557) while a mark or a history exists. SENTETIK actors.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    private static readonly PurchasingMutationAudit OrderRejectedAudit =
        new("purchasing.purchase-order.rejected.v1", "Reject", "SENTETIK sipariş reddedildi");
    private static readonly PurchasingMutationAudit OrderResubmittedAudit =
        new("purchasing.purchase-order.resubmitted.v1", "Resubmit", "SENTETIK sipariş yeniden onaya gönderildi");

    [SqlServerFact]
    public async Task An_order_rejection_marks_the_draft_in_one_save_and_the_preparers_resubmission_clears_it_on_reload()
    {
        await using Run run = await Run.StartAsync();
        Owners owners = Owners.For(CompanyA);
        PurchaseOrder built = Order(owners, null, null, 4m);
        await using (StoreScope a = run.Store(CompanyA))
            await a.Store.StoreOrderAsync(run.Envelope("k-rej-create"), Hash("rej-create"), owners.Account, Day, () => built, VersionsOf(built));

        await using (StoreScope a = run.Store(CompanyA))
        {
            var rejected = await a.Store.MutateOrderAsync(run.Envelope("k-rej-reject", actor: OrderApprover), Hash("rej-reject"),
                PurchasingCommands.OrderRejectV1, built.Id, (order, now) => order.Reject(order.Version, OrderApprover, "SENTETIK fiyat yüksek", now),
                OrderRejectedAudit);
            Assert.Equal((PurchaseOrderStatus.Draft, 3L, OrderApprover), (rejected!.Order.Order.Status, rejected.Order.Order.Version,
                rejected.Order.Order.Rejection!.RejectedBy));
        }

        Assert.Equal(("SENTETIK fiyat yüksek", OrderApprover), (
            await run.ScalarAsync<string>("SELECT RejectionReason FROM purchasing.PurchaseOrders WHERE Id = @id", ("@id", built.Id)),
            await run.ScalarAsync<string>("SELECT RejectedBy FROM purchasing.PurchaseOrders WHERE Id = @id", ("@id", built.Id))));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'purchasing.purchase-order.rejected.v1' AND EntityId = @id "
            + "AND AfterJson LIKE @mark", ("@id", built.Id.ToString("D")), ("@mark", $"%\"rejection\":{{\"rejectedBy\":\"{OrderApprover}\"%")));

        await using (StoreScope a = run.Store(CompanyA))
        {
            var marked = await Assert.ThrowsAsync<GoymenERP.Modules.Purchasing.Domain.PurchasingRuleException>(() => a.Store.MutateOrderAsync(
                run.Envelope("k-rej-approve", actor: OrderApprover), Hash("rej-approve"), PurchasingCommands.OrderApproveV1, built.Id,
                (order, now) => order.Approve(order.Version, OrderApprover, now), Approved));
            Assert.Equal(GoymenERP.Modules.Purchasing.Domain.PurchasingRuleCodes.OrderRejected, marked.Code);
            var reloaded = await a.Store.FindOrderAsync(built.Id);
            Assert.Equal(("SENTETIK fiyat yüksek", 3L), (reloaded!.Order.Rejection!.Reason, reloaded.Order.Version));
        }

        await using (StoreScope a = run.Store(CompanyA))
            await a.Store.MutateOrderAsync(run.Envelope("k-rej-resubmit"), Hash("rej-resubmit"), PurchasingCommands.OrderResubmitV1, built.Id,
                (order, now) => order.Resubmit(order.Version, run.Actor, now), OrderResubmittedAudit);

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrders WHERE Id = @id AND (RejectedBy IS NOT NULL "
            + "OR RejectedAtUtc IS NOT NULL OR RejectionReason IS NOT NULL)", ("@id", built.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'purchasing.purchase-order.resubmitted.v1' AND EntityId = @id", ("@id", built.Id.ToString("D"))));
        await using (StoreScope a = run.Store(CompanyA))
        {
            var reloaded = await a.Store.FindOrderAsync(built.Id);
            Assert.Null(reloaded!.Order.Rejection);
            Assert.Equal(4L, reloaded.Order.Version);
            var approved = await a.Store.MutateOrderAsync(run.Envelope("k-rej-approve-after", actor: OrderApprover), Hash("rej-approve-after"),
                PurchasingCommands.OrderApproveV1, built.Id, (order, now) => order.Approve(order.Version, OrderApprover, now), Approved);
            Assert.Equal(PurchaseOrderStatus.Approved, approved!.Order.Order.Status);
        }
    }

    [SqlServerFact]
    public async Task The_order_rejection_migrations_Down_passes_with_unmarked_orders_and_refuses_while_a_rejection_exists()
    {
        await using Run run = await Run.StartAsync();
        var guardSql = Assert.IsType<SqlOperation>(new AddPurchaseOrderRejection().DownOperations[0]).Sql;
        Owners owners = Owners.For(CompanyA);
        PurchaseOrder built = Order(owners, null, null, 2m);
        await using (StoreScope a = run.Store(CompanyA))
            await a.Store.StoreOrderAsync(run.Envelope("k-rej-down-create"), Hash("rej-down-create"), owners.Account, Day, () => built, VersionsOf(built));

        await run.ExecuteAsync(guardSql);

        // The check holds the mark on a direct write: the preparer as rejecter (binary collation) and half a mark are refused.
        foreach (var sql in new[]
                 {
                     "UPDATE purchasing.PurchaseOrders SET RejectedBy = CreatedBy, RejectedAtUtc = SYSDATETIMEOFFSET(), RejectionReason = N'x', "
                     + "ApprovalReturnHistoryJson = N'[]' WHERE Id = @id",
                     "UPDATE purchasing.PurchaseOrders SET RejectedBy = N'SENTETIK-other' WHERE Id = @id",
                     "UPDATE purchasing.PurchaseOrders SET RejectedBy = N'SENTETIK-other', RejectedAtUtc = SYSDATETIMEOFFSET(), RejectionReason = N'', "
                     + "ApprovalReturnHistoryJson = N'[]' WHERE Id = @id",
                 })
        {
            var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(sql, ("@id", built.Id)));
            Assert.Equal(547, refused.Number);
            Assert.Contains("CK_PurchaseOrders_Rejection", refused.Message, StringComparison.Ordinal);
        }

        await using (StoreScope a = run.Store(CompanyA))
            await a.Store.MutateOrderAsync(run.Envelope("k-rej-down-reject", actor: OrderApprover), Hash("rej-down-reject"),
                PurchasingCommands.OrderRejectV1, built.Id, (order, now) => order.Reject(order.Version, OrderApprover, "SENTETIK", now), OrderRejectedAudit);
        Assert.Equal(52557, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guardSql))).Number);

        // A cleared mark still leaves its return history: the Down keeps refusing.
        await using (StoreScope a = run.Store(CompanyA))
            await a.Store.MutateOrderAsync(run.Envelope("k-rej-down-resubmit"), Hash("rej-down-resubmit"), PurchasingCommands.OrderResubmitV1, built.Id,
                (order, now) => order.Resubmit(order.Version, run.Actor, now), OrderResubmittedAudit);
        Assert.Equal(52557, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guardSql))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrders WHERE Id = @id AND ApprovalReturnHistoryJson IS NOT NULL",
            ("@id", built.Id)));
    }
}
