using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Fiscal_partial_correction_posts_one_linked_native_journal_replays_and_preserves_tax_payable_and_source()
    {
        await using var run = await Run.StartAsync(false); await run.ConfigureMappingAsync(purchase: true, fiscalResale: true, resaleAccount: Expense770);
        var request = FiscalSqlPurchase(); var admission = await run.AdmitAsync(CompanyA, request); await OpenVoucherPeriod(run);
        var posted = await ApproveVoucher(run, admission.VoucherDraftId!.Value, _ => Task.CompletedTask);
        var period = await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@id", ("@c", CompanyA), ("@id", posted.JournalId!.Value));
        await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        // The real Accounting/Audit scope stays write-once in A. Only this injected
        // owner/source context deliberately drifts for the final foreign-company read.
        services.GetRequiredService<ICompanyContext>().Set(CompanyA);
        ICompanyContext company = new FaultInjectedCompanyContext(); company.Set(CompanyA);
        var owner = FiscalCorrectionOwner(services, company, request);
        var selection = new AccountingFiscalCorrectionSelectionV1(request.InvoiceId, request.Lines[0].QuantityProof!.SourceLineId, FiscalSqlSourceVersion(request), 2m, "resale");
        var source = await owner.PreviewAsync(selection, _ => Task.CompletedTask);
        Assert.Equal(200m, source.SelectedValue); Assert.Equal(1000m, source.SourceNet);
        var propose = new ProposeAccountingFiscalCorrectionV1(Guid.NewGuid(), selection, source.PreparationVersion, period, DocumentDate, "SENTETIK 2/10 miktar düzeltmesi");
        var maker = Guid.Parse("f0420000-0000-4000-8000-000000000001");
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
        await using var run = await Run.StartAsync(false); await run.ConfigureMappingAsync(purchase: true, fiscalResale: true, resaleAccount: Expense770);
        var request = FiscalSqlPurchase(); var admission = await run.AdmitAsync(CompanyA, request); await OpenVoucherPeriod(run);
        var posted = await ApproveVoucher(run, admission.VoucherDraftId!.Value, _ => Task.CompletedTask);
        var period = await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@id", ("@c", CompanyA), ("@id", posted.JournalId!.Value));
        await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var healthy = FiscalCorrectionOwner(services, company, request);
        var selection = new AccountingFiscalCorrectionSelectionV1(request.InvoiceId, request.Lines[0].QuantityProof!.SourceLineId, FiscalSqlSourceVersion(request), 2m, "resale");
        var source = await healthy.PreviewAsync(selection, _ => Task.CompletedTask);
        var command = new ProposeAccountingFiscalCorrectionV1(Guid.NewGuid(), selection, source.PreparationVersion, period, DocumentDate, "SENTETIK rollback");
        var metadata = CorrectionMetadata(Guid.Parse("f0420000-0000-4000-8000-000000000001"), "rollback", false);
        var failed = FiscalCorrectionOwner(services, company, request, failAudit: true);
        await Assert.ThrowsAsync<IOException>(() => failed.ProposeAsync(command, metadata, _ => Task.CompletedTask));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FiscalCorrections WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId=@c AND CommandName=@n", ("@c", CompanyA), ("@n", AccountingFiscalCorrectionRulesV1.ProposeCommand)));
        Assert.False((await healthy.ProposeAsync(command, metadata, _ => Task.CompletedTask)).IsReplay);
    }
    [SqlServerFact]
    public async Task Fiscal_correction_workspace_pages_more_than_twenty_five_retained_proposals_without_hiding_the_next_page()
    {
        await using var run = await Run.StartAsync(false); await run.ConfigureMappingAsync(purchase: true, fiscalResale: true, resaleAccount: Expense770);
        var request = FiscalSqlPurchase(); var admission = await run.AdmitAsync(CompanyA, request); await OpenVoucherPeriod(run);
        var posted = await ApproveVoucher(run, admission.VoucherDraftId!.Value, _ => Task.CompletedTask);
        var period = await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@id", ("@c", CompanyA), ("@id", posted.JournalId!.Value));
        await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var owner = FiscalCorrectionOwner(services, company, request);
        var selection = new AccountingFiscalCorrectionSelectionV1(request.InvoiceId, request.Lines[0].QuantityProof!.SourceLineId, FiscalSqlSourceVersion(request), 1m, "resale");
        var source = await owner.PreviewAsync(selection, _ => Task.CompletedTask);
        for (var i = 0; i < 26; i++)
            await owner.ProposeAsync(new(Guid.NewGuid(),selection,source.PreparationVersion,period,DocumentDate,"SENTETIK bounded paging"),
                CorrectionMetadata(Guid.Parse("f0420000-0000-4000-8000-000000000001"),"page-"+i,false), _=>Task.CompletedTask);
        var first = await owner.PendingAsync(0,_=>Task.CompletedTask);
        var second = await owner.PendingAsync(first.NextOffset!.Value,_=>Task.CompletedTask);
        Assert.Equal(20,first.Items.Count); Assert.Equal(6,second.Items.Count); Assert.Null(second.NextOffset);
        Assert.Equal(26,first.Items.Concat(second.Items).Select(x=>x.ProposalId).Distinct().Count());
    }
    private static async Task<AccountingSourceDocumentAdmissionAnswerV1> AdmitFiscalClassifiedAsync(Run run,
        AccountingSourceDocumentAdmissionRequestV1 request)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var db = services.GetRequiredService<AccountingDbContext>();
        var shares = new AccountingFiscalClassificationSharesStoreV1(db, company, new FiscalSqlSource(db, company, request),
            services.GetRequiredService<IAuditEventCollector>(), services.GetRequiredService<IAuditTransactionWriterV1>(), TimeProvider.System);
        var classification = new AccountingFiscalClassificationAdmissionV1(shares, new VoucherCurrencies(),
            new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)));
        var service = new AccountingSourceDocumentAdmissionServiceV1(
            services.GetRequiredService<IAccountingSourceDocumentAdmissionStoreV1>(),
            services.GetRequiredService<IAccountingPostingAccountMappingResolverV1>(), new HostAuthority(), company,
            services.GetRequiredService<GoymenERP.BuildingBlocks.Observability.ICorrelationContext>(), classification,
            voucherOwners: services.GetRequiredService<IAccountingVoucherOwnerReadPortV1>());
        return await service.AdmitAsync(request);
    }

    [SqlServerFact]
    public async Task Fiscal_correction_uses_actual_retained_whole_line_classification_purpose_after_posting()
    {
        await using var run = await Run.StartAsync(false);
        var request = FiscalSqlPurchase(); var admission = await run.AdmitAsync(CompanyA,request);
        await using (var preparation = run.Factory.Services.CreateAsyncScope())
        {
            var services = preparation.ServiceProvider; var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
            var db = services.GetRequiredService<AccountingDbContext>();
            var owner = new AccountingFiscalClassificationSharesStoreV1(db,company,new FiscalSqlSource(db,company,request),
                services.GetRequiredService<IAuditEventCollector>(),services.GetRequiredService<IAuditTransactionWriterV1>(),TimeProvider.System,
                services.GetRequiredService<IAccountingPostingAccountMappingResolverV1>(),new VoucherCurrencies(),
                new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)));
            await owner.RecordAsync(new(request.InvoiceId,request.Lines[0].QuantityProof!.SourceLineId,FiscalSqlSourceVersion(request),1,0,
                [new("resale",10m)],admission.VoucherDraftId is null ? null : 1),
                new(VoucherChecker.ToString("D"),AccountingFiscalClassificationPermissionNamesV1.Manage,["SENTETIK"],"whole-purpose",null,"whole-purpose","Integration"),_=>Task.CompletedTask);
        }
        await run.ConfigureMappingAsync(purchase: true, fiscalResale: true, resaleAccount: Expense770);
        admission = await AdmitFiscalClassifiedAsync(run, request);
        Assert.NotNull(admission.VoucherDraftId);
        await OpenVoucherPeriod(run); await ApproveVoucher(run,admission.VoucherDraftId!.Value,_=>Task.CompletedTask);
        await using var scope = run.Factory.Services.CreateAsyncScope(); var currentCompany=scope.ServiceProvider.GetRequiredService<ICompanyContext>(); currentCompany.Set(CompanyA);
        var correction = await FiscalCorrectionOwner(scope.ServiceProvider,currentCompany,request).PreviewAsync(
            new(request.InvoiceId,request.Lines[0].QuantityProof!.SourceLineId,FiscalSqlSourceVersion(request),2m,"production-input"),_=>Task.CompletedTask);
        Assert.Equal("resale",correction.CurrentPurpose); Assert.Equal("production-input",correction.TargetPurpose); Assert.Equal(200m,correction.SelectedValue);

        // A separate genuinely posted invoice keeps its approved 7/3 purpose split. It is not silently
        // collapsed to one origin account, and must not poison the same candidate page's whole-line source.
        var splitInvoice = Guid.Parse("f0420000-0000-4000-8000-000000000061");
        var split = request with { InvoiceId = splitInvoice,
            SourceDocumentId = Guid.Parse("f0420000-0000-4000-8000-000000000062"),
            IdempotencyKey = AccountingSourceDocumentKindsV1.PurchaseInvoiceKey(splitInvoice, request.FinalizedVersion) };
        var splitAdmission = await run.AdmitAsync(CompanyA, split);
        await RecordFiscalSql(run, split, "SENTETIK-correction-split-source", voucherVersion: 1);
        await using (var posting = new VoucherApprovalScope(run))
            Assert.Equal(AccountingApiStatus.Ok, (await posting.Service.ApproveAsync(splitAdmission.VoucherDraftId!.Value, 2,
                Key("correction-split-posting"))).Status);
        var dbContext = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
        var candidateOwner = new AccountingFiscalCorrectionStoreV1(dbContext, currentCompany,
            new CorrectionCandidateSqlSources(dbContext, currentCompany, [request, split]),
            scope.ServiceProvider.GetRequiredService<IAccountingPostingAccountMappingResolverV1>(),
            new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)),
            // Same synthetic money profile as the preview: the real unauthenticated Settings read rightly refuses.
            FiscalCorrectionPostingStore(scope.ServiceProvider, currentCompany), scope.ServiceProvider.GetRequiredService<IAuditEventCollector>(),
            scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>(), TimeProvider.System);
        var candidates = await candidateOwner.CandidatesAsync(0, _ => Task.CompletedTask);
        Assert.Equal(3, candidates.Items.Count);
        var candidate = Assert.Single(candidates.Items, x => x.SourceId == request.InvoiceId);
        Assert.Equal("resale", candidate.CurrentPurpose);
        var production = Assert.Single(candidates.Items, x => x.SourceId == split.InvoiceId && x.CurrentPurpose == "production-input");
        var resale = Assert.Single(candidates.Items, x => x.SourceId == split.InvoiceId && x.CurrentPurpose == "resale");
        Assert.Equal("7", production.SourceQuantity); Assert.Equal("3", resale.SourceQuantity);
        Assert.NotNull(production.Origin); Assert.NotNull(resale.Origin);
        var selected = new AccountingFiscalCorrectionSelectionV1(split.InvoiceId, split.Lines[0].QuantityProof!.SourceLineId, FiscalSqlSourceVersion(split), 2m, "resale", production.Origin);
        var originPreview = await candidateOwner.PreviewAsync(selected, _ => Task.CompletedTask);
        Assert.Equal((10m, 1000m, 7m, 700m, 200m), (originPreview.SourceQuantity, originPreview.SourceNet,
            originPreview.Origin!.Quantity, originPreview.Origin.Net, originPreview.SelectedValue));
        await Assert.ThrowsAsync<AccountingStoreException>(() => candidateOwner.PreviewAsync(selected with {
            Origin = production.Origin! with { ProofDigest = new string('0', 64) } }, _ => Task.CompletedTask));
        await Assert.ThrowsAsync<ArgumentException>(() => candidateOwner.PreviewAsync(selected with { Quantity = 8m }, _ => Task.CompletedTask));
        Assert.Null(candidates.NextOffset);
        await Assert.ThrowsAsync<AccountingStoreException>(() => candidateOwner.PreviewAsync(
            new(split.InvoiceId, split.Lines[0].QuantityProof!.SourceLineId, FiscalSqlSourceVersion(split), 2m, "resale"), _ => Task.CompletedTask));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FiscalCorrections WHERE CompanyId=@c", ("@c", CompanyA)));
        // Unverified or corrupt retained evidence is not downgraded to the known-unsupported split case.
        var revisionHash = await run.ScalarAsync<string>("SELECT RecordHash FROM accounting.FiscalClassificationRevisions WHERE CompanyId=@c AND SourceDocumentId=@d",
            ("@c", CompanyA), ("@d", split.SourceDocumentId));
        try
        {
            await run.ExecuteAsync($"UPDATE accounting.FiscalClassificationRevisions SET RecordHash='{new string('0',64)}' WHERE CompanyId='{CompanyA:D}' AND SourceDocumentId='{split.SourceDocumentId:D}'");
            await Assert.ThrowsAsync<AccountingStoreException>(() => candidateOwner.CandidatesAsync(0, _ => Task.CompletedTask));
        }
        finally
        {
            await run.ExecuteAsync($"UPDATE accounting.FiscalClassificationRevisions SET RecordHash='{revisionHash}' WHERE CompanyId='{CompanyA:D}' AND SourceDocumentId='{split.SourceDocumentId:D}'");
        }
        Assert.Equal(3, (await candidateOwner.CandidatesAsync(0, _ => Task.CompletedTask)).Items.Count);
        var period = await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@id",
            ("@c", CompanyA), ("@id", originPreview.JournalId));
        async Task<AccountingFiscalCorrectionViewV1> Correct(AccountingFiscalCorrectionSelectionV1 choice, string key)
        {
            var preview = await candidateOwner.PreviewAsync(choice, _ => Task.CompletedTask);
            var proposed = await candidateOwner.ProposeAsync(new(Guid.NewGuid(), choice, preview.PreparationVersion, period, DocumentDate, "SENTETIK original origin budget"),
                CorrectionMetadata(Guid.Parse("f0420000-0000-4000-8000-000000000001"), key, false), _ => Task.CompletedTask);
            var decision = new DecideAccountingFiscalCorrectionV1(1, true, "SENTETIK distinct checker");
            var metadata = CorrectionMetadata(VoucherChecker, key + "-approve", true);
            var approved = await candidateOwner.DecideAsync(proposed.Proposal.ProposalId, decision, metadata, _ => Task.CompletedTask);
            Assert.True((await candidateOwner.DecideAsync(proposed.Proposal.ProposalId, decision, metadata, _ => Task.CompletedTask)).IsReplay);
            return approved.Proposal;
        }
        await Correct(selected, "split-production-first");
        // The receiving resale origin remains its ORIGINAL three units, never original+incoming two.
        var opposite = selected with { TargetPurpose = "production-input", Origin = resale.Origin, Quantity = 3m };
        var oppositePreview = await candidateOwner.PreviewAsync(opposite, _ => Task.CompletedTask);
        Assert.Equal((3m, 300m, 2m), (oppositePreview.Origin!.Quantity, oppositePreview.Origin.Net, oppositePreview.PreviouslyCorrectedQuantity));
        await Assert.ThrowsAsync<ArgumentException>(() => candidateOwner.PreviewAsync(opposite with { Quantity = 4m }, _ => Task.CompletedTask));
        await Correct(opposite, "split-resale-original-only");
        var remaining = await candidateOwner.PreviewAsync(selected with { Quantity = 5m }, _ => Task.CompletedTask);
        Assert.Equal((2m, 200m, 5m, 500m), (remaining.Origin!.PreviouslyCorrectedQuantity, remaining.Origin.PreviouslyCorrectedValue,
            remaining.PreviouslyCorrectedQuantity, remaining.PreviouslyCorrectedValue));
        await Correct(selected with { Quantity = 5m }, "split-production-remainder");
        await Assert.ThrowsAsync<ArgumentException>(() => candidateOwner.PreviewAsync(selected with { Quantity = 1m }, _ => Task.CompletedTask));
        Assert.Equal(1000m, await run.ScalarAsync<decimal>("SELECT SUM(l.Debit) FROM accounting.JournalLines l JOIN accounting.Journals j ON j.CompanyId=l.CompanyId AND j.Id=l.JournalId WHERE j.CompanyId=@c AND j.LinkedJournalId=@j AND j.Kind=3",
            ("@c", CompanyA), ("@j", originPreview.JournalId)));
    }
    [SqlServerFact]
    public async Task Native_finance_ack_between_partial_corrections_keeps_frozen_value_but_requires_the_new_source_CAS()
    {
        await using var run=await Run.StartAsync(false);await run.ConfigureMappingAsync(purchase:true,fiscalResale:true,resaleAccount:Expense770);await OpenVoucherPeriod(run);
        await using var scope=run.Factory.Services.CreateAsyncScope();var services=scope.ServiceProvider;
        var company=services.GetRequiredService<ICompanyContext>();company.Set(CompanyA);var db=services.GetRequiredService<AccountingDbContext>();
        var native=PurchaseFiscalClassificationSourceHostTests.CorrectionNativeSource(db,company,Request(CompanyA).CurrencyId);
        var invoice=native.Invoice;var line=invoice.Lines[0];
        var proof=GoymenERP.Modules.Purchasing.Application.Contracts.PurchaseIncomingInvoiceFinalizationV1.FiscalQuantityProof(invoice,line.Id)!;
        var request=FiscalSqlPurchase() with {InvoiceId=invoice.Id,SourceDocumentId=invoice.AdmissionId!.Value,FinalizedVersion=invoice.FinalizedVersion!.Value,
            IdempotencyKey=AccountingSourceDocumentKindsV1.PurchaseInvoiceKey(invoice.Id,invoice.FinalizedVersion.Value),PartyId=invoice.SupplierPartyId,DocumentDate=invoice.Source.InvoiceDate,
            DocumentTotals=new("100","20","0","120"),FunctionalTotals=new("100","20","0","120"),
            Lines=[new(1,"material","resale",false,"20","100","20","0",QuantityProof:new(proof.SourceLineId,proof.ProductId,proof.UnitId,proof.Quantity,proof.UnitProfileId,proof.UnitProfileVersion,proof.QuantityScale))]};
        var admission=await run.AdmitAsync(CompanyA,request);var posted=await ApproveVoucher(run,admission.VoucherDraftId!.Value,_=>Task.CompletedTask);
        var period=await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@id",("@c",CompanyA),("@id",posted.JournalId!.Value));
        var owner=new AccountingFiscalCorrectionStoreV1(db,company,native.Host,services.GetRequiredService<IAccountingPostingAccountMappingResolverV1>(),
            new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)),FiscalCorrectionPostingStore(services, company),
            services.GetRequiredService<IAuditEventCollector>(),services.GetRequiredService<IAuditTransactionWriterV1>(),TimeProvider.System);
        var selection=new AccountingFiscalCorrectionSelectionV1(invoice.Id,line.Id,"3",2m,"production-input");var first=await owner.PreviewAsync(selection,_=>Task.CompletedTask);
        var proposal=await owner.ProposeAsync(new(Guid.NewGuid(),selection,first.PreparationVersion,period,invoice.Source.InvoiceDate,"SENTETIK first partial"),CorrectionMetadata(Guid.Parse("f0420000-0000-4000-8000-000000000001"),"ack-first",false),_=>Task.CompletedTask);
        await owner.DecideAsync(proposal.Proposal.ProposalId,new(1,true,"SENTETIK first approval"),CorrectionMetadata(VoucherChecker,"ack-first-approve",true),_=>Task.CompletedTask);
        native.AcknowledgeFinance();
        await Assert.ThrowsAsync<AccountingStoreException>(()=>owner.PreviewAsync(selection with {Quantity=8m},_=>Task.CompletedTask));
        var second=await owner.PreviewAsync(selection with {ExpectedSourceVersion="4",Quantity=8m},_=>Task.CompletedTask);
        Assert.Equal(first.FinalizedVersion,second.FinalizedVersion);Assert.Equal(2m,second.PreviouslyCorrectedQuantity);Assert.Equal(20m,second.PreviouslyCorrectedValue);Assert.Equal(80m,second.SelectedValue);
    }
    [SqlServerFact]
    public async Task Fiscal_correction_late_authority_loss_rolls_back_native_journal_and_decision_then_original_command_retries_once()
    {
        await using var run=await Run.StartAsync(false);await run.ConfigureMappingAsync(purchase:true,fiscalResale:true,resaleAccount:Expense770);
        var request=FiscalSqlPurchase();var admission=await run.AdmitAsync(CompanyA,request);await OpenVoucherPeriod(run);
        var posted=await ApproveVoucher(run,admission.VoucherDraftId!.Value,_=>Task.CompletedTask);
        var period=await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@id",("@c",CompanyA),("@id",posted.JournalId!.Value));
        await using var scope=run.Factory.Services.CreateAsyncScope();var services=scope.ServiceProvider;var company=services.GetRequiredService<ICompanyContext>();company.Set(CompanyA);
        var owner=FiscalCorrectionOwner(services,company,request);var db=services.GetRequiredService<AccountingDbContext>();
        var selection=new AccountingFiscalCorrectionSelectionV1(request.InvoiceId,request.Lines[0].QuantityProof!.SourceLineId,FiscalSqlSourceVersion(request),2m,"resale");
        var source=await owner.PreviewAsync(selection,_=>Task.CompletedTask);var proposal=Guid.NewGuid();
        await owner.ProposeAsync(new(proposal,selection,source.PreparationVersion,period,DocumentDate,"SENTETIK late authority"),CorrectionMetadata(Guid.Parse("f0420000-0000-4000-8000-000000000001"),"late-prepare",false),_=>Task.CompletedTask);
        var decision=new DecideAccountingFiscalCorrectionV1(1,true,"SENTETIK late authority");var metadata=CorrectionMetadata(VoucherChecker,"late-approve",true);
        await Assert.ThrowsAsync<IOException>(()=>owner.DecideAsync(proposal,decision,metadata,async ct=>{
            if(await db.Journals.AsNoTracking().AnyAsync(x=>x.CorrectionId==proposal,ct))throw new IOException("SENTETIK grant revoked after native posting; owner fence refuses commit");
        }));
        Assert.Equal(0,await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND CorrectionId=@id",("@c",CompanyA),("@id",proposal)));
        Assert.Equal(1,await run.ScalarAsync<int>("SELECT Status FROM accounting.FiscalCorrections WHERE CompanyId=@c AND Id=@id",("@c",CompanyA),("@id",proposal)));
        Assert.Empty(db.ChangeTracker.Entries());
        var retry=await owner.DecideAsync(proposal,decision,metadata,_=>Task.CompletedTask);Assert.False(retry.IsReplay);
        Assert.True((await owner.DecideAsync(proposal,decision,metadata,_=>Task.CompletedTask)).IsReplay);
        Assert.Equal(1,await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND CorrectionId=@id",("@c",CompanyA),("@id",proposal)));
    }
    [SqlServerFact]
    public async Task Concurrent_partial_correction_approvals_cannot_exceed_the_same_original_quantity_or_value()
    {
        await using var run=await Run.StartAsync(false);await run.ConfigureMappingAsync(purchase:true,fiscalResale:true,resaleAccount:Expense770);
        var request=FiscalSqlPurchase();var admission=await run.AdmitAsync(CompanyA,request);await OpenVoucherPeriod(run);
        var posted=await ApproveVoucher(run,admission.VoucherDraftId!.Value,_=>Task.CompletedTask);
        var period=await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@id",("@c",CompanyA),("@id",posted.JournalId!.Value));
        // SQL's exact decimal(38,18) zero side and a native empty-side sum are numerically identical
        // despite their retained representation. Admission must use numeric equality, not JSON bytes.
        await using (var proofScope = run.Factory.Services.CreateAsyncScope())
        {
            var services = proofScope.ServiceProvider;
            var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
            var db = services.GetRequiredService<AccountingDbContext>();
            var line = await db.JournalLines.AsNoTracking().SingleAsync(x => x.JournalId == posted.JournalId
                && x.AccountId == Inventory150 && x.Debit == 1000m); // The second line of the invoice is 200 on the same account.
            // Reproduce the original preparation mismatch without weakening the real Settings guard.
            Assert.False(services.GetRequiredService<GoymenERP.BuildingBlocks.Security.ICurrentUser>().IsAuthenticated);
            var unavailableProfile = await Assert.ThrowsAsync<AccountingAmountScaleException>(() =>
                services.GetRequiredService<AccountingAmountScaleVerifier>().ReadProfileAsync(CompanyA, request.CurrencyId, DocumentDate));
            Assert.Equal("settings_access_denied", unavailableProfile.Code);
            var nativeEmptySide = Array.Empty<decimal>().Sum();
            Assert.Equal(nativeEmptySide, line.Credit);
            Assert.NotEqual(decimal.GetBits(nativeEmptySide)[3], decimal.GetBits(line.Credit)[3]);
            var owner = FiscalCorrectionOwner(services, company, request);
            var selection = new AccountingFiscalCorrectionSelectionV1(request.InvoiceId,
                request.Lines[0].QuantityProof!.SourceLineId, FiscalSqlSourceVersion(request), 6m, "resale");
            Assert.Equal(600m, (await owner.PreviewAsync(selection, _ => Task.CompletedTask)).SelectedValue);
            // These are deliberate corruption probes in this test's isolated synthetic database only.
            // Each preserves valid SQL scalar values but must fail the original posting's exact proof.
            var key = $"CompanyId='{CompanyA:D}' AND JournalId='{posted.JournalId.Value:D}' AND LineNumber={line.LineNumber}";
            foreach (var change in new[] {
                "Debit=Debit+0.01",
                $"AccountId='{Expense770:D}'",
                "Credit=Debit, Debit=0" })
            {
                try
                {
                    await run.ExecuteAsync($"UPDATE accounting.JournalLines SET {change} WHERE {key}");
                    await Assert.ThrowsAsync<AccountingStoreException>(() => owner.PreviewAsync(selection, _ => Task.CompletedTask));
                    Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FiscalCorrections WHERE CompanyId=@c", ("@c", CompanyA)));
                }
                finally
                {
                    await run.ExecuteAsync($"UPDATE accounting.JournalLines SET AccountId='{line.AccountId:D}', Debit={line.Debit.ToString(System.Globalization.CultureInfo.InvariantCulture)}, Credit={line.Credit.ToString(System.Globalization.CultureInfo.InvariantCulture)} WHERE {key}");
                }
            }
            Assert.Equal(600m, (await owner.PreviewAsync(selection, _ => Task.CompletedTask)).SelectedValue);
        }
        var proposals=new[]{Guid.NewGuid(),Guid.NewGuid()};
        await using(var scope=run.Factory.Services.CreateAsyncScope())
        {
            var services=scope.ServiceProvider;var company=services.GetRequiredService<ICompanyContext>();company.Set(CompanyA);var owner=FiscalCorrectionOwner(services,company,request);
            var selection=new AccountingFiscalCorrectionSelectionV1(request.InvoiceId,request.Lines[0].QuantityProof!.SourceLineId,FiscalSqlSourceVersion(request),6m,"resale");
            var source=await owner.PreviewAsync(selection,_=>Task.CompletedTask);
            for(var i=0;i<proposals.Length;i++)await owner.ProposeAsync(new(proposals[i],selection,source.PreparationVersion,period,DocumentDate,"SENTETIK shared source quantity"),CorrectionMetadata(Guid.Parse("f0420000-0000-4000-8000-000000000001"),"race-prepare-"+i,false),_=>Task.CompletedTask);
        }
        async Task<Exception?> Approve(Guid id)
        {
            await using var scope=run.Factory.Services.CreateAsyncScope();var company=scope.ServiceProvider.GetRequiredService<ICompanyContext>();company.Set(CompanyA);
            return await Record.ExceptionAsync(()=>FiscalCorrectionOwner(scope.ServiceProvider,company,request).DecideAsync(id,new(1,true,"SENTETIK concurrent six of ten"),CorrectionMetadata(VoucherChecker,"race-approve-"+id.ToString("N"),true),_=>Task.CompletedTask));
        }
        var outcomes=await Task.WhenAll(proposals.Select(Approve));
        if (outcomes.Count(x => x is null) != 1 || outcomes.Count(x => x is AccountingStoreException) != 1)
        {
            static string FailureKind(Exception? error) => error switch
            {
                null => "success",
                AccountingStoreException => "accounting",
                Microsoft.Data.SqlClient.SqlException => "sql",
                InvalidOperationException => "invalid_operation",
                _ => "other"
            };
            output.WriteLine("CI_SAFE_DIAGNOSTIC:fiscal_correction_race_" + FailureKind(outcomes[0]) + "_" + FailureKind(outcomes[1]));
            // Keep one canonical exception block; the paired closed kinds above retain both outcomes.
            var firstFailure = outcomes.FirstOrDefault(error => error is not null);
            if (firstFailure is not null) NativeSqlExceptionDiagnostic.WriteFailure(output.WriteLine, firstFailure);
        }
        Assert.Single(outcomes,x=>x is null);Assert.IsType<AccountingStoreException>(Assert.Single(outcomes,x=>x is not null));
        Assert.Equal(1,await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FiscalCorrections WHERE CompanyId=@c AND Status=2",("@c",CompanyA)));
        Assert.Equal(1,await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND LinkedJournalId=@id AND Kind=3",("@c",CompanyA),("@id",posted.JournalId.Value)));
        Assert.Equal(600m,await run.ScalarAsync<decimal>("SELECT SUM(l.Debit) FROM accounting.JournalLines l JOIN accounting.Journals j ON j.CompanyId=l.CompanyId AND j.Id=l.JournalId WHERE j.CompanyId=@c AND j.LinkedJournalId=@id AND j.Kind=3",("@c",CompanyA),("@id",posted.JournalId.Value)));

        // Reuse this migrated database for the same race on one ORIGINAL split bucket (4+4 cannot consume seven).
        var splitInvoice = Guid.Parse("f0420000-0000-4000-8000-000000000071");
        var split = request with { InvoiceId = splitInvoice, SourceDocumentId = Guid.Parse("f0420000-0000-4000-8000-000000000072"),
            IdempotencyKey = AccountingSourceDocumentKindsV1.PurchaseInvoiceKey(splitInvoice, request.FinalizedVersion) };
        var splitAdmission = await run.AdmitAsync(CompanyA, split);
        await RecordFiscalSql(run, split, "SENTETIK-split-race-source", voucherVersion: 1);
        Guid splitJournal;
        await using (var posting = new VoucherApprovalScope(run))
        {
            var result = await posting.Service.ApproveAsync(splitAdmission.VoucherDraftId!.Value, 2, Key("split-race-post"));
            Assert.Equal(AccountingApiStatus.Ok, result.Status); splitJournal = result.Resource!.JournalId!.Value;
        }
        AccountingFiscalCorrectionSelectionV1 splitSelection;
        var splitProposals = new[] { Guid.NewGuid(), Guid.NewGuid() };
        await using (var preparation = run.Factory.Services.CreateAsyncScope())
        {
            var services = preparation.ServiceProvider; var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
            var db = services.GetRequiredService<AccountingDbContext>();
            var candidateOwner = new AccountingFiscalCorrectionStoreV1(db, company, new CorrectionCandidateSqlSources(db, company, [request, split]),
                services.GetRequiredService<IAccountingPostingAccountMappingResolverV1>(), new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)),
                FiscalCorrectionPostingStore(services, company), services.GetRequiredService<IAuditEventCollector>(), services.GetRequiredService<IAuditTransactionWriterV1>(), TimeProvider.System);
            var candidate = Assert.Single((await candidateOwner.CandidatesAsync(0, _ => Task.CompletedTask)).Items,
                x => x.SourceId == splitInvoice && x.CurrentPurpose == "production-input");
            splitSelection = new(splitInvoice, candidate.SourceLineId, FiscalSqlSourceVersion(split), 4m, "resale", candidate.Origin);
            var preview = await candidateOwner.PreviewAsync(splitSelection, _ => Task.CompletedTask);
            foreach (var id in splitProposals)
                await candidateOwner.ProposeAsync(new(id, splitSelection, preview.PreparationVersion, period, DocumentDate, "SENTETIK split race"),
                    CorrectionMetadata(Guid.Parse("f0420000-0000-4000-8000-000000000001"), "split-race-prepare-" + id.ToString("N"), false), _ => Task.CompletedTask);
        }
        async Task<Exception?> ApproveSplit(Guid id)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope(); var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
            return await Record.ExceptionAsync(() => FiscalCorrectionOwner(scope.ServiceProvider, company, split).DecideAsync(id,
                new(1, true, "SENTETIK split four of seven"), CorrectionMetadata(VoucherChecker, "split-race-approve-" + id.ToString("N"), true), _ => Task.CompletedTask));
        }
        var splitOutcomes = await Task.WhenAll(splitProposals.Select(ApproveSplit));
        Assert.Single(splitOutcomes, x => x is null); Assert.IsType<AccountingStoreException>(Assert.Single(splitOutcomes, x => x is not null));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FiscalCorrections WHERE CompanyId=@c AND SourceJournalId=@j AND Status=2", ("@c", CompanyA), ("@j", splitJournal)));
        Assert.Equal(400m, await run.ScalarAsync<decimal>("SELECT SUM(l.Debit) FROM accounting.JournalLines l JOIN accounting.Journals j ON j.CompanyId=l.CompanyId AND j.Id=l.JournalId WHERE j.CompanyId=@c AND j.LinkedJournalId=@j AND j.Kind=3", ("@c", CompanyA), ("@j", splitJournal)));
    }
    private sealed class CorrectionCandidateSqlSources(AccountingDbContext db, ICompanyContext company,
        IReadOnlyList<AccountingSourceDocumentAdmissionRequestV1> requests) : IAccountingFiscalClassificationSourceReaderV1, IAccountingFiscalCorrectionDecisionSourceReaderV1
    {
        public Task<IReadOnlyList<AccountingFiscalClassificationSourceV1>?> ReadLinesAsync(Guid c, Guid id, CancellationToken token = default)
        {
            var request = requests.SingleOrDefault(x => x.InvoiceId == id);
            return request is null ? Task.FromResult<IReadOnlyList<AccountingFiscalClassificationSourceV1>?>(null)
                : new FiscalSqlSource(db, company, request).ReadLinesAsync(c, id, token);
        }
        public Task<AccountingFiscalClassificationSourceV1?> ReadAsync(Guid c, Guid id, Guid line, CancellationToken token = default)
        {
            var request = requests.SingleOrDefault(x => x.InvoiceId == id);
            return request is null ? Task.FromResult<AccountingFiscalClassificationSourceV1?>(null)
                : new FiscalSqlSource(db, company, request).ReadAsync(c, id, line, token);
        }
        public async Task<AccountingFiscalClassificationSourceV1?> ReadForPendingCorrectionAsync(Guid c, Guid id, CancellationToken token = default)
        {
            var proof = await new AccountingFiscalCorrectionPendingSourceReadV1(db, company).ReadPendingSourceAsync(c, id, token);
            return proof is null ? null : await ReadAsync(c, proof.SourceId, proof.SourceLineId, token);
        }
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
    // The native source-voucher fixture already posts this synthetic currency through this profile.
    // A direct service scope has no HTTP identity; its real Settings provider must continue to deny reads.
    // Bind correction preview and the REAL posting store to the same explicit fixture money boundary.
    private static AccountingStore FiscalCorrectionPostingStore(IServiceProvider services, ICompanyContext company) =>
        new(services.GetRequiredService<AccountingDbContext>(), company,
            services.GetRequiredService<IAuditEventCollector>(), TimeProvider.System,
            new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)),
            normalApprovalAuditWriter: services.GetRequiredService<IAuditTransactionWriterV1>());

    private static AccountingFiscalCorrectionStoreV1 FiscalCorrectionOwner(IServiceProvider services, ICompanyContext company,
        AccountingSourceDocumentAdmissionRequestV1 request, bool failAudit = false)
    {
        var db = services.GetRequiredService<AccountingDbContext>(); var writer = services.GetRequiredService<IAuditTransactionWriterV1>();
        return new(db, company, new CorrectionSqlSource(db, company, request), services.GetRequiredService<IAccountingPostingAccountMappingResolverV1>(),
            new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)),
            FiscalCorrectionPostingStore(services, company), services.GetRequiredService<IAuditEventCollector>(),
            failAudit ? new FailAfterFiscalAudit(writer) : writer, TimeProvider.System);
    }
}
