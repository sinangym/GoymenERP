using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Incoming_invoice_workflow_commits_the_pending_source_before_Finance_and_acknowledges_once()
    {
        await using var run = await Run.StartAsync();
        var receipt = await InvoiceRateReceiptAsync(run);
        var invoice = await StoreRateInvoiceAsync(run, receipt, 4m, 35m, finalize: false);
        await using var scope = run.Store(CompanyA);
        var finance = new InvoiceWorkflowFinanceProbe(async request =>
        {
            Assert.Null(scope.Context.Database.CurrentTransaction);
            // Finance compares these with the opening cutoff: the date and the number printed on the supplier's document.
            Assert.Equal(((DateOnly?)invoice.Source.InvoiceDate, invoice.Source.OfficialNumber), (request.DocumentDate, request.SourceDocumentNo));
            // A separate SQL connection sees the committed source before the Finance boundary is crossed.
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId=@id AND Status=3", ("@id", invoice.Id)));
        });
        var service = InvoiceWorkflow(run, scope, finance);
        var metadata = new PurchasingCommandMetadata("SENTETIK-workflow-finalize", run.Correlation, null, AcceptanceTime);
        var result = await service.FinalizeAsync(invoice.Id, new("2"), metadata);
        Assert.Equal(PurchaseIncomingInvoiceStatus.FinanceAccepted, result.Invoice.Status);
        var again = await service.FinalizeAsync(invoice.Id, new("2"), metadata);
        Assert.True(again.IsReplay);
        Assert.Equal(result.Invoice.AdmissionId, again.Invoice.AdmissionId);
        Assert.Equal(1, finance.Calls);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId=@id AND Status=4", ("@id", invoice.Id)));
    }

    [SqlServerFact]
    public async Task Incoming_invoice_workflow_keeps_real_pending_history_when_Finance_is_unknown_and_redrives_it()
    {
        await using var run = await Run.StartAsync();
        var receipt = await InvoiceRateReceiptAsync(run);
        var invoice = await StoreRateInvoiceAsync(run, receipt, 4m, 35m, finalize: false);
        await using var scope = run.Store(CompanyA);
        var finance = new InvoiceWorkflowFinanceProbe(_ => Task.CompletedTask) { Available = false };
        var service = InvoiceWorkflow(run, scope, finance);
        var metadata = new PurchasingCommandMetadata("SENTETIK-workflow-pending", run.Correlation, null, AcceptanceTime);
        var pending = await service.FinalizeAsync(invoice.Id, new("2"), metadata);
        Assert.Equal(PurchaseIncomingInvoiceStatus.FinancePending, pending.Invoice.Status);
        Assert.Equal("unavailable", pending.FinanceOutcome);
        // YOL-D259: it is on the list of waiting invoices until Finance takes it, and only for its own company.
        Assert.Equal([(invoice.Id, "FinancePending")], await WaitingAsync(CompanyA));
        Assert.Empty(await WaitingAsync(CompanyB));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId=@id AND Status=4", ("@id", invoice.Id)));
        finance.Available = true;
        var accepted = await service.RetryFinanceAsync(invoice.Id, new("3"), metadata with { IdempotencyKey = "SENTETIK-workflow-retry" });
        Assert.Equal(PurchaseIncomingInvoiceStatus.FinanceAccepted, accepted.Invoice.Status);
        Assert.Equal(pending.Invoice.AdmissionId, accepted.Invoice.AdmissionId);
        Assert.Equal(2, finance.Calls);
        Assert.Empty(await WaitingAsync(CompanyA));
        // The same request again is the same answer: Finance is not asked twice and no second record is written.
        Assert.True((await service.RetryFinanceAsync(invoice.Id, new("3"), metadata with { IdempotencyKey = "SENTETIK-workflow-retry" })).IsReplay);
        Assert.Equal((2, 1), (finance.Calls, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId=@id AND Status=4", ("@id", invoice.Id))));

        async Task<IEnumerable<(Guid Id, string Status)>> WaitingAsync(Guid companyId)
        {
            await using var reading = run.Store(companyId);
            var company = new CompanyContext(); company.Set(companyId);
            var workspace = new PurchaseIncomingInvoiceWorkspace(reading.Context, company, new NumberTestUser { UserId = run.Actor },
                new NumberTestAuthority(run.Actor, companyId), InvoiceWorkflow(run, reading, finance));
            var page = await workspace.ListFinancePendingAsync(0);
            Assert.Empty((await workspace.ListFinancePendingAsync(1)).Items);
            return page.Items.Select(item => (item.Id, item.Status));
        }
    }

    private static PurchaseIncomingInvoiceWorkflow InvoiceWorkflow(Run run, StoreScope scope, InvoiceWorkflowFinanceProbe finance,
        IPurchaseIncomingInvoiceMatchSourceV1? matching = null) => InvoiceWorkflowOver(run, scope, finance, matching);

    private static PurchaseIncomingInvoiceWorkflow InvoiceWorkflowOver(Run run, StoreScope scope, IPurchaseInvoiceFinanceAdmissionPortV1 finance,
        IPurchaseIncomingInvoiceMatchSourceV1? matching = null)
    {
        var company = new CompanyContext(); company.Set(CompanyA);
        var correlation = new CorrelationContext(); correlation.Set(run.Correlation, null, SourceChannels.Web, null, null);
        return new(company, new NumberTestUser { UserId = run.Actor }, new NumberTestAuthority(run.Actor, CompanyA), correlation,
            (IPurchasingIncomingInvoiceStoreV1)scope.Store, TimeProvider.System, finance, matching: matching);
    }
    // Purchasing SQL/commit proof only. Finance business acceptance is deliberately not claimed by this probe.
    private sealed class InvoiceWorkflowFinanceProbe(Func<PurchaseInvoiceFinanceAdmissionRequestV1, Task> readCommitted)
        : IPurchaseInvoiceFinanceAdmissionPortV1
    {
        public int Calls { get; private set; }
        public bool Available { get; set; } = true;
        public async Task<PurchaseInvoiceFinanceAdmissionAnswerV1> AdmitAsync(PurchaseInvoiceFinanceAdmissionRequestV1 request,
            CancellationToken cancellationToken = default)
        {
            Calls++; await readCommitted(request);
            return Available ? new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted, "SENTETIK-probe")
                : PurchaseInvoiceFinanceAdmissionAnswerV1.Unavailable;
        }
    }
}
