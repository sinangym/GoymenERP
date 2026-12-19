using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M1 against a REAL SQL Server and the real host: a sales invoice is posted by the real source-voucher path
/// (admission → approval by another person → journal) and admitted as a Finance open item by the real admission
/// service; a collection is written by the real receipt (save + record) and allocation services. The control-account row
/// is created and the reconciliation read over HTTP under the real permission port. Every account, amount, party, bank
/// and grant is SENTETIK; no mapping value of the company is chosen here.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string ReconciliationPath = "/api/v1/accounting/reconciliation";
    private const string ControlAccountsPath = "/api/v1/accounting/subledger-control-accounts";
    private const string ReconciliationReader = TestUsers.CompanyAViewer;
    private static readonly Guid FinanceCompanyAccount = Guid.Parse("e0420000-0000-4000-8000-0000000000ca");
    private static readonly Guid FinanceBank = Guid.Parse("e0420000-0000-4000-8000-0000000000b1");
    private static readonly Guid FinanceProfile = Guid.Parse("e0420000-0000-4000-8000-0000000000f1");
    private static readonly DateOnly ReconciliationDate = new(2026, 11, 30);
    private static readonly JsonSerializerOptions ReconciliationJson = new(JsonSerializerDefaults.Web);

    [SqlServerFact]
    public async Task A_posted_invoice_and_its_open_item_reconcile_equal_and_a_collection_without_a_voucher_is_a_difference_of_its_amount()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await MigrateFinanceAsync(run);
        await OpenVoucherPeriod(run);

        // Accounting: the real source voucher posts receivable 120 debit 1440 on the invoice date.
        var invoice = Request(CompanyA) with { OfficialInvoiceNo = "SENTETIK-MUT-1" };
        var admission = await run.AdmitAsync(CompanyA, invoice);
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, admission.Outcome);
        Assert.Equal("Posted", (await ApproveVoucher(run, admission.VoucherDraftId!.Value, _ => Task.CompletedTask)).Status);

        // Finance: the same invoice's open item, economically on the invoice date.
        var openItem = await AdmitFinanceOpenItemAsync(run, invoice, "1440.00");

        await run.GrantAsync(Preparer, AccountingSubledgerReconciliationPermissionNamesV1.Manage);
        await run.GrantAsync(ReconciliationReader, AccountingSubledgerReconciliationPermissionNamesV1.Read,
            ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead);
        using (var manager = run.Client(Preparer))
        {
            var create = Command(HttpMethod.Post, ControlAccountsPath, Key("control-account"));
            create.Content = JsonContent.Create(new { accountId = Receivable120, subledgerKind = AccountingSubledgerKindsV1.Receivable });
            using var created = await manager.SendAsync(create);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        var equal = await ReadReconciliationAsync(run, ReconciliationReader, CompanyA);
        var line = Assert.Single(equal.Lines);
        Assert.Equal((AccountingSubledgerKindsV1.Receivable, invoice.CurrencyId, "1440", "1440", "0", AccountingSubledgerReconciliationStatusesV1.Equal),
            (line.SubledgerKind, line.CurrencyId!.Value, line.TrialBalance, line.Subledger, line.Difference, line.Status));
        Assert.Equal([Receivable120], line.AccountIds);
        Assert.Equal(["120.01"], line.AccountCodes);
        Assert.Equal(new AccountingSubledgerReconciliationSummaryV1(1, 0, 0), equal.Summary);
        Assert.Matches("^sha256:[0-9A-F]{64}$", equal.Receipt.SourceVersion);

        // A collection of 30 is written in Finance and no voucher is posted for it: the ledger still says 1440.
        await CollectAsync(run, invoice.CurrencyId, openItem, "30.00");
        var difference = await ReadReconciliationAsync(run, ReconciliationReader, CompanyA);
        line = Assert.Single(difference.Lines);
        Assert.Equal(("1440", "1410", "30", AccountingSubledgerReconciliationStatusesV1.Difference),
            (line.TrialBalance, line.Subledger, line.Difference, line.Status));
        Assert.NotEqual(equal.Receipt.SourceVersion, difference.Receipt.SourceVersion);

        // The day before the invoice: neither side exists yet, the row is compared at zero.
        var before = await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, new DateOnly(2026, 11, 7));
        Assert.Equal(("0", "0", AccountingSubledgerReconciliationStatusesV1.Equal),
            (Assert.Single(before.Lines).TrialBalance, before.Lines[0].Subledger, before.Lines[0].Status));

        // Company B sees none of company A's control accounts, ledger or open items.
        await run.GrantAsync(ReconciliationReader, CompanyB, AccountingSubledgerReconciliationPermissionNamesV1.Read);
        Assert.Empty((await ReadReconciliationAsync(run, ReconciliationReader, CompanyB)).Lines);

        // One control-account row, its command attempt and its audit event; the read wrote nothing.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SubledgerControlAccounts WHERE CompanyId = @c AND IsActive = 1 AND Version = 1",
            ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = @n",
            ("@c", CompanyA), ("@n", AccountingSubledgerControlAccountCommandNamesV1.Create)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId = @c AND EntityType = N'Accounting.SubledgerControlAccount'",
            ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task The_subledger_control_account_migrations_Down_passes_while_empty_and_refuses_while_a_row_exists()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        var guard = Assert.IsType<SqlOperation>(new AddSubledgerControlAccounts().DownOperations[0]).Sql;
        await run.ExecuteAsync("BEGIN TRANSACTION;\n" + guard + "\nROLLBACK TRANSACTION;");

        await run.GrantAsync(Preparer, AccountingSubledgerReconciliationPermissionNamesV1.Manage);
        using (var manager = run.Client(Preparer))
        {
            var create = Command(HttpMethod.Post, ControlAccountsPath, Key("down-guard"));
            create.Content = JsonContent.Create(new { accountId = Receivable120, subledgerKind = AccountingSubledgerKindsV1.Receivable });
            using var created = await manager.SendAsync(create);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52611, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SubledgerControlAccounts"));
    }

    [SqlServerFact]
    public async Task Control_account_http_writes_replay_refuse_a_stale_version_and_need_their_own_name_and_key()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        await run.GrantAsync(Preparer, AccountingSubledgerReconciliationPermissionNamesV1.Manage);
        await run.GrantAsync(ReconciliationReader, AccountingSubledgerReconciliationPermissionNamesV1.Read);
        using var manager = run.Client(Preparer);
        using var reader = run.Client(ReconciliationReader);
        var body = new { accountId = Receivable120, subledgerKind = AccountingSubledgerKindsV1.Receivable };
        var key = Key("http-create");

        var first = Command(HttpMethod.Post, ControlAccountsPath, key);
        first.Content = JsonContent.Create(body);
        using var created = await manager.SendAsync(first);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var view = (await created.Content.ReadFromJsonAsync<AccountingSubledgerControlAccountViewV1>(ReconciliationJson))!;
        Assert.Equal(($"{ControlAccountsPath}/{view.Id:D}", "120.01", "1"), (created.Headers.Location!.OriginalString, view.AccountCode, view.Version));

        var again = Command(HttpMethod.Post, ControlAccountsPath, key);
        again.Content = JsonContent.Create(body);
        using var replayed = await manager.SendAsync(again);
        Assert.Equal(HttpStatusCode.Created, replayed.StatusCode);
        Assert.Equal("true", Assert.Single(replayed.Headers.GetValues("Idempotency-Replayed")));

        var duplicate = Command(HttpMethod.Post, ControlAccountsPath, Key("http-duplicate"));
        duplicate.Content = JsonContent.Create(body);
        using var mapped = await manager.SendAsync(duplicate);
        Assert.Equal(HttpStatusCode.Conflict, mapped.StatusCode);
        Assert.Contains(AccountingSubledgerControlAccountCodesV1.AccountAlreadyMapped, await mapped.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);

        var noKey = new HttpRequestMessage(HttpMethod.Post, ControlAccountsPath) { Content = JsonContent.Create(body) };
        using (var missing = await manager.SendAsync(noKey)) Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        var extra = Command(HttpMethod.Post, ControlAccountsPath, Key("http-extra"));
        extra.Content = JsonContent.Create(new { accountId = Receivable120, subledgerKind = "Receivable", companyId = CompanyB });
        using (var strict = await manager.SendAsync(extra)) Assert.Equal(HttpStatusCode.BadRequest, strict.StatusCode);
        var readerWrite = Command(HttpMethod.Post, ControlAccountsPath, Key("http-reader"));
        readerWrite.Content = JsonContent.Create(body);
        using (var forbidden = await reader.SendAsync(readerWrite)) Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var stale = Command(HttpMethod.Post, $"{ControlAccountsPath}/{view.Id:D}/state", Key("http-stale"));
        stale.Content = JsonContent.Create(new { expectedVersion = 7, isActive = false });
        using (var conflict = await manager.SendAsync(stale))
        {
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            Assert.Contains(AccountingApiCodes.VersionConflict, await conflict.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var passive = Command(HttpMethod.Post, $"{ControlAccountsPath}/{view.Id:D}/state", Key("http-passive"));
        passive.Content = JsonContent.Create(new { expectedVersion = 1, isActive = false });
        using (var deactivated = await manager.SendAsync(passive)) Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        var unknown = Command(HttpMethod.Post, $"{ControlAccountsPath}/{Guid.NewGuid():D}/state", Key("http-unknown"));
        unknown.Content = JsonContent.Create(new { expectedVersion = 1, isActive = true });
        using (var notFound = await manager.SendAsync(unknown)) Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);

        using var listed = await reader.GetAsync(ControlAccountsPath);
        var list = (await listed.Content.ReadFromJsonAsync<AccountingSubledgerControlAccountListV1>(ReconciliationJson))!;
        Assert.Equal((false, "2"), (Assert.Single(list.Items).IsActive, list.Items[0].Version));
        using (var badDate = await reader.GetAsync($"{ReconciliationPath}?asOf=2026-13-01"))
            Assert.Equal(HttpStatusCode.BadRequest, badDate.StatusCode);
        using (var managerRead = await manager.GetAsync($"{ReconciliationPath}?asOf=2026-11-30"))
            Assert.Equal(HttpStatusCode.Forbidden, managerRead.StatusCode);
        // Create, the already-mapped refusal, the stale-version refusal, the deactivation and the unknown-row refusal are
        // each one durable attempt; the replay, the 400s and the 403 store nothing.
        Assert.Equal(5, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName LIKE N'accounting.subledger-control-account.%'",
            ("@c", CompanyA)));
    }

    private static async Task<AccountingSubledgerReconciliationReportV1> ReadReconciliationAsync(Run run, string user, Guid company,
        DateOnly? asOf = null)
    {
        using var client = run.Client(user, company);
        using var response = await client.GetAsync(
            $"{ReconciliationPath}?asOf={(asOf ?? ReconciliationDate).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        return JsonSerializer.Deserialize<AccountingSubledgerReconciliationReportV1>(body, ReconciliationJson)!;
    }

    private static async Task MigrateFinanceAsync(Run run)
    {
        var (dbContext, _, _) = Finance(run);
        await using (dbContext)
        {
            await dbContext.Database.MigrateAsync();
            // Master data only (as the party-ledger suite does): the approved bank account a receipt claims a
            // transaction on. Every money fact below is written by the real Finance services.
            dbContext.BankAccounts.Add(new BankAccountRow
            {
                Id = FinanceBank, CompanyId = CompanyA, CurrencyId = Request(CompanyA).CurrencyId,
                DisplayName = "SENTETIK mutabakat bankası", BankName = "SENTETIK", AccountType = "Vadesiz",
                Iban = "TR330006100519786457841326", MoneyMovementEligible = true, Status = 2, Version = 2,
                ProposedBy = "SENTETIK-bank-maker", ProposedAtUtc = DateTimeOffset.UtcNow,
                ApprovedBy = "SENTETIK-bank-checker", ApprovedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await dbContext.SaveChangesAsync();
        }
    }

    private static async Task<Guid> AdmitFinanceOpenItemAsync(Run run, AccountingSourceDocumentAdmissionRequestV1 invoice, string amount)
    {
        var (dbContext, company, collector) = Finance(run);
        await using (dbContext)
        {
            var admissionInvoice = new FinanceInvoiceOpenItemAdmissionV1(invoice.InvoiceId, FinanceInvoiceProducerV1.Sales,
                invoice.SourceDocumentId, "invoice-v1", invoice.PartyId, FinanceCompanyAccount, invoice.CurrencyId, null,
                [new FinanceInvoiceInstallmentV1(Guid.NewGuid(), Guid.NewGuid(), 1, invoice.DueDate!.Value, amount, null)],
                EconomicDate: invoice.DocumentDate);
            var service = new FinanceInvoiceOpenItemAdmissionService(dbContext, company,
                new ReconciliationFinanceUser("SENTETIK-finance-admitter"), new ReconciliationParty(invoice.PartyId),
                new ReconciliationAdmissionAuthority(), collector,
                new FinanceAuditEnvelope("synthetic.finance.invoice-open-items.admit", ["SENTETIK-FINANCE"], "Web"), TimeProvider.System);
            var result = await service.AdmitAsync(new FinanceContext(CompanyA, "SENTETIK-finance-admitter", $"mut-{Guid.NewGuid():N}", null),
                new CommandMetadata(Key("finance-admit")), admissionInvoice, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
            return admissionInvoice.Installments[0].OpenItemId;
        }
    }

    /// <summary>The real receipt save + record and the real allocation, economically dated inside the reconciled month.</summary>
    private static async Task CollectAsync(Run run, Guid currency, Guid openItem, string amount)
    {
        var party = Request(CompanyA).PartyId;
        Guid receipt;
        string receiptVersion;
        var (receiptDb, receiptCompany, receiptCollector) = Finance(run);
        await using (receiptDb)
        {
            const string clerk = "SENTETIK-finance-clerk";
            var service = new ReceiptDraftService(receiptDb, receiptCompany, new ReconciliationFinanceUser(clerk),
                new ReconciliationFinancePermissions(), new ReconciliationBanks(currency), new ReconciliationParty(party),
                new ReconciliationSettings(), receiptCollector, new FinanceReceiptDraftBinding("SENTETIK-operation"),
                new FinanceAuditEnvelope("save", ["SENTETIK-FINANCE"], "Web"), TimeProvider.System,
                new FinanceAuditEnvelope("record", ["SENTETIK-FINANCE"], "Web"), new ReconciliationOpenPeriod(),
                documentNumbers: new SyntheticFinanceRecordNumbers(), bankEvidence: new SyntheticFinanceBankEvidence());
            var context = new FinanceContext(CompanyA, clerk, $"mut-receipt-{Guid.NewGuid():N}", null);
            var saved = await service.DraftSaveAsync(context, new CommandMetadata(Key("receipt-save")),
                new DraftSaveRequest(null, null, new ReceiptPreparation(party, FinanceCompanyAccount, FinanceBank,
                    new MoneyText(amount, currency), new ProfileReference(FinanceProfile.ToString("D"), "1"), new DateOnly(2026, 11, 20),
                    null, "SENTETIK-MUT-EKSTRE", null)), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
            var recorded = await service.RecordAsync(context, new CommandMetadata(Key("receipt-record")),
                new RecordRequest(saved.Resource!.Source.Id, saved.Resource.Source.Version), CancellationToken.None);
            Assert.True(recorded.Outcome == CommandOutcome.Succeeded,
                string.Join(", ", recorded.Issues.Select(issue => $"{issue.Field}:{issue.Code}")));
            receipt = recorded.Resource!.Source.Id;
            receiptVersion = recorded.Resource.Source.Version;
        }

        var (allocationDb, allocationCompany, allocationCollector) = Finance(run);
        await using (allocationDb)
        {
            const string allocator = "SENTETIK-finance-allocator";
            var service = new FinanceAllocationService(allocationDb, allocationCompany, new ReconciliationFinanceUser(allocator),
                new ReconciliationFinancePermissions(), allocationCollector,
                new FinanceAuditEnvelope(FinanceAllocationService.CreateCommandName, ["SENTETIK-FINANCE"], "Web"), TimeProvider.System);
            var allocated = await service.CreateAsync(new FinanceContext(CompanyA, allocator, $"mut-allocate-{Guid.NewGuid():N}", null),
                new CommandMetadata(Key("allocate")),
                new CreateFinanceAllocationRequest(Guid.NewGuid(), receipt, receiptVersion, openItem, "1", amount,
                    "SENTETIK tahsilat dagitimi", EconomicDate: new DateOnly(2026, 11, 20)), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, allocated.Outcome);
        }
    }

    private static (FinanceDbContext Context, CompanyContext Company, AuditEventCollector Collector) Finance(Run run)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        var collector = new AuditEventCollector();
        var options = new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
            .AddInterceptors(new AuditSaveChangesInterceptor(collector, company))
            .Options;
        return (new FinanceDbContext(options, company), company, collector);
    }

    private sealed class ReconciliationFinanceUser(string userId) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => userId;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { CompanyA };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }

    /// <summary>SENTETIK: one active party account of company A.</summary>
    private sealed class ReconciliationParty(Guid party) : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(partyId == party && companyAccountId == FinanceCompanyAccount && context.CompanyId == CompanyA
                ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                    new PartyAccountEligibility(party, FinanceCompanyAccount, CompanyA, true, IsPartyActive: true))
                : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }

    /// <summary>SENTETIK: the host-owned admission authority answer. Not a grant.</summary>
    private sealed class ReconciliationAdmissionAuthority : IFinanceInvoiceOpenItemAdmissionAuthorityV1
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceInvoiceProducerV1 producer,
            Guid invoiceId, CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    /// <summary>SENTETIK: allows the Finance writes of this setup. Not a grant.</summary>
    private sealed class ReconciliationFinancePermissions : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    /// <summary>SENTETIK: one usable bank account of company A in the invoice currency.</summary>
    private sealed class ReconciliationBanks(Guid currency) : IFinanceBankAccountReader
    {
        public Task<ReadResult<BankAccountPage>> ListAuthorizedAsync(FinanceContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ReadResult<BankAccountView>> GetAuthorizedAsync(FinanceContext context, Guid accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult(accountId == FinanceBank && context.CompanyId == CompanyA
                ? new ReadResult<BankAccountView>(ReadOutcome.Found,
                    new BankAccountView(accountId, CompanyA, currency, "SENTETIK mutabakat bankası", true, true, "1"))
                : new ReadResult<BankAccountView>(ReadOutcome.NotFound, null));
    }

    /// <summary>SENTETIK: a scale-2 money profile — a test input, not a production scale.</summary>
    private sealed class ReconciliationSettings : ISettingsPrerequisiteProvider
    {
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new MoneyProfileV1(CompanyA, currencyId, "SENTETIK", operation,
                new ProfileVersionV1(FinanceProfile, 1), 2, true, new DateOnly(2026, 1, 1), null));

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>TEST INPUT: answers "open" for any date; not a period policy.</summary>
    private sealed class ReconciliationOpenPeriod : IFinanceRecordPeriodRule
    {
        public Task<RecordPeriodAnswer> CheckAsync(FinanceContext context, DateOnly occurredOn, DateOnly? valueOn,
            DateTimeOffset recordedAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult(new RecordPeriodAnswer(RecordPeriodOutcome.Open, null));
    }
}
