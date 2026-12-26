using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// URT-D128 on real SQL Server: every label of a bulk receipt keeps the class picked for it, or none, for the approver who decides later;
/// the check takes exactly the two receipt classes; the migration's Down refuses (52774) while a class is stored. SENTETIK owners.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_waiting_bulk_receipt_keeps_each_labels_cost_class_and_the_check_takes_only_the_receipt_classes()
    {
        string guard = Assert.IsType<SqlOperation>(new AddPurchaseReceiptCostClass().DownOperations[0]).Sql;
        await using var run = await Run.StartAsync();
        var plain = await CostClassBatchAsync(run, [null]);
        await run.ExecuteAsync(guard);
        var batch = await CostClassBatchAsync(run, [PurchaseReceiptCostClassV1.Trade, null, PurchaseReceiptCostClassV1.Production]);

        await using (var reader = BatchRejectScopeFor(run, CompanyA))
        {
            var stored = (await reader.Store.FindAsync(batch.PurchaseOrderId, batch.BatchId))!;
            Assert.Equal(["Trade", null, "Production"], stored.Batch.Labels.Select(label => label.CostClass));
            Assert.Equal([null], (await reader.Store.FindAsync(plain.PurchaseOrderId, plain.BatchId))!.Batch.Labels.Select(label => label.CostClass));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id AND EventType = N'purchasing.goods-receipt-batch.submitted.v1' "
            + "AND AfterJson LIKE N'%\"costClass\":\"Trade\"%\"costClass\":\"Production\"%'", ("@id", batch.BatchId.ToString("D"))));
        foreach (var wrong in new[] { "trade", "", "SemiFinished", "Unknown" })
        {
            var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
                "UPDATE purchasing.PurchaseGoodsReceiptBatchLabels SET CostClass = @code WHERE BatchId = @id", ("@code", wrong), ("@id", batch.BatchId)));
            Assert.Contains("CK_PurchaseGoodsReceiptBatchLabels_CostClass", refused.Message, StringComparison.Ordinal);
        }

        Assert.Equal(52774, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    private static async Task<PurchaseGoodsReceiptBatchDraft> CostClassBatchAsync(Run run, string?[] classes)
    {
        var owners = Owners.For(CompanyA); var order = Order(owners, null, null, 10m);
        await using (var writer = run.Store(CompanyA))
            await writer.Store.StoreOrderAsync(run.Envelope($"class-order-{order.Id:N}"), Hash("class-order"), owners.Account, Day, () => order, VersionsOf(order));
        var draft = new PurchaseGoodsReceiptBatchDraft(Guid.NewGuid(), order.Id, order.Lines[0].Id, Product, "7", KgUnit,
            Guid.NewGuid(), T0, PurchaseGoodsReceiptBatchStatus.PendingApproval, 10m, 11m * classes.Length, GoodsReceiptKgVarianceOutcome.ToleranceNotSet, null, false,
            [.. classes.Select((costClass, index) => new PurchaseGoodsReceiptBatchLabelRecord(index + 1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                $"SENTETIK-{Guid.NewGuid():N}", GoodsReceiptLabelCodeSource.Entered, null, null, 11m, null, null, CostClass: costClass))]);
        await using var seed = BatchRejectScopeFor(run, CompanyA, attachAuditInterceptor: true);
        await seed.Store.SaveNewAsync(draft, run.Envelope($"class-seed-{draft.BatchId:N}"), Hash("class-seed"), PurchaseGoodsReceiptBatchCommandsV1.SubmitV1);
        return draft;
    }
}
