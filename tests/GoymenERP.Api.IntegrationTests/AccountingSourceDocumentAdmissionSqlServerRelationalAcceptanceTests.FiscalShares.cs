using System.Data;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Fiscal_quantity_revision_retains_native_command_replay_and_original_admission_without_a_second_financial_event()
    {
        await using var run = await Run.StartAsync(false);
        var request = FiscalSqlPurchase(); await run.AdmitAsync(CompanyA, request);
        var originalHash = await run.ScalarAsync<string>("SELECT RequestHash FROM accounting.SourceDocumentAdmissions WHERE CompanyId=@c AND SourceDocumentId=@id", ("@c", CompanyA), ("@id", request.SourceDocumentId));
        var first = await RecordFiscalSql(run, request, "SENTETIK-fiscal-original");
        Assert.False(first.IsReplay); Assert.Equal(1, first.Revision.Version);
        var replay = await RecordFiscalSql(run, request, "SENTETIK-fiscal-original");
        Assert.True(replay.IsReplay); Assert.Equal(first.OriginalCorrelationId, replay.OriginalCorrelationId);
        Assert.Equal(first.Revision.Source, replay.Revision.Source);
        Assert.Equal(first.Revision.Shares, replay.Revision.Shares);
        await Assert.ThrowsAsync<AccountingStoreException>(() => RecordFiscalSql(run, request, "SENTETIK-fiscal-original", quantity: 6m));
        await AssertFiscalSqlCounts(run, revisions: 1, commands: 1, audits: 1, drafts: 0);
        Assert.Equal(10m, first.Revision.Shares.Sum(x => x.Quantity));
        Assert.Equal(originalHash, await run.ScalarAsync<string>("SELECT RequestHash FROM accounting.SourceDocumentAdmissions WHERE CompanyId=@c AND SourceDocumentId=@id", ("@c", CompanyA), ("@id", request.SourceDocumentId)));
        await using (var current = run.Factory.Services.CreateAsyncScope())
        {
            var services = current.ServiceProvider; var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
            var db = services.GetRequiredService<AccountingDbContext>();
            var owner = new AccountingFiscalClassificationSharesStoreV1(db, company, new FiscalSqlSource(db, company, request),
                services.GetRequiredService<IAuditEventCollector>(), services.GetRequiredService<IAuditTransactionWriterV1>(), TimeProvider.System);
            var workspace = await owner.WorkspaceAsync(0, _ => Task.CompletedTask);
            Assert.Equal(CompanyA, workspace.CompanyId); Assert.Null(workspace.NextOffset);
            var line = Assert.Single(workspace.Lines);
            Assert.Equal((request.InvoiceId, request.Lines[0].QuantityProof!.SourceLineId, FiscalSqlSourceVersion(request), "1", "1", "10", "AdmissionWaiting"),
                (line.SourceId, line.SourceLineId, line.SourceVersion, line.AdmissionVersion, line.ClassificationVersion, line.SourceQuantity, line.State));
            Assert.Equal(new[] { new AccountingFiscalClassificationWorkspaceShareV1("production-input", "7"), new("resale", "3") }, line.Shares);
        }
        await using (var foreign = run.Factory.Services.CreateAsyncScope())
        {
            var services = foreign.ServiceProvider; var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyB);
            var db = services.GetRequiredService<AccountingDbContext>();
            var owner = new AccountingFiscalClassificationSharesStoreV1(db, company, new FiscalSqlSource(db, company, request),
                services.GetRequiredService<IAuditEventCollector>(), services.GetRequiredService<IAuditTransactionWriterV1>(), TimeProvider.System);
            Assert.Null(await owner.ReadAsync(request.SourceDocumentId, request.Lines[0].QuantityProof!.SourceLineId));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE CompanyId=@c AND Status=1 AND VoucherDraftId IS NULL", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Fiscal_revision_command_and_actual_audit_append_roll_back_together_after_writer_failure()
    {
        await using var run = await Run.StartAsync(false);
        var request = FiscalSqlPurchase(); await run.AdmitAsync(CompanyA, request);
        await Assert.ThrowsAsync<IOException>(() => RecordFiscalSql(run, request, "SENTETIK-fiscal-rollback", failAfterAudit: true));
        await AssertFiscalSqlCounts(run, revisions: 0, commands: 0, audits: 0, drafts: 0);
        var recovered = await RecordFiscalSql(run, request, "SENTETIK-fiscal-rollback");
        Assert.False(recovered.IsReplay); Assert.Equal(1, recovered.Revision.Version);
        await AssertFiscalSqlCounts(run, revisions: 1, commands: 1, audits: 1, drafts: 0);
    }

    [SqlServerFact]
    public async Task Two_fiscal_writers_on_one_expected_revision_leave_exactly_one_immutable_quantity_assignment()
    {
        await using var run = await Run.StartAsync(false);
        var request = FiscalSqlPurchase(); await run.AdmitAsync(CompanyA, request);
        async Task<Exception?> Write(string key) => await Record.ExceptionAsync(() => RecordFiscalSql(run, request, key));
        var outcomes = await Task.WhenAll(Write("SENTETIK-fiscal-race-a"), Write("SENTETIK-fiscal-race-b"));
        Assert.Single(outcomes, x => x is null);
        // EF's non-retrying SQL Server strategy wraps a save deadlock (1205) in InvalidOperationException; accept only
        // that exact wrapper of a real deadlock besides the native refusal and the raw database failures.
        static bool WrappedDeadlock(Exception error) => error is InvalidOperationException { InnerException: { } inner }
            && (inner as SqlException ?? inner.InnerException as SqlException) is { Number: 1205 };
        Assert.All(outcomes.Where(x => x is not null), error => Assert.True(error is AccountingStoreException or SqlException
            or Microsoft.EntityFrameworkCore.DbUpdateException || WrappedDeadlock(error!), error!.ToString()));
        await AssertFiscalSqlCounts(run, revisions: 1, commands: 1, audits: 1, drafts: 0);
    }

    [SqlServerFact]
    public async Task Fiscal_share_writer_and_native_admission_creation_cannot_commit_different_revision_answers()
    {
        await using var run = await Run.StartAsync(false);
        var request = FiscalSqlPurchase(); await run.AdmitAsync(CompanyA, request);
        await run.ConfigureMappingAsync(purchase: true);
        // The deliberately old caller has no classification planner. Its native transactional version guard
        // must refuse if the share wins; a created native voucher must make the concurrent share refuse.
        async Task<Exception?> Classify() => await Record.ExceptionAsync(() => RecordFiscalSql(run, request, "SENTETIK-fiscal-vs-admission"));
        var classify = Classify(); var admit = run.AdmitAsync(CompanyA, request);
        await Task.WhenAll(classify, admit);
        var revisions = await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FiscalClassificationRevisions WHERE CompanyId=@c", ("@c", CompanyA));
        var drafts = await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c", ("@c", CompanyA));
        Assert.Equal(1, revisions + drafts);
        Assert.InRange(revisions, 0, 1); Assert.InRange(drafts, 0, 1);
        if (drafts == 1) { Assert.NotNull(await classify); Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, (await admit).Outcome); }
        else { Assert.Null(await classify); Assert.NotEqual(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, (await admit).Outcome); }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Fiscal_revision_Down_guard_passes_empty_then_refuses_real_retained_quantity_and_replay_history()
    {
        await using var run = await Run.StartAsync(false);
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddAccountingFiscalClassificationRevisions();
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var request = FiscalSqlPurchase(); await run.AdmitAsync(CompanyA, request);
        await RecordFiscalSql(run, request, "SENTETIK-fiscal-down");
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52367, refused.Number);
        await AssertFiscalSqlCounts(run, revisions: 1, commands: 1, audits: 1, drafts: 0);
    }

    [SqlServerFact]
    public async Task Fiscal_revision_Down_guard_preserves_native_consumed_zero_revision_provenance_even_without_quantity_revisions()
    {
        await using var run = await Run.StartAsync(false); await run.ConfigureMappingAsync(purchase: true);
        var request = FiscalSqlPurchase();
        await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var helper = new AccountingFiscalClassificationAdmissionV1(new NoFiscalSqlRevisions(), new VoucherCurrencies(),
            new AccountingAmountScaleVerifier(services.GetRequiredService<ISettingsPrerequisiteProvider>()));
        var service = new AccountingSourceDocumentAdmissionServiceV1(services.GetRequiredService<IAccountingSourceDocumentAdmissionStoreV1>(),
            services.GetRequiredService<IAccountingPostingAccountMappingResolverV1>(), new HostAuthority(), company,
            services.GetRequiredService<GoymenERP.BuildingBlocks.Observability.ICorrelationContext>(), helper,
            voucherOwners: services.GetRequiredService<IAccountingVoucherOwnerReadPortV1>());
        var admitted = await service.AdmitAsync(request);
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, admitted.Outcome);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FiscalClassificationRevisions WHERE CompanyId=@c", ("@c", CompanyA)));
        var provenance = await run.ScalarAsync<string>("SELECT FiscalClassificationVersionsJson FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND Id=@id",
            ("@c", CompanyA), ("@id", admitted.VoucherDraftId!.Value));
        Assert.Contains(request.Lines[0].QuantityProof!.SourceLineId.ToString("D"), provenance);
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddAccountingFiscalClassificationRevisions();
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard)); Assert.Equal(52367, refused.Number);
        Assert.Equal(provenance, await run.ScalarAsync<string>("SELECT FiscalClassificationVersionsJson FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND Id=@id",
            ("@c", CompanyA), ("@id", admitted.VoucherDraftId.Value)));
    }
    private sealed class NoFiscalSqlRevisions : IAccountingFiscalClassificationSharesStoreV1
    {
        public Task<AccountingFiscalClassificationRevisionV1?> ReadAsync(Guid source, Guid line, CancellationToken token = default) => Task.FromResult<AccountingFiscalClassificationRevisionV1?>(null);
        public Task<AccountingFiscalClassificationWriteV1> RecordAsync(RecordAccountingFiscalClassificationSharesV1 request,
            AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default) => throw new NotSupportedException();
    }

    // This synthetic boundary represents the retained finalized invoice, without a later Finance acknowledgement.
    private static string FiscalSqlSourceVersion(AccountingSourceDocumentAdmissionRequestV1 request)
    {
        Assert.True(request.FinalizedVersion > 0);
        return request.FinalizedVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static AccountingSourceDocumentAdmissionRequestV1 FiscalSqlPurchase()
    {
        var request = Request(CompanyA);
        return request with { DocumentKind = AccountingSourceDocumentKindsV1.PurchaseInvoice,
            IdempotencyKey = AccountingSourceDocumentKindsV1.PurchaseInvoiceKey(request.InvoiceId, request.FinalizedVersion),
            Lines = [request.Lines[0] with { ItemType = "goods", LinePurpose = "production-input",
                QuantityProof = new(Guid.Parse("e0420000-0000-4000-8000-000000000017"), Guid.Parse("e0420000-0000-4000-8000-000000000018"),
                    Guid.Parse("e0420000-0000-4000-8000-000000000019"), 10m, Guid.Parse("e0420000-0000-4000-8000-000000000020"), 7, 3) },
                request.Lines[1] with { ItemType = "goods", LinePurpose = "production-input" }] };
    }
    private static async Task<AccountingFiscalClassificationWriteV1> RecordFiscalSql(Run run,
        AccountingSourceDocumentAdmissionRequestV1 request, string key, decimal quantity = 7m, bool failAfterAudit = false,
        long admissionVersion = 1, long classificationVersion = 0, long? voucherVersion = null)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        var company = services.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var db = services.GetRequiredService<AccountingDbContext>();
        var writer = services.GetRequiredService<IAuditTransactionWriterV1>();
        var owner = new AccountingFiscalClassificationSharesStoreV1(db, company, new FiscalSqlSource(db, company, request),
            services.GetRequiredService<IAuditEventCollector>(), failAfterAudit ? new FailAfterFiscalAudit(writer) : writer, TimeProvider.System,
            services.GetRequiredService<IAccountingPostingAccountMappingResolverV1>(), new VoucherCurrencies(),
            new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)));
        var proof = request.Lines[0].QuantityProof!;
        var command = new RecordAccountingFiscalClassificationSharesV1(request.InvoiceId, proof.SourceLineId, FiscalSqlSourceVersion(request), admissionVersion, classificationVersion,
            [new("production-input", quantity), new("resale", 10m - quantity)], voucherVersion);
        var metadata = new AccountingCommandMetadata(VoucherChecker.ToString("D"), AccountingFiscalClassificationPermissionNamesV1.Manage,
            ["SENTETIK-FISCAL"], "SENTETIK-fiscal-correlation-" + key, null, key, "Integration");
        return await owner.RecordAsync(command, metadata, _ => Task.CompletedTask);
    }
    private static async Task AssertFiscalSqlCounts(Run run, int revisions, int commands, int audits, int drafts)
    {
        Assert.Equal(revisions, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FiscalClassificationRevisions WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(commands, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId=@c AND CommandName=@command", ("@c", CompanyA), ("@command", AccountingFiscalClassificationSharesStoreV1.Command)));
        Assert.Equal(audits, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId=@c AND EventType=@command", ("@c", CompanyA), ("@command", AccountingFiscalClassificationSharesStoreV1.Command)));
        Assert.Equal(drafts, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c", ("@c", CompanyA)));
    }
    /// <summary>SYNTHETIC frozen Purchasing owner adapter over the genuine admitted request. These tests establish
    /// Accounting SQL transaction behavior; producer master/profile admission has its own owner tests.</summary>
    private sealed class FiscalSqlSource(AccountingDbContext db, ICompanyContext company,
        AccountingSourceDocumentAdmissionRequestV1 request) : IAccountingFiscalClassificationSourceReaderV1
    {
        public async Task<IReadOnlyList<AccountingFiscalClassificationSourceV1>?> ReadLinesAsync(Guid companyId, Guid sourceId, CancellationToken token = default)
        {
            var line = await ReadAsync(companyId, sourceId, request.Lines[0].QuantityProof!.SourceLineId, token);
            return line is null ? null : Array.AsReadOnly(new[] { line });
        }
        public async Task<AccountingFiscalClassificationSourceV1?> ReadAsync(Guid companyId, Guid sourceId, Guid sourceLineId, CancellationToken token = default)
        {
            var proof = request.Lines[0].QuantityProof!;
            if (companyId != request.CompanyId || sourceId != request.InvoiceId || sourceLineId != proof.SourceLineId) return null;
            var state = await new AccountingFiscalClassificationPostingStateReaderV1(db, company)
                .ReadAsync(companyId, sourceId, request.FinalizedVersion, request.SourceDocumentId, token);
            return state is null ? null : new(companyId, sourceId, sourceLineId, FiscalSqlSourceVersion(request), proof.UnitId, proof.UnitProfileId,
                proof.UnitProfileVersion, proof.QuantityScale, proof.Quantity, request.DocumentDate, "goods", "production-input",
                request.SourceDocumentId, request.FinalizedVersion, state, proof, request.Lines[0].LineNumber, request.OfficialInvoiceNo);
        }
    }
    private sealed class FailAfterFiscalAudit(IAuditTransactionWriterV1 inner) : IAuditTransactionWriterV1
    {
        public bool HasPendingDrafts => inner.HasPendingDrafts;
        public async Task WritePendingAsync(IDbTransaction transaction, CancellationToken cancellationToken = default)
        { await inner.WritePendingAsync(transaction, cancellationToken); throw new IOException("SENTETIK failure after actual audit append"); }
        public void DiscardPending() => inner.DiscardPending();
    }
}
