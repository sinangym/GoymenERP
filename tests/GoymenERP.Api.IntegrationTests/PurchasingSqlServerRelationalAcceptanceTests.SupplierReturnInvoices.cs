using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-080 on real SQL: a genuine receipt and purchase invoice, a recorded physical return and the return invoice against them.
/// The amounts are typed by the test (SENTETIK): the calculator does not exist yet.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_supplier_return_invoice_bills_each_returned_share_once_and_its_pending_amount_ends_with_the_Finance_acceptance()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddSupplierReturnInvoices().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard); // Nothing recorded yet: the Down is free.

        // 4 units (5 kg) billed at 80 net; 3 units (3.75 kg) go back.
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 5m);
        var original = await StoreReturnCostInvoiceAsync(run, receipt, 4m, 80m);
        var returned = await StoreRecordedReturnAsync(run, receipt, 3m, 3.75m);
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.AmountUnavailable, (await PendingAsync(run, original.Id)).State);

        var line = new PurchaseSupplierReturnInvoiceLineRequestV1(Guid.NewGuid(), 1, original.Lines[0].Id,
            [new(returned.ReturnId, returned.ReturnLineId, 3m, 3.75m)]);
        var early = await Assert.ThrowsAsync<PurchasingRuleException>(() => CreateReturnInvoiceAsync(run, Guid.NewGuid(), original.Id, line, "too-early"));
        Assert.Equal(PurchaseSupplierReturnInvoice.OriginalNotAccepted, early.Code);
        await AcknowledgeOriginalAsync(run, original.Id);

        var tooMuch = line with { Shares = [new(returned.ReturnId, returned.ReturnLineId, 3.5m, 3.75m)] };
        Assert.Equal(PurchaseSupplierReturnInvoice.SourceMismatch, (await Assert.ThrowsAsync<PurchasingRuleException>(() =>
            CreateReturnInvoiceAsync(run, Guid.NewGuid(), original.Id, tooMuch, "too-much"))).Code);
        Assert.Equal((0, 0, 0), await ReturnInvoiceCountsAsync(run));

        var id = Guid.NewGuid();
        var created = await CreateReturnInvoiceAsync(run, id, original.Id, line, "create");
        var replay = await CreateReturnInvoiceAsync(run, id, original.Id, line, "create");
        Assert.True(replay is { IsReplay: true, Invoice.Version: 1 } && !created.IsReplay);
        Assert.Equal((1, 1, 1), await ReturnInvoiceCountsAsync(run));
        Assert.Equal(PurchaseSupplierReturnInvoice.SourceMismatch, (await Assert.ThrowsAsync<PurchasingRuleException>(() =>
            CreateReturnInvoiceAsync(run, Guid.NewGuid(), original.Id, line with { LineId = Guid.NewGuid() }, "second-document"))).Code);

        // The database itself refuses a second living document for the share, a self approval and an official number on a draft.
        Assert.Equal(2601, await SqlErrorAsync("""
            INSERT purchasing.SupplierReturnInvoices (CompanyId, ReturnInvoiceId, OriginalInvoiceId, SupplierPartyId, CurrencyId, Status, Version, PreparedBy, SnapshotJson, RecordedAtUtc)
            SELECT CompanyId, @other, OriginalInvoiceId, SupplierPartyId, CurrencyId, 1, 1, PreparedBy, '{}', RecordedAtUtc FROM purchasing.SupplierReturnInvoices WHERE ReturnInvoiceId = @id;
            INSERT purchasing.SupplierReturnInvoiceShares (CompanyId, ReturnInvoiceId, SupplierReturnLineId, OriginalInvoiceLineId, SupplierReturnId, OriginalInvoiceId, GoodsAcceptanceId, Quantity, QuantityKg, Released)
            SELECT CompanyId, @other, SupplierReturnLineId, OriginalInvoiceLineId, SupplierReturnId, OriginalInvoiceId, GoodsAcceptanceId, 1, 1, 0 FROM purchasing.SupplierReturnInvoiceShares WHERE ReturnInvoiceId = @id;
            """));
        Assert.Equal(547, await SqlErrorAsync("UPDATE purchasing.SupplierReturnInvoices SET Status = 2, PayableAmount = 1, ApprovedBy = PreparedBy WHERE ReturnInvoiceId = @id"));
        Assert.Equal(547, await SqlErrorAsync("UPDATE purchasing.SupplierReturnInvoices SET OfficialDocumentNo = N'X' WHERE ReturnInvoiceId = @id"));
        Assert.Equal(52624, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);

        // Another company sees neither the document nor the invoice.
        await using (var foreign = run.Factory.Services.CreateAsyncScope())
        {
            foreign.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyB);
            Assert.Null(await foreign.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().FindAsync(id));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                foreign.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnPendingReadPortV1>().ReadAsync(CompanyB, [original.Id]));
        }

        // A cancelled document gives its share back.
        await StepAsync(id, PurchaseSupplierReturnInvoiceCommandsV1.Cancel, "cancel", run.Actor,
            (invoice, now) => invoice.Cancel(1, run.Actor, "SENTETIK yanlış belge", now));
        var second = Guid.NewGuid();
        await CreateReturnInvoiceAsync(run, second, original.Id, line with { LineId = Guid.NewGuid() }, "create-2");
        await StepAsync(second, PurchaseSupplierReturnInvoiceCommandsV1.Price, "price", run.Actor, (invoice, _) => invoice.SetAmounts(1,
            [new(invoice.Lines[0].Id, PurchaseSupplierReturnInvoicePriceBasis.OriginalInvoiceLine, new PurchaseInvoiceAmounts(60m, 12m, 0m), null)]));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.AmountUnavailable, (await PendingAsync(run, original.Id)).State); // A draft amount is not final.

        var checker = Guid.NewGuid().ToString("D");
        await StepAsync(second, PurchaseSupplierReturnInvoiceCommandsV1.Approve, "approve", checker, (invoice, now) => invoice.Approve(2, checker, now));
        await StepAsync(second, PurchaseSupplierReturnInvoiceCommandsV1.Finalize, "finalize", run.Actor, (invoice, now) =>
            invoice.Finalize(3, new("SENTETIK-IADE-1", new(2026, 12, 22), Guid.NewGuid()), run.Actor, now));
        var pending = await PendingAsync(run, original.Id);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 72m), (pending.State, pending.PendingPayable));
        Assert.Equal((second, 3.75m), (Assert.Single(pending.Returns).ReturnInvoiceId, pending.Returns[0].QuantityKg));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OutboxMessages WHERE AggregateId = @id AND EventType = 'purchasing.supplier-return-invoice.finalized.v1'"
            + " AND CAST(JSON_VALUE(PayloadJson, '$.payable') AS decimal(18,2)) = 72", ("@id", second)));

        await StepAsync(second, PurchaseSupplierReturnInvoiceCommandsV1.AcknowledgeFinance, "finance", run.Actor,
            (invoice, now) => invoice.AcknowledgeFinance(4, second, now));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None, (await PendingAsync(run, original.Id)).State);
        // Seven accepted commands, seven attempts, seven audit events.
        Assert.Equal((2, 2, 7), await ReturnInvoiceCountsAsync(run));
        Assert.Equal(7, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = 'Purchasing.SupplierReturnInvoice'"));

        async Task<int> SqlErrorAsync(string sql) => (await Assert.ThrowsAsync<SqlException>(() =>
            run.ExecuteAsync("SET XACT_ABORT ON; BEGIN TRANSACTION; " + sql + " COMMIT;", ("@id", id), ("@other", Guid.NewGuid())))).Number;

        async Task StepAsync(Guid document, string command, string key, string actor, Action<PurchaseSupplierReturnInvoice, DateTimeOffset> step)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            Assert.NotNull(await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().MutateAsync(document, command,
                run.Envelope("return-invoice-" + key, actor: actor), Hash("return-invoice-" + key), step, _ => Task.CompletedTask));
        }
    }

    private static async Task<PurchaseSupplierReturnDraft> StoreRecordedReturnAsync(Run run, ReturnCostReceipt receipt, decimal quantity, decimal kilograms)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var draft = new PurchaseSupplierReturnDraft(Guid.NewGuid(), Guid.NewGuid(), receipt.Match.OrderId, receipt.Match.OrderLineId,
            receipt.Match.AcceptanceId, Guid.NewGuid(), PurchaseSupplierReturnStatus.Recorded, "Free", kilograms,
            PurchaseSupplierReturnCostBasis.InvoiceUnitCost, 16m, false, "SENTETIK iade", AcceptanceTime, 1, quantity);
        var key = "recorded-return-" + draft.ReturnId.ToString("N");
        await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnStore>().SaveNewAsync(draft, run.Envelope(key), Hash(key),
            PurchaseSupplierReturnCommandsV1.CreateV1);
        return draft;
    }

    private static async Task AcknowledgeOriginalAsync(Run run, Guid invoiceId)
    {
        await using var scope = run.Store(CompanyA);
        var key = "return-invoice-original-ack-" + invoiceId.ToString("N");
        await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).MutateIncomingInvoiceAsync(invoiceId, PurchaseIncomingInvoiceCommandsV1.AcknowledgeFinance,
            run.Envelope(key), Hash(key), [], (invoice, _) =>
            {
                invoice.AcknowledgeFinance(invoice.Version, invoice.AdmissionId!.Value, AcceptanceTime.AddMinutes(1));
                return Task.CompletedTask;
            }, _ => Task.CompletedTask);
    }

    private static async Task<PurchaseSupplierReturnInvoiceWriteResultV1> CreateReturnInvoiceAsync(Run run, Guid id, Guid original,
        PurchaseSupplierReturnInvoiceLineRequestV1 line, string key)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        return await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().CreateAsync(id, original, [line],
            run.Envelope("return-invoice-" + key), Hash("return-invoice-" + key), _ => Task.CompletedTask);
    }

    private static async Task<PurchaseSupplierReturnPendingV1> PendingAsync(Run run, Guid invoiceId)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        return Assert.Single(await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnPendingReadPortV1>().ReadAsync(CompanyA, [invoiceId]));
    }

    private static async Task<(int Documents, int Shares, int Attempts)> ReturnInvoiceCountsAsync(Run run) => (
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.SupplierReturnInvoices"),
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.SupplierReturnInvoiceShares"),
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.SupplierReturnInvoiceAttempts"));
}
