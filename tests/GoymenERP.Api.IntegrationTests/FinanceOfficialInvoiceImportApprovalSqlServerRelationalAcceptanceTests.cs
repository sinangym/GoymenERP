using System.Text;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore.Diagnostics;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Real SQL Server persistence evidence for the approved v1 application CSV carrier. Every row and
/// permission in this class is SENTETIK test data; this is not a real invoice file, mapping, grant or UAT.
/// </summary>
public sealed partial class FinanceOfficialInvoiceImportApprovalSqlServerRelationalAcceptanceTests
{
    private static readonly Guid Company = TestCompanyIds.CompanyA;
    private static readonly Guid Batch = Guid.Parse("81000000-0000-0000-0000-000000000001");

    [SqlServerFact]
    public async Task A_different_authorized_checker_persists_batch_approval_commands_and_audits_atomically()
    {
        await using var run = await Run.StartAsync();
        await using (var maker = run.Service(Company, "SENTETIK-maker", new AllowAuthority()))
        {
            var upload = await maker.Service.UploadAsync(maker.Context, new CommandMetadata("upload-key"), Request(), default);
            Assert.Equal(CommandOutcome.Succeeded, upload.Outcome);
            Assert.Equal(FinanceOfficialInvoiceImportApprovalStatusV1.Pending, upload.Resource!.Status);

            var selfApproval = await maker.Service.ApproveAsync(maker.Context, new CommandMetadata("self-approve-key"),
                new FinanceOfficialInvoiceImportApproveRequestV1(Batch, "1"), default);
            Assert.Equal(CommandOutcome.ValidationFailed, selfApproval.Outcome);
            Assert.Contains(selfApproval.Issues,
                issue => issue.Field == "approver" && issue.Code == "approver_must_differ_from_uploader");
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OfficialInvoiceImportApprovals"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OfficialInvoiceImportCommands"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = N'Finance.OfficialInvoiceImportBatch'"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OfficialInvoiceImportWorkDeliveries"));

        await using (var checker = run.Service(Company, "SENTETIK-checker", new AllowAuthority()))
        {
            var approval = await checker.Service.ApproveAsync(checker.Context, new CommandMetadata("approve-key"),
                new FinanceOfficialInvoiceImportApproveRequestV1(Batch, "1"), default);
            Assert.Equal(CommandOutcome.Succeeded, approval.Outcome);
            Assert.Equal("SENTETIK-checker", approval.Resource!.ApprovedBy);
            var source = await checker.Service.GetApprovedAsync(checker.Context,
                new FinanceOpenItemSourceReference(Batch, approval.Resource.BatchVersion, approval.Resource.BatchChecksum), default);
            Assert.Equal(ReadOutcome.Found, source.Outcome);
            Assert.Single(source.Resource!.Rows);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OfficialInvoiceImportBatches"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OfficialInvoiceImportApprovals"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OfficialInvoiceImportCommands"));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = N'Finance.OfficialInvoiceImportBatch'"));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OfficialInvoiceImportWorkDeliveries"));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OfficialInvoiceImportCommands WHERE ProducerSchemaVersion = 1"));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OfficialInvoiceImportCommands WHERE ProducerSchemaVersion IS NULL"));
        Assert.Equal("SENTETIK-maker", await run.ScalarAsync<string>(
            "SELECT UploadedBy FROM finance.OfficialInvoiceImportBatches WHERE Id = @id", ("@id", Batch)));
        Assert.Equal("SENTETIK-checker", await run.ScalarAsync<string>(
            "SELECT ApprovedBy FROM finance.OfficialInvoiceImportApprovals WHERE BatchId = @id", ("@id", Batch)));
    }

    [SqlServerFact]
    public async Task Concurrent_uploads_and_approvals_keep_one_winner_and_no_loser_side_effects()
    {
        await using var run = await Run.StartAsync();
        var uploadBarrier = new ImportReadBarrier();
        using (var uploadDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(45)))
        await using (var first = run.Service(Company, "SENTETIK-uploader-a", new BarrierAuthority(3, uploadBarrier)))
        await using (var second = run.Service(Company, "SENTETIK-uploader-b", new BarrierAuthority(3, uploadBarrier)))
        {
            var results = await Task.WhenAll(
                first.Service.UploadAsync(first.Context, new CommandMetadata("upload-a"), Request(), uploadDeadline.Token),
                second.Service.UploadAsync(second.Context, new CommandMetadata("upload-b"), Request(), uploadDeadline.Token));
            Assert.Equal(2, uploadBarrier.Arrivals);
            Assert.Single(results, result => result.Outcome == CommandOutcome.Succeeded);
            Assert.Single(results, result => result.Outcome == CommandOutcome.VersionConflict);
        }

        var approvalBarrier = new ImportReadBarrier();
        using (var approvalDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(45)))
        // Entry, owned transaction fence, core entry, original-key read, then batch/approval read.
        // Both native serializable readers must reach the actual read boundary before either writes.
        await using (var first = run.Service(Company, "SENTETIK-checker-a", new BarrierAuthority(5, approvalBarrier)))
        await using (var second = run.Service(Company, "SENTETIK-checker-b", new BarrierAuthority(5, approvalBarrier)))
        {
            var request = new FinanceOfficialInvoiceImportApproveRequestV1(Batch, "1");
            var results = await Task.WhenAll(
                first.Service.ApproveAsync(first.Context, new CommandMetadata("approve-a"), request, approvalDeadline.Token),
                second.Service.ApproveAsync(second.Context, new CommandMetadata("approve-b"), request, approvalDeadline.Token));
            Assert.Equal(2, approvalBarrier.Arrivals);
            Assert.Single(results, result => result.Outcome == CommandOutcome.Succeeded);
            Assert.Single(results, result => result.Outcome == CommandOutcome.VersionConflict);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OfficialInvoiceImportBatches"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OfficialInvoiceImportApprovals"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OfficialInvoiceImportCommands"));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = N'Finance.OfficialInvoiceImportBatch'"));
    }

    [SqlServerFact]
    public async Task A_database_failure_rolls_back_batch_command_and_audit_together()
    {
        await using var run = await Run.StartAsync();
        var unknownCompany = Guid.NewGuid();
        await using (var scope = run.Service(unknownCompany, "SENTETIK-maker", new AllowAuthority()))
        {
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => scope.Service.UploadAsync(
                scope.Context, new CommandMetadata("upload-key"), Request(unknownCompany), default));
            Assert.Equal(547, Assert.IsType<SqlException>(error.InnerException).Number);
        }

        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OfficialInvoiceImportBatches WHERE CompanyId = @company", ("@company", unknownCompany)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OfficialInvoiceImportCommands WHERE CompanyId = @company", ("@company", unknownCompany)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId = @company AND EntityType = N'Finance.OfficialInvoiceImportBatch'",
            ("@company", unknownCompany)));
    }

    [SqlServerFact]
    public async Task Approval_migration_refuses_nonempty_history_and_stays_applied()
    {
        await using var run = await Run.StartAsync();
        await using (var maker = run.Service(Company, "SENTETIK-maker", new AllowAuthority()))
        {
            Assert.Equal(CommandOutcome.Succeeded,
                (await maker.Service.UploadAsync(maker.Context, new CommandMetadata("rollback-guard"), Request(), default)).Outcome);
        }

        await using var context = run.Context(Company);
        var migrator = context.GetService<IMigrator>();
        var error = await Assert.ThrowsAsync<SqlException>(() =>
            migrator.MigrateAsync("20260927180000_AddCustomerInstruments"));

        Assert.Equal(51051, error.Number);
        Assert.Contains("forward-fix", error.Message, StringComparison.Ordinal);
        Assert.EndsWith("_AddOfficialInvoiceImportWorkDeliveryV1",
            (await context.Database.GetAppliedMigrationsAsync()).Last(), StringComparison.Ordinal);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OfficialInvoiceImportBatches"));
    }

    [SqlServerFact]
    public async Task Approval_migration_rolls_back_and_reapplies_when_history_is_empty()
    {
        await using var run = await Run.StartAsync();
        await using var context = run.Context(Company);
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync("20260927180000_AddCustomerInstruments");
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID(N'finance') AND name LIKE N'OfficialInvoiceImport%'"));

        await context.Database.MigrateAsync();
        Assert.Equal(4, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID(N'finance') AND name LIKE N'OfficialInvoiceImport%'"));
        // The rollback above also ran MOD-15's AddOpenItemDirection, MOD-04's AddOpenItemInvoiceExchange, F2b's
        // AddInvoiceCancellations, F3a's AddPaymentAllocations, API-23's AddPaymentReversals, F-005 D1's
        // AddOfficialSalesInvoices, API-30's AddCashAccounts and AddCashAccountStateChanges, FNS-D39's
        // AddOfficialSalesInvoiceRejectionAndWithdrawal, API-85a's AddPartyCreditLimits, F-019's AddCustomerReturnCredits,
        // FNS-D25's AddExpensePayments, FNS-D45's RequirePartyCreditLimitSecondPerson, FIN-S5's
        // AddOfficialInvoiceIdentityClaims, FNS-D24's AddCashTransfers, FNS-D56's RestorePartyCreditLimitOneStep and
        // API-85b's AddPartyCollaterals Downs on an empty store; the reapply includes every current owner migration.
        var applied = (await context.Database.GetAppliedMigrationsAsync()).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        var expected = context.Database.GetMigrations().OrderBy(id => id, StringComparer.Ordinal).ToArray();
        Assert.Equal(expected, applied);
        Assert.Single(applied, id => id.EndsWith("_AddPartyCollaterals", StringComparison.Ordinal));
    }

    private static FinanceOfficialInvoiceImportPreviewRequestV1 Request(Guid? company = null)
    {
        var suffix = company?.ToString("N") ?? "known";
        var csv = string.Join('\n', FinanceOfficialInvoiceImportTemplateV1.Header,
            $"{Guid.Parse("82000000-0000-0000-0000-000000000002"):D},{Guid.Parse("83000000-0000-0000-0000-000000000003"):D},{Guid.Parse("84000000-0000-0000-0000-000000000004"):D},invoice-{suffix},{Guid.Parse("85000000-0000-0000-0000-000000000005"):D},{Guid.Parse("86000000-0000-0000-0000-000000000006"):D},{Guid.Parse("87000000-0000-0000-0000-000000000007"):D},1250.50,2026-10-31");
        return new FinanceOfficialInvoiceImportPreviewRequestV1(Batch, "official-file-v1", Encoding.UTF8.GetBytes(csv));
    }

    private sealed class Run : IAsyncDisposable
    {
        private readonly string baseConnectionString;
        private Run(string baseConnectionString, SqlServerRelationalApiFactory factory)
        {
            this.baseConnectionString = baseConnectionString;
            Factory = factory;
        }

        public SqlServerRelationalApiFactory Factory { get; }

        public static async Task<Run> StartAsync()
        {
            var baseConnectionString = Environment.GetEnvironmentVariable(
                SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
            var factory = new SqlServerRelationalApiFactory(baseConnectionString);
            var run = new Run(baseConnectionString, factory);
            using var client = factory.CreateClient();
            using var health = await client.GetAsync("/health/live");
            health.EnsureSuccessStatusCode();
            var company = new CompanyContext();
            company.Set(Company);
            await using var context = new FinanceDbContext(Options(factory), company);
            await context.Database.MigrateAsync();
            return run;
        }

        public FinanceDbContext Context(Guid company)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            return new FinanceDbContext(Options(Factory), companyContext);
        }

        public Scope Service(Guid company, string actor, IFinanceOfficialInvoiceImportApprovalAuthorityV1 authority,
            IInterceptor? probe = null, bool withAuditInterceptor = true, IInterceptor? extra = null)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            var currentUser = new User(actor, company);
            var owner = Factory.Services.CreateScope();
            owner.ServiceProvider.GetRequiredService<ICompanyContext>().Set(company);
            var collector = owner.ServiceProvider.GetRequiredService<AuditEventCollector>();
            var writer = owner.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
            var options = new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema));
            if (withAuditInterceptor) options.AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext));
            if (probe is not null) options.AddInterceptors(probe);
            if (extra is not null) options.AddInterceptors(extra);
            var db = new FinanceDbContext(options.Options, companyContext);
            var service = new FinanceOfficialInvoiceImportApprovalServiceV1(db, companyContext, currentUser,
                new FinanceOfficialInvoiceImportParserV1(), authority, new ReadAuthority(), collector,
                new FinanceOfficialInvoiceImportAuditEnvelopesV1(
                    new FinanceAuditEnvelope(FinanceOfficialInvoiceImportPermissionNamesV1.Upload,
                        ["SENTETIK-FINANCE"], "Integration"),
                    new FinanceAuditEnvelope(FinanceOfficialInvoiceImportPermissionNamesV1.Approve,
                        ["SENTETIK-FINANCE"], "Integration")),
                TimeProvider.System, writer);
            return new Scope(db, service, new FinanceContext(company, actor, $"fin-import-{Guid.NewGuid():N}", null), owner, writer, collector);
        }

        public async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
            return (T)(await command.ExecuteScalarAsync())!;
        }

        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
            SqlConnection.ClearAllPools();
            await using var connection = new SqlConnection(baseConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                IF DB_ID(N'{Factory.DatabaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{Factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{Factory.DatabaseName}];
                END;
                """;
            await command.ExecuteNonQueryAsync();
        }

        private static DbContextOptions<FinanceDbContext> Options(SqlServerRelationalApiFactory factory) =>
            new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema)).Options;
    }

    private sealed class Scope(FinanceDbContext db, FinanceOfficialInvoiceImportApprovalServiceV1 service, FinanceContext context,
        IServiceScope owner, IAuditTransactionWriterV1 writer, AuditEventCollector collector)
        : IAsyncDisposable
    {
        public FinanceOfficialInvoiceImportApprovalServiceV1 Service => service;
        public FinanceContext Context => context;
        public FinanceDbContext Database => db;
        public IAuditTransactionWriterV1 Writer => writer;
        public AuditEventCollector Collector => collector;
        public async ValueTask DisposeAsync() { try { await db.DisposeAsync(); } finally { owner.Dispose(); } }
    }

    private sealed class User(string actor, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }

    private sealed class AllowAuthority : IFinanceOfficialInvoiceImportApprovalAuthorityV1
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context,
            FinanceOfficialInvoiceImportAuthorityActionV1 action, Guid batchId, CancellationToken cancellationToken) =>
            Task.FromResult(PermissionDecision.Allowed);
    }

    private sealed class ImportReadBarrier
    {
        private readonly TaskCompletionSource<bool> bothRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int arrivals;
        public int Arrivals => Volatile.Read(ref arrivals);

        public async Task MeetAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref arrivals) == 2) bothRead.TrySetResult(true);
            // A peer that fails before reaching this read must fail the test, not strand its sibling forever.
            // This is an awaited asynchronous rendezvous: neither command is abandoned on timeout/cancellation.
            await bothRead.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }
    }

    private sealed class BarrierAuthority(int waitOnCall, ImportReadBarrier barrier) : IFinanceOfficialInvoiceImportApprovalAuthorityV1
    {
        private int calls;
        public async Task<PermissionDecision> CheckAsync(FinanceContext context,
            FinanceOfficialInvoiceImportAuthorityActionV1 action, Guid batchId, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref calls) == waitOnCall) await barrier.MeetAsync(cancellationToken);
            return PermissionDecision.Allowed;
        }
    }

    private sealed class ReadAuthority : IFinanceOpenItemSourceAuthority
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, Guid batchId, CancellationToken cancellationToken) =>
            Task.FromResult(PermissionDecision.Allowed);
    }
}
