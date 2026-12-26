using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Unposted_fiscal_revision_is_consumed_by_native_view_and_posting_without_rewriting_source_tax_or_payable()
    {
        await using var run = await Run.StartAsync(false); await run.ConfigureMappingAsync(purchase: true, fiscalResale: true);
        var request = FiscalSqlPurchase(); var admitted = await run.AdmitAsync(CompanyA, request);
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, admitted.Outcome);
        var id = admitted.VoucherDraftId!.Value;
        var originalNet = await run.ScalarAsync<decimal>("SELECT SUM(Amount) FROM accounting.SourceDocumentVoucherDraftLines WHERE CompanyId=@c AND DraftId=@id AND MappingKey='inventory'", ("@c", CompanyA), ("@id", id));
        var written = await RecordFiscalSql(run, request, "SENTETIK-fiscal-existing-draft", voucherVersion: 1);
        Assert.Equal(id, written.Revision.EffectiveNet!.VoucherId); Assert.Equal(1, written.Revision.EffectiveNet.VoucherVersionBefore);
        var replay = await RecordFiscalSql(run, request, "SENTETIK-fiscal-existing-draft", voucherVersion: 1);
        Assert.True(replay.IsReplay); Assert.Equal(written.OriginalCorrelationId, replay.OriginalCorrelationId);
        await Assert.ThrowsAsync<AccountingStoreException>(() => RecordFiscalSql(run, request, "SENTETIK-fiscal-existing-draft", quantity: 6m, voucherVersion: 1));
        var workspace = await ReadFiscalEffectiveWorkspace(run, request);
        var currentLine = Assert.Single(workspace.Lines);
        Assert.Equal(("AwaitingPosting", id, "2", "1", "1"),
            (currentLine.State, currentLine.VoucherId!.Value, currentLine.VoucherVersion, currentLine.AdmissionVersion, currentLine.ClassificationVersion));
        Assert.Equal(1, written.Revision.Source.PostingState!.VoucherVersion);
        Assert.Equal(1, written.Revision.EffectiveNet.VoucherVersionBefore);
        Assert.Equal(request.Lines[0].LineNumber, currentLine.SourceLineNumber);
        Assert.Equal(new[] { new AccountingFiscalClassificationWorkspaceShareV1("production-input", "7"), new("resale", "3") }, currentLine.Shares);
        var view = await ReadFiscalVoucher(run, id);
        Assert.Equal(2, view.Version);
        Assert.Equal(new[] { "700", "300", "200" }, view.Lines.Where(x => x.MappingKey == "inventory").Select(x => x.FunctionalAmount));
        Assert.Equal("240", Assert.Single(view.Lines, x => x.MappingKey == "vat-input").FunctionalAmount);
        Assert.Equal("1440", Assert.Single(view.Lines, x => x.MappingKey == "payable").FunctionalAmount);
        Assert.Equal(originalNet, await run.ScalarAsync<decimal>("SELECT SUM(Amount) FROM accounting.SourceDocumentVoucherDraftLines WHERE CompanyId=@c AND DraftId=@id AND MappingKey='inventory'", ("@c", CompanyA), ("@id", id)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDraftLines WHERE CompanyId=@c AND DraftId=@id AND MappingKey='inventory'", ("@c", CompanyA), ("@id", id)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
        await OpenVoucherPeriod(run);
        await using var owner = new VoucherApprovalScope(run);
        var stale = await owner.Service.ApproveAsync(id, 1, Key("fiscal-stale-voucher"));
        Assert.Equal(AccountingApiStatus.Conflict, stale.Status);
        var posted = await owner.Service.ApproveAsync(id, 2, Key("fiscal-current-voucher"));
        Assert.Equal(AccountingApiStatus.Ok, posted.Status); Assert.Equal("Posted", posted.Resource!.Status);
        Assert.Equal(view.Lines, posted.Resource.Lines);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Id=@id", ("@c", CompanyA), ("@id", id)));
        Assert.Equal(1200m, await run.ScalarAsync<decimal>("SELECT FunctionalNet FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND Id=@id", ("@c", CompanyA), ("@id", id)));
        await Assert.ThrowsAsync<AccountingStoreException>(() => RecordFiscalSql(run, request, "SENTETIK-fiscal-posted-refused", classificationVersion: 1, voucherVersion: 3));
        Assert.Empty((await ReadFiscalEffectiveWorkspace(run, request)).Lines);
        await AssertFiscalSqlCounts(run, revisions: 1, commands: 1, audits: 1, drafts: 1);
    }

    [SqlServerFact]
    public async Task Unposted_fiscal_snapshot_and_header_pointer_roll_back_with_actual_audit_failure_then_original_key_recovers()
    {
        await using var run = await Run.StartAsync(false); await run.ConfigureMappingAsync(purchase: true, fiscalResale: true);
        var request = FiscalSqlPurchase(); var admitted = await run.AdmitAsync(CompanyA, request); var id = admitted.VoucherDraftId!.Value;
        await Assert.ThrowsAsync<IOException>(() => RecordFiscalSql(run, request, "SENTETIK-fiscal-draft-rollback", failAfterAudit: true, voucherVersion: 1));
        await AssertFiscalSqlCounts(run, revisions: 0, commands: 0, audits: 0, drafts: 1);
        Assert.Equal(1, (await ReadFiscalVoucher(run, id)).Version);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND Id=@id AND FiscalClassificationVersionsJson IS NULL", ("@c", CompanyA), ("@id", id)));
        var recovered = await RecordFiscalSql(run, request, "SENTETIK-fiscal-draft-rollback", voucherVersion: 1);
        Assert.False(recovered.IsReplay); Assert.Equal(2, (await ReadFiscalVoucher(run, id)).Version);
    }

    [SqlServerFact]
    public async Task Native_posting_and_unposted_classification_on_one_voucher_version_have_only_one_winner()
    {
        await using var run = await Run.StartAsync(false); await run.ConfigureMappingAsync(purchase: true, fiscalResale: true);
        var request = FiscalSqlPurchase(); var admitted = await run.AdmitAsync(CompanyA, request); var id = admitted.VoucherDraftId!.Value;
        await OpenVoucherPeriod(run);
        async Task<Exception?> Classify() => await Record.ExceptionAsync(() => RecordFiscalSql(run, request, "SENTETIK-fiscal-draft-post-race", voucherVersion: 1));
        async Task<Exception?> Post() => await Record.ExceptionAsync(() => ApproveVoucher(run, id, _ => Task.CompletedTask));
        var results = await Task.WhenAll(Classify(), Post());
        Assert.Single(results, x => x is null);
        Assert.All(results.Where(x => x is not null), error => Assert.True(error is AccountingStoreException or AccountingVersionConflictException
            or SqlException or DbUpdateException, error!.ToString()));
        var revisions = await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FiscalClassificationRevisions WHERE CompanyId=@c", ("@c", CompanyA));
        var journals = await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA));
        Assert.Equal(1, revisions + journals);
        Assert.Equal(2, (await ReadFiscalVoucher(run, id)).Version);
    }

    [SqlServerFact]
    public async Task Tiny_unposted_net_keeps_full_quantity_but_posts_no_zero_or_negative_journal_lines()
    {
        await using var run = await Run.StartAsync(false); await run.ConfigureMappingAsync(purchase: true, fiscalResale: true);
        var original = FiscalSqlPurchase();
        var request = original with { DocumentTotals = new("0.01", "0", "0", "0.01"), FunctionalTotals = new("0.01", "0", "0", "0.01"),
            Lines = [original.Lines[0] with { Net = "0.01", Vat = "0", Withholding = "0" }] };
        var admitted = await run.AdmitAsync(CompanyA, request); Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, admitted.Outcome);
        var id = admitted.VoucherDraftId!.Value;
        var written = await RecordFiscalSql(run, request, "SENTETIK-fiscal-tiny-draft", voucherVersion: 1);
        Assert.Equal(10m, written.Revision.Shares.Sum(x => x.Quantity));
        Assert.Equal(.01m, Assert.Single(written.Revision.EffectiveNet!.Lines).Amount);
        await OpenVoucherPeriod(run); await using var owner = new VoucherApprovalScope(run);
        var posted = await owner.Service.ApproveAsync(id, 2, Key("fiscal-tiny-post"));
        Assert.Equal(AccountingApiStatus.Ok, posted.Status);
        Assert.All(posted.Resource!.Lines, line => Assert.Equal("0.01", line.FunctionalAmount));
        Assert.Equal(2, posted.Resource.Lines.Count);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines WHERE CompanyId=@c AND (Debit + Credit<=0 OR Debit<0 OR Credit<0)", ("@c", CompanyA)));
    }

    private static async Task<AccountingFiscalClassificationWorkspaceV1> ReadFiscalEffectiveWorkspace(Run run,
        AccountingSourceDocumentAdmissionRequestV1 request)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var db = services.GetRequiredService<AccountingDbContext>();
        var owner = new AccountingFiscalClassificationSharesStoreV1(db, company, new FiscalSqlSource(db, company, request),
            services.GetRequiredService<IAuditEventCollector>(), services.GetRequiredService<IAuditTransactionWriterV1>(), TimeProvider.System);
        return await owner.WorkspaceAsync(0, _ => Task.CompletedTask);
    }

    private static async Task<AccountingSourceVoucherViewV1> ReadFiscalVoucher(Run run, Guid id)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        services.GetRequiredService<ICompanyContext>().Set(CompanyA);
        return await services.GetRequiredService<IAccountingSourceVoucherStoreV1>().FindAsync(id) ?? throw new InvalidOperationException("SENTETIK missing native voucher");
    }
}
