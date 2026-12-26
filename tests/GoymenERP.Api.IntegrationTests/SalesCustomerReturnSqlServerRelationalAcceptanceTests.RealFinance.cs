using System.Globalization;
using GoymenERP.Api.Shell;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>KT-16 end to end: Sales' return and Finance's own admission, cancellation, refusal and standing, on one real database.</summary>
public sealed partial class SalesCustomerReturnSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task KT16_a_return_of_an_invoice_Finance_cancelled_is_refused_for_good_by_the_real_Finance_and_closed_by_Sales_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (invoice, shipment) = await run.FinalizedInvoiceAsync("kt16-real");
        await using var finance = new RealFinance(run, invoice);
        await finance.AdmitInvoiceAsync();

        await using var scope = run.SalesStore(CompanyA);
        var source = new SalesCustomerReturnFinanceRefusalSourceV1(finance.Standing);
        var finalizer = run.Service(scope.Store, CompanyA, Finalizer, finance.Port(Finalizer));
        var closer = run.Service(scope.Store, CompanyA, FinanceCloser, finance.Port(FinanceCloser)).WithFinanceRefusals(source);
        var id = (await run.Service(scope.Store, CompanyA, Preparer, null).CreateCustomerReturnAsync(new CreateSalesCustomerReturnRequest(
            invoice.Id, "IADE-SENTETIK-KT16R", Day,
            [new CreateSalesCustomerReturnLineRequest(invoice.Lines.Single(item => item.LineNo == 1).Id, "1")], shipment),
            Metadata("k-create-kt16r"))).CustomerReturn.Id;
        await run.Service(scope.Store, CompanyA, Preparer, null).SubmitCustomerReturnAsync(id, new SalesDraftStateCommandRequest("1"),
            Metadata("k-submit-kt16r"));
        await run.Service(scope.Store, CompanyA, Approver, null).ApproveCustomerReturnAsync(id, new SalesDraftStateCommandRequest("2"),
            Metadata("k-approve-kt16r"));
        Task<SalesCustomerReturnCommandResult> CloseAsync(string key) => closer.CloseCustomerReturnAfterFinanceRefusalAsync(id,
            new SalesDraftStateCommandRequest("3", "Asıl fatura iptal edildi"), Metadata(key));

        await finance.CancelInvoiceAsync();

        // Nothing was offered yet: Finance knows nothing of the return, so there is no refusal to close on.
        Assert.Null(await finance.Standing.ReadAsync(CompanyA, id));
        await Assert.ThrowsAsync<SalesDraftServiceException>(() => CloseAsync("k-close-early-kt16r"));

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            finalizer.FinalizeCustomerReturnAsync(id, new FinalizeSalesCustomerReturnRequest("3"), Metadata("k-final-kt16r")));
        Assert.Equal((422, SalesCustomerReturnProblemCodesV1.FinanceRefused), (refused.Status, refused.Code));
        var standing = (await finance.Standing.ReadAsync(CompanyA, id))!;
        Assert.Equal((FinanceCustomerReturnStandingV1.Refused, FinanceInvoiceAcceptanceService.InvoiceCancelledCode,
                FinanceCustomerReturnRefusalPermanenceV1.Permanent),
            (standing.Standing, standing.LatestRefusal!.Code, standing.LatestRefusal.Permanence));

        Assert.Equal("FinanceRefusedClosed", (await CloseAsync("k-close-kt16r")).CustomerReturn.State);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerReturnCredits"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerReturnRefusals WHERE DocumentId = @id", ("@id", id)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[CustomerReturns] WHERE [FinalizationSequence] IS NOT NULL"));
    }

    /// <summary>The REAL Finance services over the run's database; only the host's party and authority answers are synthetic.</summary>
    private sealed class RealFinance(Run run, SalesInvoice invoice) : IFinancePartyAccountPort, IFinanceInvoiceOpenItemAdmissionAuthorityV1,
        IFinanceInvoiceOpenItemCancellationAuthorityV1, IFinanceInvoiceAcceptanceAuthorityV2, IAsyncDisposable
    {
        private const string FinanceActor = "SENTETIK-finance-kt16";
        private readonly List<FinanceDbContext> contexts = [];

        public IFinanceCustomerReturnStandingReadPortV1 Standing
        {
            get
            {
                var (db, company, _) = Open();
                return new FinanceCustomerReturnStandingReadPortV1(db, company);
            }
        }

        public ISalesCustomerReturnFinancePortV1 Port(string actor)
        {
            var (db, company, collector) = Open();
            var service = new FinanceInvoiceAcceptanceService(db, company, new FixedUser(actor, CompanyA), this, collector,
                Envelope("synthetic.finance.invoice-acceptances.accept"), TimeProvider.System);
            return new SalesCustomerReturnFinanceAdapterV1(service, service);
        }

        public async Task AdmitInvoiceAsync()
        {
            var (db, company, collector) = Open();
            var service = SyntheticFinanceOpeningCutoffDate.Dated(new FinanceInvoiceOpenItemAdmissionService(db, company,
                new FixedUser(FinanceActor, CompanyA), this, this, collector, Envelope("synthetic.finance.invoice-open-items.admit"),
                TimeProvider.System, SyntheticFinanceOpeningCutoffDate.Default));
            var result = await service.AdmitAsync(Context("admit"), new CommandMetadata("kt16-real-admit"),
                new FinanceInvoiceOpenItemAdmissionV1(invoice.Finalization!.AdmissionId, FinanceInvoiceProducerV1.Sales, invoice.Id, Version, invoice.Header.PartyId,
                    invoice.Header.CompanyAccountId, invoice.Header.CurrencyId, Text(invoice.Header.Rate!.Rate),
                    [.. invoice.Finalization.Plan.Select(item => new FinanceInvoiceInstallmentV1(item.OpenItemId, item.InstallmentId, item.SequenceNo,
                        item.DueDate, Text(item.Amount), Text(item.FunctionalAmount!.Value)))]), CancellationToken.None);
            Assert.True(result.Outcome == CommandOutcome.Succeeded, string.Join(',', result.Issues.Select(issue => issue.Code)));
        }

        public async Task CancelInvoiceAsync()
        {
            var (db, company, collector) = Open();
            var result = await new FinanceInvoiceOpenItemCancellationService(db, company, new FixedUser(FinanceActor, CompanyA), this, collector,
                Envelope("synthetic.finance.invoice-open-items.cancel"), TimeProvider.System).CancelAsync(Context("cancel"),
                new CommandMetadata("kt16-real-cancel"), new FinanceInvoiceOpenItemCancellationV1(Guid.NewGuid(), FinanceInvoiceProducerV1.Sales,
                    invoice.Id, Version, "SENTETIK iptal"), CancellationToken.None);
            Assert.True(result.Outcome == CommandOutcome.Succeeded, string.Join(',', result.Issues.Select(issue => issue.Code)));
        }

        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId, Guid companyAccountId,
            CancellationToken cancellationToken) => Task.FromResult(new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                new PartyAccountEligibility(partyId, companyAccountId, CompanyA, true, IsPartyActive: true)));

        Task<PermissionDecision> IFinanceInvoiceOpenItemAdmissionAuthorityV1.CheckAsync(FinanceContext context, FinanceInvoiceProducerV1 producer,
            Guid invoiceId, CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);

        Task<PermissionDecision> IFinanceInvoiceOpenItemCancellationAuthorityV1.CheckAsync(FinanceContext context,
            FinanceInvoiceProducerV1 producer, Guid invoiceId, CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);

        Task<PermissionDecision> IFinanceInvoiceAcceptanceAuthorityV2.CheckAsync(FinanceContext context, FinanceInvoiceProducerV1 producer,
            FinanceInvoiceAcceptanceKindV2 kind, Guid documentId, CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);

        public async ValueTask DisposeAsync()
        {
            foreach (var context in contexts) await context.DisposeAsync();
        }

        private string Version => invoice.Finalization!.FinalizedVersion.ToString(CultureInfo.InvariantCulture);

        private static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);

        private static FinanceContext Context(string step) => new(CompanyA, FinanceActor, $"kt16-real-{step}", null);

        private static FinanceAuditEnvelope Envelope(string permission) => new(permission, ["SENTETIK-FINANCE"], "Web");

        private (FinanceDbContext Db, GoymenERP.BuildingBlocks.Multitenancy.CompanyContext Company, AuditEventCollector Collector) Open()
        {
            var company = run.Company(CompanyA);
            var collector = new AuditEventCollector();
            var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, company)).Options, company);
            contexts.Add(db);
            return (db, company, collector);
        }
    }
}
