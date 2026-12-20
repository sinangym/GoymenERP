using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M1c against a REAL SQL Server and the real host: SINAN-CEVAP #1189 7884027915 items 5 and 6.
/// <list type="bullet">
/// <item>Item 5 (a): an invoice posted on its document date in November and accepted by Finance today makes the dated
/// November report differ by exactly its amount, and the party line carries the late-acceptance note of the same amount;
/// today's report is Equal with no note.</item>
/// <item>Item 6: a received customer cheque keeps the party receivable open in Finance (DEC-FIN-016 / EK3 S1b), so the
/// trial balance moves it from 120 to the cheque account: without the cheque account in the party group the line differs
/// by the cheque, with it the line is Equal. No account is seeded or chosen for the company.</item>
/// </list>
/// Every account, amount, party, cheque and grant is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly Guid Cheque101 = Guid.Parse("e0420000-0000-4000-8000-000000000101");

    [SqlServerFact]
    public async Task A_late_accepted_invoice_differs_on_the_dated_report_by_its_noted_amount_and_today_is_equal_without_a_note()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await MigrateFinanceAsync(run, SettingsCurrencyIdentitiesV1.TurkishLira);
        await OpenVoucherPeriod(run);

        // Accounting: the real source voucher posts receivable 120 debit 1440 on the invoice's November document date.
        var invoice = Request(CompanyA) with { OfficialInvoiceNo = "SENTETIK-MUT-GEC-1" };
        var admission = await run.AdmitAsync(CompanyA, invoice);
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, admission.Outcome);
        Assert.Equal("Posted", (await ApproveVoucher(run, admission.VoucherDraftId!.Value, _ => Task.CompletedTask)).Status);

        // Finance accepts the same invoice TODAY (its economic date is the document date): the party ledger counts it today.
        await AdmitFinanceOpenItemAsync(run, invoice, "1440.00");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        Assert.True(today > ReconciliationDate, "SENTETIK: the acceptance day must be after the dated report.");

        await run.GrantAsync(Preparer, AccountingSubledgerReconciliationPermissionNamesV1.Manage);
        await run.GrantAsync(ReconciliationReader, AccountingSubledgerReconciliationPermissionNamesV1.Read,
            AccountingSubledgerReconciliationPermissionNamesV1.Approve, ErpPermissions.FinancePartyLedgerRead,
            ErpPermissions.FinancePartyLedgerAmountRead);
        var party = await CreateControlAccountAsync(run, "late-party",
            new { accountId = Receivable120, subledgerKind = AccountingSubledgerKindsV1.Party });
        await ApproveControlAccountAsync(run, party, "late-party");

        // The November report: the ledger has the invoice, the party ledger not yet. The difference is unchanged
        // (tolerance 0) and the note tells exactly it: one invoice, 1440.
        var dated = await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, ReconciliationDate);
        var line = Assert.Single(dated.Lines);
        Assert.Equal((AccountingSubledgerKindsV1.Party, (Guid?)invoice.CurrencyId, "1440", "0", "1440",
                AccountingSubledgerReconciliationStatusesV1.Difference),
            (line.SubledgerKind, line.CurrencyId, line.TrialBalance, line.Subledger, line.Difference, line.Status));
        Assert.Equal(new AccountingSubledgerLateAcceptanceNoteV1(AccountingSubledgerNoteCodesV1.PartyLateAcceptance, 1, "1440"),
            line.LateAcceptance);
        Assert.Equal(line.Difference, line.LateAcceptance!.Amount);
        Assert.Equal(new AccountingSubledgerReconciliationSummaryV1(0, 1, 0), dated.Summary);

        // İP-08 / M2: the dated file carries the same note in its own cells (count R, amount S) beside the unchanged
        // difference, and the late-acceptance explanation among the notes — checked by hand in the CSV and the workbook.
        await AssertReconciliationExportIsTheReportAsync(run, dated, ReconciliationDate,
            [$"Cari,,{invoice.CurrencyId:D},120.01,1440,0,1440,Fark var,,Tarihli,,,,,,,,1,1440,{Receivable120:D}"]);
        using (var reader = run.Client(ReconciliationReader, CompanyA))
        {
            using var csv = await reader.GetAsync($"{ReconciliationPath}/export?asOf=2026-11-30&format=csv");
            var lines = ReconciliationExportFileReader.CsvLines(await csv.Content.ReadAsByteArrayAsync());
            Assert.Contains("Not,\"Geç kabul: mutabakat tarihinden sonra kabul edilen eski tarihli faturaların açık kalemleri (her "
                + "taksit ayrı sayılır); cari farkı bu tutardan kaynaklanabilir, fark düzeltilmez.\"", lines);
            using var xlsx = await reader.GetAsync($"{ReconciliationPath}/export?asOf=2026-11-30&format=xlsx");
            var cells = ReconciliationExportFileReader.XlsxCells(await xlsx.Content.ReadAsByteArrayAsync());
            Assert.Equal(("Cari", "1440", "0", "1440", "Fark var", "1", "1440"),
                (cells["A2"], cells["E2"], cells["F2"], cells["G2"], cells["H2"], cells["R2"], cells["S2"]));
            Assert.Contains("Geç kabul: mutabakat tarihinden sonra kabul edilen eski tarihli faturaların açık kalemleri (her taksit "
                + "ayrı sayılır); cari farkı bu tutardan kaynaklanabilir, fark düzeltilmez.", ReconciliationExportFileReader.LabelValues(cells, "Not"));
            Assert.Equal(("Geç kabul edilen açık kalem sayısı", "Geç kabul edilen açık kalem tutarı"), (cells["R1"], cells["S1"]));
        }

        // Today's report: both sides have the invoice; Equal and nothing to explain.
        var current = await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, today);
        line = Assert.Single(current.Lines);
        Assert.Equal(("1440", "1440", "0", AccountingSubledgerReconciliationStatusesV1.Equal),
            (line.TrialBalance, line.Subledger, line.Difference, line.Status));
        Assert.Null(line.LateAcceptance);
    }

    [SqlServerFact]
    public async Task A_received_customer_cheque_is_equal_only_when_its_cheque_account_is_mapped_into_the_party_group()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        var lira = SettingsCurrencyIdentitiesV1.TurkishLira;
        await MigrateFinanceAsync(run, lira);
        await OpenVoucherPeriod(run);

        // A booked collection of 30 (the real receipt and normal-journal paths) and a second approved plan that also holds
        // a cheque account 101 (SENTETIK; the company's own accounts are its accounting decision).
        var collection = await RecordReceiptAsync(run, lira, "30.00");
        await ActivateReceiptCatalogAsync(run, lira, collection, $"{Cheque101:D},101.01,SENTETIK alinan cekler\n");
        await PostReceiptVoucherAsync(run, collection, "30.00");

        // Finance: the real customer instrument service receives a cheque of 500. DEC-FIN-016 / EK3 S1b: the receivable
        // stays open until the cheque is collected, so the party ledger has no fact for it.
        await ReceiveCustomerChequeAsync(run, lira, "500.00");

        // Accounting: the cheque's voucher (101 debit, 120 credit). No Accounting producer of a cheque voucher exists yet,
        // so the posted voucher is a SENTETIK test input written as the trial-balance suite writes one; the comparison
        // only reads the posted aggregate.
        await PostSyntheticChequeVoucherAsync(run, lira, 500m, new DateOnly(2026, 11, 21));

        await run.GrantAsync(Preparer, AccountingSubledgerReconciliationPermissionNamesV1.Manage);
        await run.GrantAsync(ReconciliationReader, AccountingSubledgerReconciliationPermissionNamesV1.Read,
            AccountingSubledgerReconciliationPermissionNamesV1.Approve, ErpPermissions.FinancePartyLedgerRead,
            ErpPermissions.FinancePartyLedgerAmountRead);
        var receivable = await CreateControlAccountAsync(run, "cheque-120",
            new { accountId = Receivable120, subledgerKind = AccountingSubledgerKindsV1.Party });
        await ApproveControlAccountAsync(run, receivable, "cheque-120");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // Only 120 in the party group: the trial balance moved the cheque out of 120, the party ledger did not.
        var unmapped = Assert.Single((await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, today)).Lines);
        Assert.Equal(((Guid?)lira, "-530", "-30", "-500", AccountingSubledgerReconciliationStatusesV1.Difference),
            (unmapped.CurrencyId, unmapped.TrialBalance, unmapped.Subledger, unmapped.Difference, unmapped.Status));
        Assert.Equal(["120.01"], unmapped.AccountCodes);

        // The cheque account is mapped into the party group (#1189 7884027915 item 6): 120 + 101 equals the party ledger.
        var cheque = await CreateControlAccountAsync(run, "cheque-101",
            new { accountId = Cheque101, subledgerKind = AccountingSubledgerKindsV1.Party });
        await ApproveControlAccountAsync(run, cheque, "cheque-101");
        var mapped = Assert.Single((await ReadReconciliationAsync(run, ReconciliationReader, CompanyA, today)).Lines);
        Assert.Equal(((Guid?)lira, "-30", "-30", "0", AccountingSubledgerReconciliationStatusesV1.Equal),
            (mapped.CurrencyId, mapped.TrialBalance, mapped.Subledger, mapped.Difference, mapped.Status));
        Assert.Equal(["101.01", "120.01"], mapped.AccountCodes);
        Assert.Null(mapped.LateAcceptance);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstruments WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    /// <summary>The real customer instrument receive (SENTETIK cheque) for the suite's party account.</summary>
    private static async Task ReceiveCustomerChequeAsync(Run run, Guid currency, string amount)
    {
        var party = Request(CompanyA).PartyId;
        var (dbContext, company, collector) = Finance(run);
        await using (dbContext)
        {
            const string clerk = "SENTETIK-finance-cheque-clerk";
            var service = new CustomerInstrumentService(dbContext, company, new ReconciliationFinanceUser(clerk),
                new ReconciliationFinancePermissions(), new ReconciliationBanks(currency), new ReconciliationParty(party),
                new ReconciliationSettings(), new ReconciliationOpenPeriod(), collector,
                new FinanceReceiptDraftBinding("SENTETIK-operation"),
                new CustomerInstrumentAuditEnvelopes(new FinanceAuditEnvelope("receive", ["SENTETIK-FINANCE"], "Web"),
                    new FinanceAuditEnvelope("status", ["SENTETIK-FINANCE"], "Web"),
                    new FinanceAuditEnvelope("collect", ["SENTETIK-FINANCE"], "Web")),
                TimeProvider.System, documentNumbers: new SyntheticFinanceRecordNumbers(),
                bankEvidence: new SyntheticFinanceBankEvidence());
            var received = await service.ReceiveAsync(new FinanceContext(CompanyA, clerk, $"mut-cheque-{Guid.NewGuid():N}", null),
                new CommandMetadata(Key("cheque-receive")),
                new CustomerInstrumentReceiveRequest(CustomerInstrumentKind.Cheque, party, FinanceCompanyAccount, "SENTETIK-CEK-1",
                    "SENTETIK Keşideci", "SENTETIK Banka", null, new DateOnly(2027, 1, 15), new DateOnly(2026, 11, 21),
                    new MoneyText(amount, currency), null), CancellationToken.None);
            Assert.True(received.Outcome == CommandOutcome.Succeeded,
                string.Join(", ", received.Issues.Select(issue => $"{issue.Field}:{issue.Code}")));
        }
    }

    /// <summary>SENTETIK test input: a posted cheque voucher (101 debit, 120 credit) in the open November period.</summary>
    private static async Task PostSyntheticChequeVoucherAsync(Run run, Guid currency, decimal amount, DateOnly day)
    {
        var period = await run.ScalarAsync<Guid>(
            "SELECT Id FROM accounting.Periods WHERE CompanyId = @c AND StartsOn <= @d AND EndsOn >= @d",
            ("@c", CompanyA), ("@d", day.ToDateTime(TimeOnly.MinValue)));
        await using var context = AccountingContext(run);
        var journalId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        context.Journals.Add(new JournalRow
        {
            Id = journalId, CompanyId = CompanyA, Kind = (int)JournalKind.Original, SourceId = Guid.NewGuid(),
            PostingPurpose = "synthetic-customer-cheque", PostingRuleVersion = "synthetic-rule-v1", CurrencyId = currency,
            TransactionDate = day, AccountingDate = day, RecordedAtUtc = now, LinkedJournalId = null, PeriodId = period,
            StoredAtUtc = now, StoredBy = "SENTETIK-cheque-voucher-writer", CorrelationId = $"cheque-{journalId:N}",
        });
        context.JournalLines.AddRange(
            new JournalLineRow { CompanyId = CompanyA, JournalId = journalId, LineNumber = 1, AccountId = Cheque101, Debit = amount, Credit = 0m },
            new JournalLineRow { CompanyId = CompanyA, JournalId = journalId, LineNumber = 2, AccountId = Receivable120, Debit = 0m, Credit = amount });
        await context.SaveChangesAsync();
    }
}
