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
using System.Security.Cryptography;
using System.Text;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M1 against a REAL SQL Server and the real host: a sales invoice is posted by the real source-voucher path
/// (admission → approval by another person → journal) and admitted as a Finance open item by the real admission
/// service; a collection is written by the real receipt service (save + record) and its voucher by the real
/// normal-journal path. The control-account rows are prepared, approved by another person (FNS-D140) and the
/// reconciliation read over HTTP under the real permission port. Every account, amount, party, bank and grant is
/// SENTETIK; no mapping value of the company is chosen here.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string ReconciliationPath = "/api/v1/accounting/reconciliation";
    private const string ControlAccountsPath = "/api/v1/accounting/subledger-control-accounts";
    private const string ReconciliationReader = TestUsers.CompanyAViewer;
    private static readonly Guid FinanceCompanyAccount = Guid.Parse("e0420000-0000-4000-8000-0000000000ca");
    private static readonly Guid FinanceBank = Guid.Parse("e0420000-0000-4000-8000-0000000000b1");
    private static readonly Guid FinanceProfile = Guid.Parse("e0420000-0000-4000-8000-0000000000f1");
    private static readonly Guid Bank102 = Guid.Parse("e0420000-0000-4000-8000-000000000102");
    private static readonly DateOnly ReconciliationDate = new(2026, 11, 30);
    private static readonly JsonSerializerOptions ReconciliationJson = new(JsonSerializerDefaults.Web);

    [SqlServerFact]
    public async Task The_party_group_is_equal_with_a_booked_unallocated_collection_and_differs_by_a_collection_without_a_voucher()
    {
        await using var run = await Run.StartAsync(withMapping: true, SyntheticJournalGeneralManagerLimit.Register);
        // The invoice and the collections are in TL (a voucher in another currency needs a rate, kural), so the party group is one line:
        // the invoice's 1,440 less what was collected.
        var lira = SettingsCurrencyIdentitiesV1.TurkishLira;
        await MigrateFinanceAsync(run, lira);
        await OpenVoucherPeriod(run);

        // Accounting: the real source voucher posts receivable 120 debit 1440 on the invoice date.
        var invoice = Request(CompanyA) with { OfficialInvoiceNo = "SENTETIK-MUT-1" };
        var admission = await run.AdmitAsync(CompanyA, invoice);
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, admission.Outcome);
        Assert.Equal("Posted", (await ApproveVoucher(run, admission.VoucherDraftId!.Value, _ => Task.CompletedTask)).Status);

        // Finance: the same invoice's open item. The party ledger dates an open item by its admission day (today), so the
        // reconciliation is read through today; the facts of November are all inside it.
        await AdmitFinanceOpenItemAsync(run, invoice, "1440.00");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // A collection of 30 is recorded and NOT allocated (it stays on the party's account as its credit).
        var collection = await RecordReceiptAsync(run, lira, "30.00");
        await ActivateReceiptCatalogAsync(run, lira, collection);

        await run.GrantAsync(Preparer, AccountingSubledgerReconciliationPermissionNamesV1.Manage,
            AccountingSubledgerReconciliationPermissionNamesV1.Approve);
        await run.GrantAsync(ReconciliationReader, AccountingSubledgerReconciliationPermissionNamesV1.Read,
            AccountingSubledgerReconciliationPermissionNamesV1.Approve, ErpPermissions.FinancePartyLedgerRead,
            ErpPermissions.FinancePartyLedgerAmountRead, ErpPermissions.FinanceTreasuryBalanceRead);
        var party = await CreateControlAccountAsync(run, "party", new { accountId = Receivable120, subledgerKind = AccountingSubledgerKindsV1.Party });
        var bank = await CreateControlAccountAsync(run, "bank",
            new { accountId = Bank102, subledgerKind = AccountingSubledgerKindsV1.Bank, scopeId = FinanceBank });

        // FNS-D140: a prepared row is not compared until another person approves it; its preparer is refused.
        Assert.Empty((await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, today)).Lines);
        using (var preparer = run.Client(Preparer))
        {
            var self = Command(HttpMethod.Post, $"{ControlAccountsPath}/{party:D}/approval", Key("self-approval"));
            self.Content = JsonContent.Create(new { expectedVersion = 1 });
            using var refused = await preparer.SendAsync(self);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        await ApproveControlAccountAsync(run, party, "party");
        await ApproveControlAccountAsync(run, bank, "bank");

        // The invoice and the collection are both TL, so the party group is one line. The collection has no voucher yet: 120 holds
        // only the invoice and 102 nothing.
        Assert.Equal(lira, invoice.CurrencyId);
        var unbooked = Figures(await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, today));
        Assert.Equal(
            [
                (AccountingSubledgerKindsV1.Party, (Guid?)null, (Guid?)lira, "1440", "1410", "30", AccountingSubledgerReconciliationStatusesV1.Difference),
                (AccountingSubledgerKindsV1.Bank, (Guid?)FinanceBank, (Guid?)lira, "0", "30", "-30", AccountingSubledgerReconciliationStatusesV1.Difference),
            ],
            unbooked.Lines);
        Assert.All(unbooked.Report.Lines.Where(line => line.SubledgerKind == AccountingSubledgerKindsV1.Party), line =>
        {
            Assert.Equal([Receivable120], line.AccountIds);
            Assert.Equal(["120.01"], line.AccountCodes);
        });

        // The collection's voucher is posted (102 debit, 120 credit) and it is still unallocated: every line is Equal.
        await PostReceiptVoucherAsync(run, collection, "30.00");
        var booked = Figures(await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, today));
        Assert.Equal(
            [
                (AccountingSubledgerKindsV1.Party, (Guid?)null, (Guid?)lira, "1410", "1410", "0", AccountingSubledgerReconciliationStatusesV1.Equal),
                (AccountingSubledgerKindsV1.Bank, (Guid?)FinanceBank, (Guid?)lira, "30", "30", "0", AccountingSubledgerReconciliationStatusesV1.Equal),
            ],
            booked.Lines);
        Assert.Equal(new AccountingSubledgerReconciliationSummaryV1(2, 0, 0), booked.Report.Summary);
        Assert.Matches("^sha256:[0-9A-F]{64}$", booked.Report.Receipt.SourceVersion);
        Assert.NotEqual(unbooked.Report.Receipt.SourceVersion, booked.Report.Receipt.SourceVersion);
        // The file, read independently of its writer: two rows written here by hand (order-free), nothing else.
        await AssertReconciliationExportIsTheReportAsync(run, booked.Report, today,
        [
            $"Cari,,{lira:D},120.01,1410,1410,0,Eşit,,Tarihli,,,,,,,,,,{Receivable120:D}",
            $"Banka,{FinanceBank:D},{lira:D},102.01,30,30,0,Eşit,,Tarihli,,,,,,,,,,{Bank102:D}",
        ]);

        // A second collection of 20 without a voucher: the party group differs by exactly its amount.
        await RecordReceiptAsync(run, lira, "20.00");
        var difference = Figures(await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, today));
        Assert.Contains((AccountingSubledgerKindsV1.Party, (Guid?)null, (Guid?)lira, "1410", "1390", "20",
            AccountingSubledgerReconciliationStatusesV1.Difference), difference.Lines);

        // The day before the invoice: neither side exists yet, the rows are compared at zero.
        var before = await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, new DateOnly(2026, 11, 7));
        Assert.All(before.Lines, line => Assert.Equal(("0", "0", AccountingSubledgerReconciliationStatusesV1.Equal),
            (line.TrialBalance, line.Subledger, line.Status)));

        // Company B sees none of company A's control accounts, ledger or party facts, and cannot map A's account.
        await run.GrantAsync(ReconciliationReader, CompanyB, AccountingSubledgerReconciliationPermissionNamesV1.Read);
        Assert.Empty((await ReadReconciliationAsync(run, ReconciliationReader, CompanyB)).Lines);
        await run.GrantAsync(Preparer, CompanyB, AccountingSubledgerReconciliationPermissionNamesV1.Manage);
        using (var foreign = run.Client(Preparer, CompanyB))
        {
            var create = Command(HttpMethod.Post, ControlAccountsPath, Key("foreign"));
            create.Content = JsonContent.Create(new { accountId = Receivable120, subledgerKind = AccountingSubledgerKindsV1.Party });
            using var refused = await foreign.SendAsync(create);
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains(AccountingSubledgerControlAccountCodesV1.AccountPlanUnavailable, await refused.Content.ReadAsStringAsync(),
                StringComparison.Ordinal);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SubledgerControlAccounts WHERE CompanyId = @c",
            ("@c", CompanyB)));

        // Two rows, each prepared by one person and approved by another; two creates and two approvals recorded and
        // audited; the 403 stored nothing; the reads wrote nothing.
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SubledgerControlAccounts WHERE CompanyId = @c AND IsActive = 1 AND Version = 2 "
            + "AND PendingIsActive IS NULL AND ApprovedByUserId IS NOT NULL AND ApprovedByUserId <> ApprovedRequestedByUserId",
            ("@c", CompanyA)));
        Assert.Equal(4, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName LIKE N'accounting.subledger-control-account.%'",
            ("@c", CompanyA)));
        Assert.Equal(4, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId = @c AND EntityType = N'Accounting.SubledgerControlAccount'",
            ("@c", CompanyA)));

        // The database refuses an approval by the change's own preparer even past the service (FNS-D140 check).
        var bypass = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            $"UPDATE accounting.SubledgerControlAccounts SET ApprovedByUserId = ApprovedRequestedByUserId WHERE Id = '{party:D}'"));
        Assert.Equal(547, bypass.Number);
    }

    [SqlServerFact]
    public async Task The_subledger_control_account_migrations_Down_drops_the_table_while_empty_and_refuses_while_a_row_exists()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        var guard = Assert.IsType<SqlOperation>(new AddSubledgerControlAccounts().DownOperations[0]).Sql;
        await run.ExecuteAsync("BEGIN TRANSACTION;\n" + guard + "\nROLLBACK TRANSACTION;");

        // The real Down through the migrator: the empty table is dropped, then Up re-creates it.
        await using (var accounting = AccountingContext(run))
        {
            var migrations = accounting.Database.GetMigrations().ToList();
            var own = migrations.IndexOf("20261219173625_AddSubledgerControlAccounts");
            // Q-19 adds AddOpeningJournalUniqueness after it; rolling back to the migration before this one runs both Downs.
            Assert.True(own > 0);
            var migrator = accounting.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
            await migrator.MigrateAsync(migrations[own - 1]);
            Assert.Equal(0, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM sys.tables WHERE name = N'SubledgerControlAccounts' AND SCHEMA_NAME(schema_id) = N'accounting'"));
            await migrator.MigrateAsync();
        }

        await run.GrantAsync(Preparer, AccountingSubledgerReconciliationPermissionNamesV1.Manage);
        await CreateControlAccountAsync(run, "down-guard", new { accountId = Receivable120, subledgerKind = AccountingSubledgerKindsV1.Party });

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52671, refused.Number);
        await using (var accounting = AccountingContext(run))
        {
            var migrations = accounting.Database.GetMigrations().ToList();
            var migrator = accounting.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
            var down = await Assert.ThrowsAnyAsync<Exception>(() => migrator.MigrateAsync(
                migrations[migrations.IndexOf("20261219173625_AddSubledgerControlAccounts") - 1]));
            Assert.Equal(52671, Assert.IsType<SqlException>(down is SqlException ? down : down.GetBaseException()).Number);
        }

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
        var body = new { accountId = Receivable120, subledgerKind = AccountingSubledgerKindsV1.Party };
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
        extra.Content = JsonContent.Create(new { accountId = Receivable120, subledgerKind = "Party", companyId = CompanyB });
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

        // The created row waits for approval (FNS-D140); asking for passive withdraws that waiting change.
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
        // Create, the already-mapped refusal, the stale-version refusal, the withdrawal and the unknown-row refusal are
        // each one durable attempt; the replay, the 400s and the 403 store nothing.
        Assert.Equal(5, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName LIKE N'accounting.subledger-control-account.%'",
            ("@c", CompanyA)));
    }

    private static (AccountingSubledgerReconciliationReportV1 Report,
        (string Kind, Guid? Scope, Guid? Currency, string? TrialBalance, string? Subledger, string? Difference, string Status)[] Lines)
        Figures(AccountingSubledgerReconciliationReportV1 report) =>
        (report, [.. report.Lines
            .Select(line => (line.SubledgerKind, line.ScopeId, line.CurrencyId, line.TrialBalance, line.Subledger, line.Difference,
                line.Status))
            .OrderBy(line => AccountingSubledgerKindsV1.All.ToList().IndexOf(line.SubledgerKind))
            .ThenBy(line => line.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira)]);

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

    /// <summary>
    /// İP-08 / M2: the CSV file is the same answer as the JSON read — every table row and evidence line, the hash included;
    /// only the report moment of the second read differs. The XLSX is a workbook of the same read; a foreign format is a
    /// 400 and a user without the read name gets the same 403 as the JSON read.
    /// </summary>
    private static async Task AssertReconciliationExportIsTheReportAsync(Run run, AccountingSubledgerReconciliationReportV1 report,
        DateOnly asOf, IReadOnlyList<string> expectedRows)
    {
        var day = asOf.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        using var reader = run.Client(ReconciliationReader, CompanyA);
        using var csv = await reader.GetAsync($"{ReconciliationPath}/export?asOf={day}&format=csv");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"mutabakat-{day}.csv", csv.Content.Headers.ContentDisposition?.FileNameStar ?? csv.Content.Headers.ContentDisposition?.FileName);
        Assert.True(csv.Headers.CacheControl is { Private: true, NoStore: true });
        static string[] Lines(byte[] bytes) => [.. Encoding.UTF8.GetString(bytes).Split("\r\n")
            .Where(line => !line.StartsWith(Endpoints.AccountingSubledgerReconciliationExportTexts.ServerAsOfLabel, StringComparison.Ordinal))];
        var expected = Endpoints.AccountingSubledgerReconciliationExportV1.Write(report, Endpoints.AccountingSubledgerReconciliationExportFormatV1.Csv);
        var actual = await csv.Content.ReadAsByteArrayAsync();
        Assert.Equal(Lines(expected.Content), Lines(actual));
        Assert.Contains(report.Receipt.SourceVersion, Encoding.UTF8.GetString(actual), StringComparison.Ordinal);
        // Independent of the writer: the header and data rows as written by hand, the evidence lines after a blank line.
        var csvLines = ReconciliationExportFileReader.CsvLines(actual);
        Assert.Equal(ReconciliationCsvHeader, csvLines[0]);
        Assert.Equal(expectedRows.Order(StringComparer.Ordinal), csvLines.Skip(1).Take(expectedRows.Count).Order(StringComparer.Ordinal));
        Assert.Equal(string.Empty, csvLines[expectedRows.Count + 1]);
        Assert.Contains($"Kanıt özeti,{report.Receipt.SourceVersion}", csvLines);
        Assert.Contains($"Mutabakat tarihi,{day}", csvLines);

        using var xlsx = await reader.GetAsync($"{ReconciliationPath}/export?asOf={day}&format=xlsx");
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        Assert.Equal(Endpoints.AccountingSubledgerReconciliationExportV1.XlsxMediaType, xlsx.Content.Headers.ContentType?.MediaType);
        // The workbook opened as a zip: every hand-written CSV row is the same row of sheet1.xml, cell by cell.
        var cells = ReconciliationExportFileReader.XlsxCells(await xlsx.Content.ReadAsByteArrayAsync());
        var sheetRows = Enumerable.Range(2, expectedRows.Count)
            .Select(row => string.Join(',', Enumerable.Range(0, 20).Select(column =>
                cells.GetValueOrDefault($"{(char)('A' + column)}{row}", string.Empty))))
            .Order(StringComparer.Ordinal);
        Assert.Equal(expectedRows.Order(StringComparer.Ordinal), sheetRows);
        Assert.Equal([report.Receipt.SourceVersion], ReconciliationExportFileReader.LabelValues(cells, "Kanıt özeti"));

        using (var foreignFormat = await reader.GetAsync($"{ReconciliationPath}/export?asOf={day}&format=pdf"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, foreignFormat.StatusCode);
        }

        using var manager = run.Client(Preparer, CompanyA);
        using var refused = await manager.GetAsync($"{ReconciliationPath}/export?asOf={day}&format=csv");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    /// <summary>The exported header, written by hand (İP-08 / M2 column order).</summary>
    private const string ReconciliationCsvHeader =
        "Alt defter türü,Banka/kasa hesabı,Para birimi,Kontrol hesapları,Mizan,Alt defter,Fark,Durum,Neden,Değerleme dayanağı,"
        + "Alt defter okunma anı (UTC),Stok elde,Stok dışarıda,Stok yolda,Stok tam değer,Stok karşılaştırılan değer,"
        + "Paralel değerleme (bilgi),Geç kabul edilen açık kalem sayısı,Geç kabul edilen açık kalem tutarı,Kontrol hesabı kimlikleri";

    private static async Task MigrateFinanceAsync(Run run, Guid bankCurrency)
    {
        var (dbContext, _, _) = Finance(run);
        await using (dbContext)
        {
            await dbContext.Database.MigrateAsync();
            // Master data only (as the party-ledger suite does): the approved bank account a receipt claims a
            // transaction on. Every money fact below is written by the real Finance services.
            dbContext.BankAccounts.Add(new BankAccountRow
            {
                Id = FinanceBank, CompanyId = CompanyA, CurrencyId = bankCurrency,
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
                EconomicDate: invoice.DocumentDate, DocumentDate: invoice.DocumentDate);
            var service = new FinanceInvoiceOpenItemAdmissionService(dbContext, company,
                new ReconciliationFinanceUser("SENTETIK-finance-admitter"), new ReconciliationParty(invoice.PartyId),
                new ReconciliationAdmissionAuthority(), collector,
                new FinanceAuditEnvelope("synthetic.finance.invoice-open-items.admit", ["SENTETIK-FINANCE"], "Web"), TimeProvider.System,
                openingCutoff: SyntheticFinanceOpeningCutoffDate.Default);
            var result = await service.AdmitAsync(new FinanceContext(CompanyA, "SENTETIK-finance-admitter", $"mut-{Guid.NewGuid():N}", null),
                new CommandMetadata(Key("finance-admit")), admissionInvoice, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
            return admissionInvoice.Installments[0].OpenItemId;
        }
    }

    private static async Task<Guid> CreateControlAccountAsync(Run run, string key, object body)
    {
        using var manager = run.Client(Preparer);
        var create = Command(HttpMethod.Post, ControlAccountsPath, Key($"control-{key}"));
        create.Content = JsonContent.Create(body);
        using var created = await manager.SendAsync(create);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var view = (await created.Content.ReadFromJsonAsync<AccountingSubledgerControlAccountViewV1>(ReconciliationJson))!;
        Assert.Equal((false, (bool?)true, "1"), (view.IsActive, view.PendingIsActive, view.Version));
        return view.Id;
    }

    /// <summary>Another person (the reader holds the approve name here; SENTETIK) approves the prepared row.</summary>
    private static async Task ApproveControlAccountAsync(Run run, Guid id, string key)
    {
        using var checker = run.Client(ReconciliationReader);
        var approve = Command(HttpMethod.Post, $"{ControlAccountsPath}/{id:D}/approval", Key($"approve-{key}"));
        approve.Content = JsonContent.Create(new { expectedVersion = 1 });
        using var approved = await checker.SendAsync(approve);
        Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        var view = (await approved.Content.ReadFromJsonAsync<AccountingSubledgerControlAccountViewV1>(ReconciliationJson))!;
        Assert.Equal((true, (bool?)null, "2"), (view.IsActive, view.PendingIsActive, view.Version));
        Assert.NotEqual(view.ApprovedByUserId, view.ApprovedRequestedByUserId);
    }

    private sealed record RecordedReceipt(Guid Id, string Version, string ProfileId, string ProfileVersion);

    /// <summary>The real receipt save + record, economically dated inside the reconciled month; never allocated.</summary>
    private static async Task<RecordedReceipt> RecordReceiptAsync(Run run, Guid currency, string amount)
    {
        var party = Request(CompanyA).PartyId;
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
            return new RecordedReceipt(recorded.Resource!.Source.Id, recorded.Resource.Source.Version,
                recorded.Resource.Profile.ProfileId, recorded.Resource.Profile.Version);
        }
    }

    /// <summary>
    /// A second approved catalog (SENTETIK): the first plan's accounts plus a bank account 102, and a posting rule for
    /// exactly this recorded collection (bank debit, receivable credit). Nothing here is a company's real mapping.
    /// </summary>
    private static async Task ActivateReceiptCatalogAsync(Run run, Guid currency, RecordedReceipt receipt, string extraAccounts = "")
    {
        const string planUser = TestUsers.GroupAdmin;
        await run.GrantAsync(planUser, ApprovedAccountingSourceCatalogPermissionNamesV1.Prepare,
            ApprovedAccountingSourceCatalogPermissionNamesV1.Activate);
        var accounts = Encoding.UTF8.GetBytes(
            ApprovedAccountingSourcePackageTemplateV1.AccountsHeader + "\n"
            + $"{Receivable120:D},120.01,SENTETIK alicilar\n"
            + $"{Revenue600:D},600.01,SENTETIK yurt ici satislar\n"
            + $"{Export601:D},601.01,SENTETIK yurt disi satislar\n"
            + $"{VatOutput391:D},391.01,SENTETIK hesaplanan kdv\n"
            + $"{Payable320:D},320.01,SENTETIK saticilar\n"
            + $"{Inventory150:D},150.01,SENTETIK stok\n"
            + $"{Expense770:D},770.01,SENTETIK hizmet\n"
            + $"{VatInput191:D},191.01,SENTETIK indirilecek kdv\n"
            + $"{Withholding360:D},360.01,SENTETIK tevkifat\n"
            + $"{Bank102:D},102.01,SENTETIK bankalar\n"
            + extraAccounts);
        string Rule(string key, string side, Guid account) =>
            $"{receipt.Id:D},{NormalJournalSourceKindsV1.RecordedManualReceipt},{receipt.Version},{receipt.ProfileId},"
            + $"{receipt.ProfileVersion},{currency:D},receipt,rule-v1,{key},{side},{account:D}\n";
        var mappings = Encoding.UTF8.GetBytes(ApprovedAccountingSourcePackageTemplateV1.MappingsHeader + "\n"
            + Rule("debit", "Debit", Bank102) + Rule("credit", "Credit", Receivable120));
        var packageId = Guid.NewGuid();
        using var client = run.Client(planUser);
        var form = new MultipartFormDataContent
        {
            { new StringContent(packageId.ToString("D")), "packageId" },
            { new StringContent("mikro-synthetic-mutabakat"), "accountPlanSourceVersion" },
            { new StringContent(Convert.ToHexString(SHA256.HashData(accounts))), "expectedAccountsSourceSha256" },
            { new StringContent(Convert.ToHexString(SHA256.HashData(mappings))), "expectedPostingMappingsSourceSha256" },
            { ReconciliationCsv(accounts), "accountsCsv", "accounts.csv" },
            { ReconciliationCsv(mappings), "postingMappingsCsv", "posting-mappings.csv" },
        };
        using var prepare = Command(HttpMethod.Post, PackagesPath, Key("receipt-plan-prepare"));
        prepare.Content = form;
        using (var prepared = await client.SendAsync(prepare))
        {
            Assert.True(prepared.StatusCode == HttpStatusCode.Created, await prepared.Content.ReadAsStringAsync());
        }

        using var activate = Command(HttpMethod.Post, $"{PackagesPath}/{packageId:D}/activation", Key("receipt-plan-activate"));
        activate.Content = JsonContent.Create(new { expectedPackageVersion = 1, expectedActiveCatalogVersion = 1 });
        using var activated = await client.SendAsync(activate);
        Assert.True(activated.StatusCode == HttpStatusCode.OK, await activated.Content.ReadAsStringAsync());
    }

    /// <summary>The real normal-journal path: the preparer drafts the collection's voucher, another person approves it.</summary>
    private static async Task PostReceiptVoucherAsync(Run run, RecordedReceipt receipt, string amount)
    {
        var draftId = await DraftReceiptVoucherAsync(run, receipt, amount, documented: true);
        using var approved = await ApproveReceiptVoucherAsync(run, draftId);
        Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
    }

    private static async Task<Guid> DraftReceiptVoucherAsync(Run run, RecordedReceipt receipt, string amount, bool documented)
    {
        await run.GrantAsync(Preparer, NormalJournalPermissionNamesV1.DraftCreate, FinancePermissionNames.DraftRead,
            FinancePermissionNames.AmountRead);
        string preparation;
        using (var preparer = run.Client(Preparer))
        using (var source = await preparer.GetAsync($"/api/v1/accounting/normal-journal-draft-sources/{receipt.Id:D}"))
        {
            var body = await source.Content.ReadAsStringAsync();
            Assert.True(source.StatusCode == HttpStatusCode.OK, body);
            preparation = JsonDocument.Parse(body).RootElement.GetProperty("preparationVersion").GetString()!;
        }

        var draftId = Guid.NewGuid();
        var day = new DateOnly(2026, 11, 20);
        using (var preparer = run.Client(Preparer))
        {
            // FNS-D264: a draft without a supporting document says why and always goes to the General Manager.
            var create = Command(HttpMethod.Post, "/api/v1/accounting/normal-journal-drafts", Key("receipt-draft"));
            create.Content = JsonContent.Create(new CreateNormalJournalDraftRequestV1(draftId, receipt.Id, day, day, null, preparation,
            [
                new CreateNormalJournalDraftLineRequestV1(Bank102, "Debit", amount),
                new CreateNormalJournalDraftLineRequestV1(Receivable120, "Credit", amount),
            ], documented ? new NormalJournalSupportingDocumentRequestV1("SENTETIK dekont", "SENTETIK-1", day) : null, "SENTETIK gerekçe"));
            using var created = await preparer.SendAsync(create);
            Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        }

        return draftId;
    }

    /// <summary>The approver holds the Accounting approval only; no Finance permission.</summary>
    private static async Task<HttpResponseMessage> ApproveReceiptVoucherAsync(Run run, Guid draftId)
    {
        await run.GrantAsync(Checker, NormalJournalPermissionNamesV1.DraftApprove, AccountingPermissionManifestV1.JournalsRead);
        var period = await run.ScalarAsync<Guid>(
            "SELECT Id FROM accounting.Periods WHERE CompanyId = @c AND StartsOn <= @d AND EndsOn >= @d",
            ("@c", CompanyA), ("@d", new DateTime(2026, 11, 20)));
        using var checker = run.Client(Checker);
        var approve = Command(HttpMethod.Post, $"/api/v1/accounting/normal-journal-drafts/{draftId:D}/approval", Key("receipt-approve"));
        approve.Content = JsonContent.Create(new ApproveNormalJournalDraftRequestV1(1, period));
        return await checker.SendAsync(approve);
    }

    private static ByteArrayContent ReconciliationCsv(byte[] bytes)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new("text/csv") { CharSet = "utf-8" };
        return content;
    }

    private static AccountingDbContext AccountingContext(Run run)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        return new AccountingDbContext(new DbContextOptionsBuilder<AccountingDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AccountingDbContext.Schema))
            .Options, company);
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
