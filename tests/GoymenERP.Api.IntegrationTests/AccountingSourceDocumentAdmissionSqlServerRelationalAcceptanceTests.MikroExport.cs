using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-17 / K1 over SQL Server: an existing source (sales invoice admission) becomes a voucher, its approval posts the
/// journal, the Mikro export prepares it Ready, a batch moves it InFile with the canonical document and the Mikro voucher
/// number write-back moves it InMikro; one number belongs to one journal of the company; the Down guard refuses while
/// export data exists. The Cari code source and the authority are SENTETIK in-process doubles; everything else is the
/// real store, interceptor, check constraints and filtered unique index.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly Guid SecondInvoice = Guid.Parse("e0420000-0000-4000-8000-000000000017");
    private static readonly Guid SecondSourceDocument = Guid.Parse("e0420000-0000-4000-8000-000000000018");

    [SqlServerFact]
    public async Task An_approved_invoice_voucher_goes_ready_in_file_and_in_mikro_in_one_save_per_step()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var journal = await PostedInvoiceAsync(run, Request(CompanyA) with { OfficialInvoiceNo = "SENTETIK-INV-IP17" });

        await using var export = new MikroExportScope(run);
        Assert.Equal(AccountingApiStatus.Ok, (await export.Service.SetOwnerAsync(new(AccountingMikroExportSourceKindsV1.SalesInvoice,
            "Erp", new(2026, 11, 1), "0", "SENTETIK satış faturası ERP'den gider"), Key("ip17-owner"))).Status);
        var prepared = await export.Service.PrepareAsync(null, Key("ip17-prepare"));
        Assert.Equal((1, 1), (prepared.Resource!.Created, prepared.Resource.Ready));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT Status FROM accounting.MikroExportRows WHERE CompanyId=@c AND JournalId=@j", ("@c", CompanyA), ("@j", journal)));

        var batchId = Guid.NewGuid();
        var batch = await export.Service.CreateBatchAsync(new(batchId, [new(journal, "1")]), Key("ip17-batch"));
        Assert.Equal(AccountingApiStatus.Created, batch.Status);
        var entry = Assert.Single(batch.Resource!.Document.Entries);
        Assert.Equal("SENTETIK-INV-IP17", entry.SourceDocumentNo);
        Assert.Equal(["120.01", "600.01", "600.01", "391.01"], entry.Lines.Select(x => x.AccountCode));
        Assert.Equal("SENTETIK-C-IP17", entry.Lines.Single(x => x.AccountCode == "120.01").CounterpartyMikroCode);
        Assert.Equal(batch.Resource.CanonicalSha256, await run.ScalarAsync<string>(
            "SELECT CanonicalSha256 FROM accounting.MikroExportBatches WHERE CompanyId=@c AND Id=@b", ("@c", CompanyA), ("@b", batchId)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT Status FROM accounting.MikroExportRows WHERE CompanyId=@c AND JournalId=@j", ("@c", CompanyA), ("@j", journal)));

        var recorded = await export.Service.RecordNumbersAsync(new([new(journal, "2", "SENTETIK-MAH-17")]), Key("ip17-number"));
        Assert.Equal("InMikro", Assert.Single(recorded.Resource!.Items).Status);
        Assert.Equal("SENTETIK-MAH-17", await run.ScalarAsync<string>(
            "SELECT MikroVoucherNo FROM accounting.MikroExportRows WHERE CompanyId=@c AND JournalId=@j", ("@c", CompanyA), ("@j", journal)));
        // One row audit per step (prepare, in-file, in-mikro), the batch and the owner; one command record per command.
        Assert.Equal(3, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId=@c AND EntityType=N'Accounting.MikroExportRow'", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId=@c AND EntityType=N'Accounting.MikroExportBatch'", ("@c", CompanyA)));
        Assert.Equal(4, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId=@c AND CommandName LIKE N'accounting.mikro-export.%'", ("@c", CompanyA)));
        // The original journal is untouched by the export.
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task The_same_mikro_number_is_refused_for_a_second_journal_by_the_service_and_by_the_unique_index()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var first = await PostedInvoiceAsync(run, Request(CompanyA));
        var second = await PostedInvoiceAsync(run, Request(CompanyA) with
        {
            IdempotencyKey = AccountingSourceDocumentKindsV1.SalesInvoiceKey(SecondInvoice, 1), InvoiceId = SecondInvoice,
            SourceDocumentId = SecondSourceDocument,
        });
        await using var export = new MikroExportScope(run);
        await export.Service.SetOwnerAsync(new(AccountingMikroExportSourceKindsV1.SalesInvoice, "Erp", new(2026, 11, 1), "0",
            "SENTETIK sahip"), Key("ip17-owner"));
        await export.Service.PrepareAsync(null, Key("ip17-prepare"));
        await export.Service.CreateBatchAsync(new(Guid.NewGuid(), [new(first, "1"), new(second, "1")]), Key("ip17-batch"));
        Assert.Equal(AccountingApiStatus.Ok,
            (await export.Service.RecordNumbersAsync(new([new(first, "2", "SENTETIK-MAH-1")]), Key("ip17-first"))).Status);

        var taken = await export.Service.RecordNumbersAsync(new([new(second, "2", "SENTETIK-MAH-1")]), Key("ip17-second"));
        Assert.Equal((AccountingApiStatus.Conflict, AccountingMikroExportCodesV1.NumberTaken), (taken.Status, taken.Code));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT Status FROM accounting.MikroExportRows WHERE CompanyId=@c AND JournalId=@j", ("@c", CompanyA), ("@j", second)));

        // The database holds it even when the service is bypassed.
        var error = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            $"UPDATE accounting.MikroExportRows SET Status = 3, MikroVoucherNo = N'SENTETIK-MAH-1', Version = Version + 1 "
            + $"WHERE CompanyId = '{CompanyA:D}' AND JournalId = '{second:D}'"));
        Assert.Contains(error.Number, new[] { 2601, 2627 });
        var state = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            $"UPDATE accounting.MikroExportRows SET Status = 3 WHERE CompanyId = '{CompanyA:D}' AND JournalId = '{second:D}'"));
        Assert.Equal(547, state.Number);
    }

    [SqlServerFact]
    public async Task Two_concurrent_number_write_backs_of_one_mikro_number_to_two_journals_leave_one_holder()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var first = await PostedInvoiceAsync(run, Request(CompanyA));
        var second = await PostedInvoiceAsync(run, Request(CompanyA) with
        {
            IdempotencyKey = AccountingSourceDocumentKindsV1.SalesInvoiceKey(SecondInvoice, 1), InvoiceId = SecondInvoice,
            SourceDocumentId = SecondSourceDocument,
        });
        await using (var export = new MikroExportScope(run))
        {
            await export.Service.SetOwnerAsync(new(AccountingMikroExportSourceKindsV1.SalesInvoice, "Erp", new(2026, 11, 1), "0",
                "SENTETIK sahip"), Key("ip17-owner"));
            var prepared = await export.Service.PrepareAsync(null, Key("ip17-prepare"));
            Assert.Equal((2, 2, false, null), (prepared.Resource!.Created, prepared.Resource.Ready, prepared.Resource.HasMore,
                prepared.Resource.NextAfterJournalId));

            // The keyset cursor compares in SQL Server's uniqueidentifier order: after the larger id nothing is left.
            var larger = await run.ScalarAsync<Guid>(
                "SELECT MAX(JournalId) FROM accounting.MikroExportRows WHERE CompanyId=@c", ("@c", CompanyA));
            var after = await export.Service.PrepareAsync(larger, Key("ip17-after"));
            Assert.Equal((AccountingApiStatus.Ok, 0, false), (after.Status, after.Resource!.Reevaluated, after.Resource.HasMore));
            await export.Service.CreateBatchAsync(new(Guid.NewGuid(), [new(first, "1"), new(second, "1")]), Key("ip17-batch"));
        }

        await using var left = new MikroExportScope(run);
        await using var right = new MikroExportScope(run);
        var answers = await Task.WhenAll(
            Task.Run(() => left.Service.RecordNumbersAsync(new([new(first, "2", "SENTETIK-MAH-RACE")]), Key("ip17-left"))),
            Task.Run(() => right.Service.RecordNumbersAsync(new([new(second, "2", "SENTETIK-MAH-RACE")]), Key("ip17-right"))));

        // One wins; the other is refused as a taken number (it read after the commit) or a concurrent change (the
        // serializable read or the filtered unique index lost the race). Never two holders.
        Assert.Single(answers, x => x.Status == AccountingApiStatus.Ok);
        var loser = Assert.Single(answers, x => x.Status != AccountingApiStatus.Ok);
        Assert.Equal(AccountingApiStatus.Conflict, loser.Status);
        Assert.Contains(loser.Code, new[] { AccountingMikroExportCodesV1.NumberTaken, AccountingStoreCodes.ConcurrentChange });
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.MikroExportRows WHERE CompanyId=@c AND MikroVoucherNo=N'SENTETIK-MAH-RACE'", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.MikroExportRows WHERE CompanyId=@c AND Status=3", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId=@c AND EventType=N'accounting.mikro-export.row.in-mikro.v1'",
            ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task The_mikro_export_migrations_Down_passes_while_empty_and_refuses_while_an_export_row_exists()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var guard = Assert.IsType<SqlOperation>(new AddMikroExport().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var journal = await PostedInvoiceAsync(run, Request(CompanyA));
        await using (var export = new MikroExportScope(run))
        {
            Assert.Equal(AccountingApiStatus.Ok, (await export.Service.PrepareAsync(null, Key("ip17-prepare"))).Status);
        }

        var error = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52672, error.Number);
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OwnerUndefined, await run.ScalarAsync<string>(
            "SELECT QueueReason FROM accounting.MikroExportRows WHERE CompanyId=@c AND JournalId=@j", ("@c", CompanyA), ("@j", journal)));
    }

    private static async Task<Guid> PostedInvoiceAsync(Run run, AccountingSourceDocumentAdmissionRequestV1 request)
    {
        var admitted = await run.AdmitAsync(CompanyA, request);
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, admitted.Outcome);
        var posted = await ApproveVoucher(run, admitted.VoucherDraftId!.Value, _ => Task.CompletedTask);
        return posted.JournalId!.Value;
    }

    private sealed class MikroExportScope : IAsyncDisposable
    {
        private readonly IServiceScope scope;
        private readonly AccountingDbContext db;

        public MikroExportScope(Run run, IAccountingMikroSourcePartyReaderV1? sources = null, Func<Guid, string?>? salesCode = null)
            : this(run, (_, _, _) => sources, salesCode, null)
        {
        }

        /// <summary>
        /// İP-17 K1b: the real Finance source Cari reader over the host's real manual receipt service. Only the kind catalog
        /// is a SENTETIK double (it names every source a recorded manual receipt; the approved package is not seeded here).
        /// </summary>
        public static MikroExportScope WithRealFinanceReader(Run run) => new(run, (services, company, correlation) =>
            new GoymenERP.Modules.Accounting.Infrastructure.FinanceMikroSourcePartyReaderV1(new ReceiptKinds(),
                services.GetRequiredService<GoymenERP.Modules.Finance.Contracts.IManualReceiptService>(), company, new User(), correlation),
            null, null);

        /// <summary>
        /// İP-17 K1c (Sinan karar 2): the real Finance source Cari reader with a SENTETIK kind catalog the test changes (it stands
        /// for the active approved package naming, or not naming, the source kind).
        /// </summary>
        public static MikroExportScope WithKinds(Run run, Func<Guid, string?> kind) => new(run, (services, company, correlation) =>
            new GoymenERP.Modules.Accounting.Infrastructure.FinanceMikroSourcePartyReaderV1(new FuncKinds(kind),
                services.GetRequiredService<GoymenERP.Modules.Finance.Contracts.IManualReceiptService>(), company, new User(), correlation),
            null, new FuncKinds(kind));

        // İP-17 K1d: the store's kind catalog is the host's real one (the active package), or the test's when it stands for it.
        private MikroExportScope(Run run,
            Func<IServiceProvider, ICompanyContext, ICorrelationContext, IAccountingMikroSourcePartyReaderV1?> sourceReader,
            Func<Guid, string?>? salesCode, IApprovedNormalJournalSourceKindCatalogV1? kinds)
        {
            scope = run.Factory.Services.CreateScope();
            var services = scope.ServiceProvider;
            var company = services.GetRequiredService<ICompanyContext>();
            company.Set(CompanyA);
            var collector = services.GetRequiredService<AuditEventCollector>();
            db = new AccountingDbContext(new DbContextOptionsBuilder<AccountingDbContext>()
                .UseSqlServer(run.Factory.DatabaseConnectionString)
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, company)).Options, company);
            var correlation = new CorrelationContext();
            correlation.Set("SENTETIK-ip17-" + Guid.NewGuid().ToString("N"), null, SourceChannels.Web, null, null);
            var store = new AccountingMikroExportStoreV1(db, company, services.GetRequiredService<IActiveAccountPlanReaderV1>(),
                new PartyCodes(salesCode), collector, TimeProvider.System, sourceReader(services, company, correlation),
                kinds ?? services.GetRequiredService<IApprovedNormalJournalSourceKindCatalogV1>());
            Service = new AccountingMikroExportServiceV1(store, new Authority(), company, new User(), correlation);
        }

        public AccountingMikroExportServiceV1 Service { get; }

        public async ValueTask DisposeAsync()
        {
            await db.DisposeAsync();
            scope.Dispose();
        }

        private sealed class FuncKinds(Func<Guid, string?> kind) : IApprovedNormalJournalSourceKindCatalogV1
        {
            public Task<string?> ResolveKindAsync(Guid companyId, Guid sourceId, CancellationToken cancellationToken = default) =>
                Task.FromResult(kind(sourceId));
        }

        private sealed class ReceiptKinds : IApprovedNormalJournalSourceKindCatalogV1
        {
            public Task<string?> ResolveKindAsync(Guid companyId, Guid sourceId, CancellationToken cancellationToken = default) =>
                Task.FromResult<string?>(NormalJournalSourceKindsV1.RecordedManualReceipt);
        }

        private sealed class PartyCodes(Func<Guid, string?>? salesCode) : IAccountingMikroPartyCodeSourceV1
        {
            public Task<AccountingMikroPartyCodeAnswerV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> partyIds,
                CancellationToken cancellationToken = default) => Task.FromResult(new AccountingMikroPartyCodeAnswerV1(
                AccountingMikroPartyCodeOutcomeV1.Found, [.. partyIds.Select(id => new AccountingMikroPartyCodeV1(id,
                    salesCode is null ? "SENTETIK-C-IP17" : salesCode(id), null))]));
        }

        private sealed class Authority : IErpAuthorityRevalidationService
        {
            public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
                CancellationToken cancellationToken = default)
            {
                // İP-17 K1c: the details also measure the Cari and account plan read names (granted to the SENTETIK actor).
                Assert.Contains(permission, AccountingMikroExportPermissionNamesV1.All
                    .Concat([GoymenERP.BuildingBlocks.Security.ErpPermissions.CounterpartyPartiesRead, AccountPlanPermissionNamesV1.Read]));
                Assert.Equal(CompanyA, companyId);
                return Task.FromResult(new PermissionScope(true, true, new HashSet<string>(["SENTETIK-MUH"]), new HashSet<Guid>(),
                    new HashSet<Guid>(), new HashSet<Guid>()));
            }
        }

        private sealed class User : ICurrentUser
        {
            public bool IsAuthenticated => true;
            public string UserId => "e0420000-0000-4000-8000-0000000000e7";
            public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { CompanyA };
            public bool CanAccessCompany(Guid companyId) => companyId == CompanyA;
        }
    }
}
