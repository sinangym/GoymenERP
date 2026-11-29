using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Fiscal_partial_correction_posts_one_linked_native_journal_replays_and_preserves_tax_payable_and_source()
    {
        await using var run = await Run.StartAsync(false); await run.ConfigureMappingAsync(purchase: true, fiscalResale: true);
        var request = FiscalSqlPurchase(); var admission = await run.AdmitAsync(CompanyA, request); await OpenVoucherPeriod(run);
        var posted = await ApproveVoucher(run, admission.VoucherDraftId!.Value, _ => Task.CompletedTask);
        var period = await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@id", ("@c", CompanyA), ("@id", posted.JournalId!.Value));
        await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var owner = FiscalCorrectionOwner(services, company, request);
        var selection = new AccountingFiscalCorrectionSelectionV1(request.InvoiceId, request.Lines[0].QuantityProof!.SourceLineId, "5", 2m, "resale");
        var source = await owner.PreviewAsync(selection, _ => Task.CompletedTask);
        Assert.Equal(200m, source.SelectedValue); Assert.Equal(1000m, source.SourceNet);
        var propose = new ProposeAccountingFiscalCorrectionV1(Guid.NewGuid(), selection, source.PreparationVersion, period, DocumentDate, "SENTETIK 2/10 miktar düzeltmesi");
        var maker = Request(CompanyA).SourceActorId;
        var proposal = await owner.ProposeAsync(propose, CorrectionMetadata(maker, "prepare-one", false), _ => Task.CompletedTask);
        Assert.Equal("Pending", proposal.Proposal.Status);
        await Assert.ThrowsAsync<AccountingStoreException>(() => owner.DecideAsync(propose.ProposalId, new(1, true, "SENTETIK"), CorrectionMetadata(maker, "self", true), _ => Task.CompletedTask));
        var approved = await owner.DecideAsync(propose.ProposalId, new(1, true, "SENTETIK farklı kişi"), CorrectionMetadata(VoucherChecker, "approve-one", true), _ => Task.CompletedTask);
        Assert.Equal("Approved", approved.Proposal.Status); Assert.Equal("ExternalProofPending", approved.Proposal.ExternalReconciliationState);
        var replay = await owner.DecideAsync(propose.ProposalId, new(1, true, "SENTETIK farklı kişi"), CorrectionMetadata(VoucherChecker, "approve-one", true), _ => Task.CompletedTask);
        Assert.True(replay.IsReplay); Assert.Equal(approved.Proposal.CorrectionJournalId, replay.Proposal.CorrectionJournalId);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND LinkedJournalId=@id AND Kind=3", ("@c", CompanyA), ("@id", posted.JournalId.Value)));
        Assert.Equal(200m, await run.ScalarAsync<decimal>("SELECT SUM(Debit) FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@id", ("@c", CompanyA), ("@id", approved.Proposal.CorrectionJournalId!.Value)));
        Assert.Equal(1440m, await run.ScalarAsync<decimal>("SELECT FunctionalPayable FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND Id=@id", ("@c", CompanyA), ("@id", admission.VoucherDraftId.Value)));
        Assert.Equal(240m, await run.ScalarAsync<decimal>("SELECT FunctionalVat FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND Id=@id", ("@c", CompanyA), ("@id", admission.VoucherDraftId.Value)));
        var remaining = await owner.PreviewAsync(selection with { Quantity = 8m }, _ => Task.CompletedTask);
        Assert.Equal(800m, remaining.SelectedValue); Assert.Equal(2m, remaining.PreviouslyCorrectedQuantity);
        await Assert.ThrowsAsync<ArgumentException>(() => owner.PreviewAsync(selection with { Quantity = 9m }, _ => Task.CompletedTask));
        company.Set(CompanyB);
        await Assert.ThrowsAsync<AccountingStoreException>(() => owner.PreviewAsync(selection, _ => Task.CompletedTask));
    }
    [SqlServerFact]
    public async Task Fiscal_correction_audit_failure_rolls_back_proposal_command_and_audit_and_retains_original_retry()
    {
        await using var run = await Run.StartAsync(false); await run.ConfigureMappingAsync(purchase: true, fiscalResale: true);
        var request = FiscalSqlPurchase(); var admission = await run.AdmitAsync(CompanyA, request); await OpenVoucherPeriod(run);
        var posted = await ApproveVoucher(run, admission.VoucherDraftId!.Value, _ => Task.CompletedTask);
        var period = await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@id", ("@c", CompanyA), ("@id", posted.JournalId!.Value));
        await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var healthy = FiscalCorrectionOwner(services, company, request);
        var selection = new AccountingFiscalCorrectionSelectionV1(request.InvoiceId, request.Lines[0].QuantityProof!.SourceLineId, "5", 2m, "resale");
        var source = await healthy.PreviewAsync(selection, _ => Task.CompletedTask);
        var command = new ProposeAccountingFiscalCorrectionV1(Guid.NewGuid(), selection, source.PreparationVersion, period, DocumentDate, "SENTETIK rollback");
        var metadata = CorrectionMetadata(Request(CompanyA).SourceActorId, "rollback", false);
        var failed = FiscalCorrectionOwner(services, company, request, failAudit: true);
        await Assert.ThrowsAsync<IOException>(() => failed.ProposeAsync(command, metadata, _ => Task.CompletedTask));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FiscalCorrections WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId=@c AND CommandName=@n", ("@c", CompanyA), ("@n", AccountingFiscalCorrectionRulesV1.ProposeCommand)));
        Assert.False((await healthy.ProposeAsync(command, metadata, _ => Task.CompletedTask)).IsReplay);
    }
    [SqlServerFact]
    public async Task Fiscal_correction_workspace_pages_more_than_twenty_five_retained_proposals_without_hiding_the_next_page()
    {
        await using var run = await Run.StartAsync(false); await run.ConfigureMappingAsync(purchase: true, fiscalResale: true);
        var request = FiscalSqlPurchase(); var admission = await run.AdmitAsync(CompanyA, request); await OpenVoucherPeriod(run);
        var posted = await ApproveVoucher(run, admission.VoucherDraftId!.Value, _ => Task.CompletedTask);
        var period = await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@id", ("@c", CompanyA), ("@id", posted.JournalId!.Value));
        await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var owner = FiscalCorrectionOwner(services, company, request);
        var selection = new AccountingFiscalCorrectionSelectionV1(request.InvoiceId, request.Lines[0].QuantityProof!.SourceLineId, "5", 1m, "resale");
        var source = await owner.PreviewAsync(selection, _ => Task.CompletedTask);
        for (var i = 0; i < 26; i++)
            await owner.ProposeAsync(new(Guid.NewGuid(),selection,source.PreparationVersion,period,DocumentDate,"SENTETIK bounded paging"),
                CorrectionMetadata(Request(CompanyA).SourceActorId,"page-"+i,false), _=>Task.CompletedTask);
        var first = await owner.PendingAsync(0,_=>Task.CompletedTask);
        var second = await owner.PendingAsync(first.NextOffset!.Value,_=>Task.CompletedTask);
        Assert.Equal(20,first.Items.Count); Assert.Equal(6,second.Items.Count); Assert.Null(second.NextOffset);
        Assert.Equal(26,first.Items.Concat(second.Items).Select(x=>x.ProposalId).Distinct().Count());
    }
    [SqlServerFact]
    public async Task Fiscal_correction_uses_actual_retained_whole_line_classification_purpose_after_posting()
    {
        await using var run = await Run.StartAsync(false); await run.ConfigureMappingAsync(purchase: true, fiscalResale: true);
        var request = FiscalSqlPurchase(); var admission = await run.AdmitAsync(CompanyA,request);
        await using (var preparation = run.Factory.Services.CreateAsyncScope())
        {
            var services = preparation.ServiceProvider; var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
            var db = services.GetRequiredService<AccountingDbContext>();
            var owner = new AccountingFiscalClassificationSharesStoreV1(db,company,new FiscalSqlSource(db,company,request),
                services.GetRequiredService<IAuditEventCollector>(),services.GetRequiredService<IAuditTransactionWriterV1>(),TimeProvider.System,
                services.GetRequiredService<IAccountingPostingAccountMappingResolverV1>(),new VoucherCurrencies(),
                new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)));
            await owner.RecordAsync(new(request.InvoiceId,request.Lines[0].QuantityProof!.SourceLineId,"5",1,0,
                [new("resale",10m)],admission.VoucherDraftId is null ? null : 1),
                new(VoucherChecker.ToString("D"),AccountingFiscalClassificationPermissionNamesV1.Manage,["SENTETIK"],"whole-purpose",null,"whole-purpose","Integration"),_=>Task.CompletedTask);
        }
        await OpenVoucherPeriod(run); await ApproveVoucher(run,admission.VoucherDraftId!.Value,_=>Task.CompletedTask);
        await using var scope = run.Factory.Services.CreateAsyncScope(); var currentCompany=scope.ServiceProvider.GetRequiredService<ICompanyContext>(); currentCompany.Set(CompanyA);
        var correction = await FiscalCorrectionOwner(scope.ServiceProvider,currentCompany,request).PreviewAsync(
            new(request.InvoiceId,request.Lines[0].QuantityProof!.SourceLineId,"5",2m,"production-input"),_=>Task.CompletedTask);
        Assert.Equal("resale",correction.CurrentPurpose); Assert.Equal("production-input",correction.TargetPurpose); Assert.Equal(200m,correction.SelectedValue);
    }
    /// <summary>Only the Purchasing boundary is synthetic. Pending proposal identity is read from the real Accounting row.</summary>
    private sealed class CorrectionSqlSource(AccountingDbContext db, ICompanyContext company, AccountingSourceDocumentAdmissionRequestV1 request)
        : IAccountingFiscalClassificationSourceReaderV1, IAccountingFiscalCorrectionDecisionSourceReaderV1
    {
        private readonly FiscalSqlSource inner = new(db, company, request);
        public Task<IReadOnlyList<AccountingFiscalClassificationSourceV1>?> ReadLinesAsync(Guid c, Guid s, CancellationToken token = default) => inner.ReadLinesAsync(c,s,token);
        public Task<AccountingFiscalClassificationSourceV1?> ReadAsync(Guid c, Guid s, Guid l, CancellationToken token = default) => inner.ReadAsync(c,s,l,token);
        public async Task<AccountingFiscalClassificationSourceV1?> ReadForPendingCorrectionAsync(Guid c, Guid id, CancellationToken token = default)
        {
            var proof = await new AccountingFiscalCorrectionPendingSourceReadV1(db,company).ReadPendingSourceAsync(c,id,token);
            return proof is null ? null : await inner.ReadAsync(c,proof.SourceId,proof.SourceLineId,token);
        }
    }
    private static AccountingCommandMetadata CorrectionMetadata(Guid actor, string key, bool approve) => new(actor.ToString("D"),
        approve ? AccountingFiscalCorrectionRulesV1.ApprovePermission : AccountingFiscalCorrectionRulesV1.PreparePermission,
        ["SENTETIK-CORRECTION"], "SENTETIK-correction-" + key, null, "SENTETIK-correction-" + key, "Integration");
    private static AccountingFiscalCorrectionStoreV1 FiscalCorrectionOwner(IServiceProvider services, ICompanyContext company,
        AccountingSourceDocumentAdmissionRequestV1 request, bool failAudit = false)
    {
        var db = services.GetRequiredService<AccountingDbContext>(); var writer = services.GetRequiredService<IAuditTransactionWriterV1>();
        return new(db, company, new CorrectionSqlSource(db, company, request), services.GetRequiredService<IAccountingPostingAccountMappingResolverV1>(),
            new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)),
            services.GetRequiredService<AccountingStore>(), services.GetRequiredService<IAuditEventCollector>(),
            failAudit ? new FailAfterFiscalAudit(writer) : writer, TimeProvider.System);
    }
}
