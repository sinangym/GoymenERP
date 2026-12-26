using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    // Existing Run owns the real SQL lifecycle. Settings list commands/readers and Finance persistence/Audit are native;
    // permission answers, money-profile, numbering and balance ports remain explicitly controlled, not a granted HTTP journey.
    [SqlServerFact]
    public async Task Settings_expense_catalog_drives_native_expense_selection_latest_activation_and_historical_replay_without_seeding()
    {
        await using var run = await Run.StartAsync(); var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK catalog bank");
        await using var settings = new ExpenseSettingsScope(run, CompanyA);
        await using (var empty = new ExpenseCatalogScope(run, CompanyA, Preparer))
        {
            var catalog = await empty.Payments.ExpenseItemsAuthorizedAsync(empty.Context, default);
            Assert.Equal(ReadOutcome.Found, catalog.Outcome); Assert.Empty(catalog.Resource!.Items);
            var refused = await empty.Payments.DraftSaveAsync(empty.Context, Key("catalog-no-seed"), Draft(bank), default);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome); Assert.Contains(refused.Issues, x => x.Code == "expense_item_unknown"); empty.AssertClean();
        }
        var id = await settings.Create("NAKLIYE_1.A", "SENTETIK taşıma", "expense-create");
        await settings.Create("SERVICE_ONLY", "SENTETIK yalnız hizmet", "service-create", SettingsReferenceListKindV1.ServiceType);
        var draftRequest = Draft(bank) with { Preparation = Draft(bank).Preparation with { ExpenseItemId = id } };
        ExpensePaymentCommandResult draft;
        await using (var maker = new ExpenseCatalogScope(run, CompanyA, Preparer))
        {
            var selected = Assert.Single((await maker.Payments.ExpenseItemsAuthorizedAsync(maker.Context, default)).Resource!.Items);
            Assert.Equal((id, "NAKLIYE_1.A", "SENTETIK taşıma"), (selected.Id, selected.Code, selected.DisplayName));
            draft = await maker.Payments.DraftSaveAsync(maker.Context, Key("catalog-draft"), draftRequest, default);
            Assert.Equal(CommandOutcome.Succeeded, draft.Outcome); Assert.Equal(id, draft.Resource!.Preparation.ExpenseItemId); maker.AssertClean();
        }
        ExpensePaymentCommandResult approved;
        await using (var checker = new ExpenseCatalogScope(run, CompanyA, Approver))
        {
            approved = await checker.Payments.ApproveAsync(checker.Context, Key("catalog-approve"), new(draft.Resource!.Id, "1"), default);
            Assert.Equal(CommandOutcome.Succeeded, approved.Outcome); Assert.Equal(0, checker.Reader.Calls); checker.AssertClean();
        }
        await settings.Version(id, "1", "SENTETIK pasif ad", false, "deactivate");
        var recordRequest = new RecordExpensePaymentRequest(approved.Resource!.Id, approved.Resource.Version, true);
        await using (var recorder = new ExpenseCatalogScope(run, CompanyA, Recorder))
        {
            Assert.Empty((await recorder.Payments.ExpenseItemsAuthorizedAsync(recorder.Context, default)).Resource!.Items);
            var denied = await recorder.Payments.RecordAsync(recorder.Context, Key("catalog-record"), recordRequest, default);
            Assert.Equal(CommandOutcome.ValidationFailed, denied.Outcome); Assert.Contains(denied.Issues, x => x.Code == "expense_item_unknown"); recorder.AssertClean();
        }
        await settings.Version(id, "2", "SENTETIK güncel ad", true, "reactivate");
        ExpensePaymentCommandResult recorded;
        await using (var recorder = new ExpenseCatalogScope(run, CompanyA, Recorder))
        {
            Assert.Equal("SENTETIK güncel ad", Assert.Single((await recorder.Payments.ExpenseItemsAuthorizedAsync(recorder.Context, default)).Resource!.Items).DisplayName);
            recorded = await recorder.Payments.RecordAsync(recorder.Context, Key("catalog-record"), recordRequest, default);
            Assert.Equal(CommandOutcome.Succeeded, recorded.Outcome); Assert.False(recorded.IsReplay); recorder.AssertClean();
        }
        await settings.Version(id, "3", "SENTETIK tekrar pasif", false, "deactivate-again");
        await using (var restarted = new ExpenseCatalogScope(run, CompanyA, Recorder))
        {
            var historical = await restarted.Payments.DetailAuthorizedAsync(restarted.Context, recordRequest.PaymentId, default);
            Assert.Equal(ReadOutcome.Found, historical.Outcome); Assert.Equal(id, historical.Resource!.Preparation.ExpenseItemId);
            var replay = await restarted.Payments.RecordAsync(restarted.Context, Key("catalog-record"), recordRequest, default);
            Assert.True(replay.IsReplay); Assert.Equal(recorded.OriginalCorrelationId, replay.OriginalCorrelationId);
            Assert.Equal(JsonSerializer.Serialize(recorded.Resource, FinanceJson.CreateOptions()), JsonSerializer.Serialize(replay.Resource, FinanceJson.CreateOptions()));
            Assert.Equal(0, restarted.Reader.Calls); restarted.AssertClean();
        }
        await using (var foreign = new ExpenseCatalogScope(run, CompanyB, Preparer))
        { var catalog = await foreign.Payments.ExpenseItemsAuthorizedAsync(foreign.Context, default); Assert.Equal(ReadOutcome.Found, catalog.Outcome); Assert.Empty(catalog.Resource!.Items); foreign.AssertClean(); }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePayments"));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentCommands"));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType=N'Finance.ExpensePayment'"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
    }

    [SqlServerFact]
    public async Task Settings_latest_deactivation_between_draft_owner_reads_refuses_before_any_Finance_row_command_or_audit_is_staged()
    {
        await using var run = await Run.StartAsync(); var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK catalog late bank");
        await using var settings = new ExpenseSettingsScope(run, CompanyA); var id = await settings.Create("LATE_TYPE", "SENTETIK mevcut", "late-create");
        await using var maker = new ExpenseCatalogScope(run, CompanyA, Preparer);
        maker.Reader.AfterList = async call => { if (call == 1) await settings.Version(id, "1", "SENTETIK pasif", false, "late-deactivate"); };
        var request = Draft(bank) with { Preparation = Draft(bank).Preparation with { ExpenseItemId = id } };
        var answer = await maker.Payments.DraftSaveAsync(maker.Context, Key("catalog-late-draft"), request, default);
        Assert.Equal(CommandOutcome.ValidationFailed, answer.Outcome); Assert.Contains(answer.Issues, x => x.Code == "expense_item_unknown");
        Assert.Equal(2, maker.Reader.Calls); maker.AssertClean();
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePayments"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentCommands"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType=N'Finance.ExpensePayment'"));
    }

    [SqlServerFact]
    public async Task Expense_Record_late_catalog_authority_cancellation_or_provider_refusal_rolls_back_and_retains_same_key_once()
    {
        foreach (var fault in new[] { "authority", "cancellation", "provider-null" })
        {
            await using var run = await Run.StartAsync(); var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK catalog rollback bank");
            await using var settings = new ExpenseSettingsScope(run, CompanyA); var id = await settings.Create("RECORD_TYPE", "SENTETIK ödeme", "record-type");
            ExpensePaymentView draft;
            await using (var maker = new ExpenseCatalogScope(run, CompanyA, Preparer))
            {
                var request = Draft(bank) with { Preparation = Draft(bank).Preparation with { ExpenseItemId = id } };
                var result = await maker.Payments.DraftSaveAsync(maker.Context, Key("rollback-draft"), request, default);
                Assert.Equal(CommandOutcome.Succeeded, result.Outcome); draft = result.Resource!;
            }
            await using (var checker = new ExpenseCatalogScope(run, CompanyA, Approver))
                Assert.Equal(CommandOutcome.Succeeded, (await checker.Payments.ApproveAsync(checker.Context, Key("rollback-approve"), new(draft.Id, "1"), default)).Outcome);
            await using var recorder = new ExpenseCatalogScope(run, CompanyA, Recorder); using var token = new CancellationTokenSource();
            recorder.Reader.AfterList = call =>
            {
                if (fault == "authority") recorder.Permission.Allowed = false;
                if (fault == "cancellation") token.Cancel();
                return Task.CompletedTask;
            };
            recorder.Reader.NullOnCall = fault == "provider-null" ? 2 : null;
            var record = new RecordExpensePaymentRequest(draft.Id, "2", true);
            if (fault == "cancellation") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => recorder.Payments.RecordAsync(recorder.Context, Key("rollback-record"), record, token.Token));
            else Assert.Equal(fault == "authority" ? CommandOutcome.Denied : CommandOutcome.Unavailable,
                (await recorder.Payments.RecordAsync(recorder.Context, Key("rollback-record"), record, default)).Outcome);
            Assert.Equal(fault == "provider-null" ? 2 : 1, recorder.Reader.Calls); recorder.AssertClean();
            Assert.Equal(2L, await run.ScalarAsync<long>("SELECT Version FROM finance.ExpensePayments WHERE Id=@id", ("@id", draft.Id)));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentCommands WHERE CommandName=N'finance.expense-payment.record'"));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'finance.expense-payment.recorded.v1'"));
            recorder.Reader.AfterList = null; recorder.Reader.NullOnCall = null; recorder.Permission.Allowed = true;
            var success = await recorder.Payments.RecordAsync(recorder.Context, Key("rollback-record"), record, default);
            Assert.Equal(CommandOutcome.Succeeded, success.Outcome); Assert.False(success.IsReplay);
            Assert.True((await recorder.Payments.RecordAsync(recorder.Context, Key("rollback-record"), record, default)).IsReplay); recorder.AssertClean();
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentCommands WHERE CommandName=N'finance.expense-payment.record'"));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'finance.expense-payment.recorded.v1'"));
        }
    }

    private sealed class ExpenseSettingsScope : IAsyncDisposable
    {
        private readonly SettingsDbContext db; private readonly ISettingsReferenceListAdministrationV1 admin; private readonly Run run; private readonly Guid company;
        public ExpenseSettingsScope(Run run, Guid company)
        {
            this.run = run; this.company = company; var context = new CompanyContext(); context.Set(company); var user = new FixedCurrentUser("SENTETIK-catalog-editor", company);
            var audit = new AuditEventCollector(); var authority = new ExpenseCatalogSettingsAuthority();
            db = new(new DbContextOptionsBuilder<SettingsDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SettingsDbContext.Schema)).AddInterceptors(new AuditSaveChangesInterceptor(audit, context)).Options, context);
            admin = new SettingsReferenceListAdministration(db, context, user, authority, authority, audit, TimeProvider.System, NullLogger<SettingsReferenceListAdministration>.Instance);
        }
        public async Task<Guid> Create(string code, string name, string key, SettingsReferenceListKindV1 kind = SettingsReferenceListKindV1.ExpenseType)
        {
            Assert.Equal(204, (await admin.CreateAsync(kind, new(code, name, "SENTETIK oluşturma"), Metadata(key))).Answer.StatusCode);
            return Assert.Single((await admin.GetAsync(kind)).Entries, x => x.Code == code).Id;
        }
        public async Task Version(Guid id, string expected, string name, bool active, string key) =>
            Assert.Equal(204, (await admin.RecordAsync(SettingsReferenceListKindV1.ExpenseType, id, new(expected, name, active, "SENTETIK sürüm"), Metadata(key))).Answer.StatusCode);
        private SettingsCommandMetadataV1 Metadata(string key) => new(company, "SENTETIK-catalog-editor", run.Correlation, null, "Web", null, null, key);
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }
    private sealed class ExpenseCatalogSettingsAuthority : IErpAuthorizationService, IErpAuthorityRevalidationService
    {
        private static PermissionScope Scope(string permission)
        { Assert.Equal(SettingsReferenceListPermissionManifestV1.PurchasingListsManage, permission); return new(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()); }
        public Task<PermissionScope> GetPermissionScopeAsync(string p, Guid c, CancellationToken t = default) => Task.FromResult(Scope(p));
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string p, Guid c, CancellationToken t = default) => Task.FromResult(Scope(p));
        public Task<bool> HasPermissionAsync(string p, Guid c, CancellationToken t = default) => throw new NotSupportedException();
        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid c, IReadOnlyCollection<string> p, CancellationToken t = default) => throw new NotSupportedException();
    }
    private sealed class ExpenseCatalogScope : IAsyncDisposable
    {
        private readonly IServiceScope auditScope; private readonly SettingsDbContext settings;
        public FinanceDbContext Db { get; } public IAuditTransactionWriterV1 Writer { get; } public CatalogSqlReader Reader { get; }
        public CatalogSqlPermission Permission { get; } = new(); public IExpensePaymentService Payments { get; } public FinanceContext Context { get; }
        public ExpenseCatalogScope(Run run, Guid companyId, string actor)
        {
            var company = new CompanyContext(); company.Set(companyId); var user = new FixedCurrentUser(actor, companyId);
            auditScope = run.Factory.Services.CreateScope(); auditScope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(companyId);
            var audit = auditScope.ServiceProvider.GetRequiredService<AuditEventCollector>(); Writer = auditScope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
            Db = new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema)).AddInterceptors(new AuditSaveChangesInterceptor(audit, company), LegacyExpensePaymentDraftsInterceptor.Instance).Options, company);
            settings = new(new DbContextOptionsBuilder<SettingsDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SettingsDbContext.Schema)).Options, company);
            Reader = new(new SettingsReferenceListReaderV1(settings, company, user));
            Payments = new ExpensePaymentService(Db, company, user, Permission, new SettingsFinanceExpenseItemCatalog(company, user, Reader),
                new SyntheticBalance(TreasuryBalanceOutcome.Sufficient), new SyntheticSettings(companyId), new SyntheticOpenPeriod(), audit,
                new(FinanceMoneyOperations.ExpensePaymentV1), new(new(FinancePermissionNames.ExpensePaymentDraftSave, ["SENTETIK"], "Web"),
                    new(FinancePermissionNames.ExpensePaymentApprove, ["SENTETIK"], "Web"), new(FinancePermissionNames.ExpensePaymentRecord, ["SENTETIK"], "Web")),
                TimeProvider.System, Writer, new SyntheticFinanceRecordNumbers(), new SyntheticFinanceBankEvidence(), payeeParties: SyntheticExpensePayees.Instance, payeeEmployees: SyntheticExpensePayees.Instance).WithApprovalSafety();
            Context = new(companyId, actor, run.Correlation, null);
        }
        public void AssertClean() { Assert.False(Db.ChangeTracker.HasChanges()); Assert.False(Writer.HasPendingDrafts); Assert.Null(Db.Database.CurrentTransaction); }
        public async ValueTask DisposeAsync() { try { await Db.DisposeAsync(); await settings.DisposeAsync(); } finally { auditScope.Dispose(); } }
    }
    private sealed class CatalogSqlPermission : IFinancePermissionPort
    { public bool Allowed = true; public Task<PermissionDecision> CheckAsync(FinanceContext c, FinanceAction a, Guid? id, CancellationToken t) => Task.FromResult(Allowed ? PermissionDecision.Allowed : PermissionDecision.Denied); }
    private sealed class CatalogSqlReader(ISettingsReferenceListReaderV1 owner) : ISettingsReferenceListReaderV1
    {
        public int Calls; public int? NullOnCall; public Func<int, Task>? AfterList;
        public async Task<SettingsReferenceListV1> ListAsync(Guid c, SettingsReferenceListKindV1 kind, CancellationToken t = default)
        { Calls++; var answer = await owner.ListAsync(c, kind, t); if (AfterList is not null) await AfterList(Calls); return Calls == NullOnCall ? null! : answer; }
        public Task<SettingsReferenceListLookupV1> GetAsync(Guid c, SettingsReferenceListKindV1 kind, Guid id, CancellationToken t = default) => owner.GetAsync(c, kind, id, t);
    }
}
