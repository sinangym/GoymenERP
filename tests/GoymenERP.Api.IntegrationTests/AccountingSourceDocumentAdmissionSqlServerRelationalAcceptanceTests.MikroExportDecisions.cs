using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-17 K1b over SQL Server (#1189 7884027915 items 1–4): the owner in force on a journal's date, a reversal that waits for
/// its original, the Cari of a non-invoice journal's source document, the year-scoped Mikro voucher number and the new
/// migration's Down guard. The original invoice journal is posted by the real voucher flow; the further journals (a
/// reversal, a receipt-like non-invoice journal, journals of other years) are SENTETIK rows written next to it on the same
/// period and accounts, so the real store, check constraints and filtered unique index evaluate them.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string Ip17bPurpose = "sentetik-ip17b";

    [SqlServerFact]
    public async Task A_journal_dated_before_an_erp_to_mikro_owner_change_still_goes_from_the_erp_and_a_later_one_stays_in_mikro()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var invoice = await PostedInvoiceAsync(run, Request(CompanyA));
        var before = await SeedJournalAsync(run, invoice, Ip17bPurpose, new(2026, 11, 20), cari: false);
        var after = await SeedJournalAsync(run, invoice, Ip17bPurpose, new(2026, 12, 10), cari: false);

        await using var export = new MikroExportScope(run);
        Assert.Equal(AccountingApiStatus.Ok, (await export.Service.SetOwnerAsync(new(Ip17bPurpose, "Erp", new(2026, 1, 1), "0",
            "SENTETIK ERP'den gider"), Key("ip17b-owner-erp"))).Status);
        Assert.Equal(AccountingApiStatus.Ok, (await export.Service.SetOwnerAsync(new(Ip17bPurpose, "Mikro", new(2026, 12, 1), "1",
            "SENTETIK Aralık'tan Mikro'da"), Key("ip17b-owner-mikro"))).Status);
        await export.Service.PrepareAsync(null, Key("ip17b-prepare"));

        Assert.Equal(1, await StatusAsync(run, before));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OwnerIsMikro, await ReasonAsync(run, after));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.MikroExportOwnerHistory WHERE CompanyId=@c AND SourceKind=@k", ("@c", CompanyA),
            ("@k", Ip17bPurpose)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT Owner FROM accounting.MikroExportOwners WHERE CompanyId=@c AND SourceKind=@k", ("@c", CompanyA), ("@k", Ip17bPurpose)));
        // The history is append-only in the database too: its version cannot be rewritten to another owner row.
        var error = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            $"INSERT INTO accounting.MikroExportOwnerHistory (CompanyId, SourceKind, Version, Owner, EffectiveFrom, UpdatedBy, UpdatedAtUtc, Reason) "
            + $"VALUES ('{CompanyA:D}', N'sentetik-no-owner', 1, 1, '2026-01-01', '{Guid.NewGuid():D}', SYSDATETIMEOFFSET(), N'SENTETIK')"));
        Assert.Equal(547, error.Number);
    }

    [SqlServerFact]
    public async Task A_reversal_waits_until_its_original_is_in_mikro_and_then_becomes_ready()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var original = await PostedInvoiceAsync(run, Request(CompanyA));
        var reversal = await SeedJournalAsync(run, original, AccountingSourceDocumentPostingPurposesV1.InvoiceSource, DocumentDate,
            cari: true, linked: original);

        await using var export = new MikroExportScope(run);
        await export.Service.SetOwnerAsync(new(AccountingMikroExportSourceKindsV1.SalesInvoice, "Erp", new(2026, 1, 1), "0",
            "SENTETIK sahip"), Key("ip17b-owner"));
        await export.Service.PrepareAsync(null, Key("ip17b-prepare"));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OriginalNotInMikro, await ReasonAsync(run, reversal));
        Assert.Equal(1, await StatusAsync(run, original));

        await export.Service.CreateBatchAsync(new(Guid.NewGuid(), [new(original, "1")]), Key("ip17b-batch"));
        await export.Service.PrepareAsync(null, Key("ip17b-prepare-in-file"));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OriginalNotInMikro, await ReasonAsync(run, reversal));
        await export.Service.RecordNumbersAsync(new([new(original, "2", "SENTETIK-MAH-IP17B")]), Key("ip17b-number"));
        await export.Service.PrepareAsync(null, Key("ip17b-prepare-in-mikro"));
        Assert.Equal((1, "-"), (await StatusAsync(run, reversal), await ReasonAsync(run, reversal)));
        var batch = await export.Service.CreateBatchAsync(new(Guid.NewGuid(), [new(reversal, "2")]), Key("ip17b-reversal-batch"));
        var entry = Assert.Single(batch.Resource!.Document.Entries);
        Assert.Equal(("Reversal", original, "SENTETIK-C-IP17"),
            (entry.VoucherKind, entry.LinkedJournalId, entry.Lines.Single(x => x.AccountCode == "120.01").CounterpartyMikroCode));
    }

    [SqlServerFact]
    public async Task A_non_invoice_journal_takes_its_cari_code_from_the_source_document_and_waits_without_it()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var invoice = await PostedInvoiceAsync(run, Request(CompanyA));
        var receiptSource = Guid.Parse("e0420000-0000-4000-8000-0000000017b1");
        var emptySource = Guid.Parse("e0420000-0000-4000-8000-0000000017b2");
        var unknownSource = Guid.Parse("e0420000-0000-4000-8000-0000000017b3");
        var receiptParty = Guid.Parse("e0420000-0000-4000-8000-0000000017c1");
        var emptyParty = Guid.Parse("e0420000-0000-4000-8000-0000000017c2");
        var receipt = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: true, source: receiptSource);
        var empty = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: true, source: emptySource);
        var unknown = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: true, source: unknownSource);

        var sources = new SourceParties(new() { [receiptSource] = receiptParty, [emptySource] = emptyParty });
        await using var export = new MikroExportScope(run, sources, party => party == emptyParty ? null : "SENTETIK-C-RECEIPT");
        await export.Service.SetOwnerAsync(new(Ip17bPurpose, "Erp", new(2026, 1, 1), "0", "SENTETIK sahip"), Key("ip17b-owner"));
        await export.Service.PrepareAsync(null, Key("ip17b-prepare"));

        Assert.Equal(1, await StatusAsync(run, receipt));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyCodeMissing, await ReasonAsync(run, empty));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved, await ReasonAsync(run, unknown));
        var batch = await export.Service.CreateBatchAsync(new(Guid.NewGuid(), [new(receipt, "1")]), Key("ip17b-batch"));
        var entry = Assert.Single(batch.Resource!.Document.Entries);
        Assert.Equal("SENTETIK-C-RECEIPT", entry.Lines.Single(x => x.AccountCode == "120.01").CounterpartyMikroCode);
        Assert.Null(entry.Lines.Single(x => x.AccountCode != "120.01").CounterpartyMikroCode);
    }

    [SqlServerFact]
    public async Task One_mikro_number_is_accepted_in_two_years_and_refused_twice_in_one_year_by_the_service_and_the_index()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var invoice = await PostedInvoiceAsync(run, Request(CompanyA));
        var december = await SeedJournalAsync(run, invoice, Ip17bPurpose, new(2026, 12, 31), cari: false);
        var january = await SeedJournalAsync(run, invoice, Ip17bPurpose, new(2027, 1, 2), cari: false);
        var decemberTwo = await SeedJournalAsync(run, invoice, Ip17bPurpose, new(2026, 12, 30), cari: false);

        await using var export = new MikroExportScope(run);
        await export.Service.SetOwnerAsync(new(Ip17bPurpose, "Erp", new(2026, 1, 1), "0", "SENTETIK sahip"), Key("ip17b-owner"));
        await export.Service.PrepareAsync(null, Key("ip17b-prepare"));
        Assert.Equal(AccountingApiStatus.Created, (await export.Service.CreateBatchAsync(new(Guid.NewGuid(),
            [new(december, "1"), new(january, "1"), new(decemberTwo, "1")]), Key("ip17b-batch"))).Status);
        Assert.Equal(2027, await run.ScalarAsync<int>(
            "SELECT AccountingYear FROM accounting.MikroExportRows WHERE CompanyId=@c AND JournalId=@j", ("@c", CompanyA), ("@j", january)));

        // The in-request repeat check is year-scoped as well: two 2026 journals with one number in one request are refused at
        // the second item and nothing is written.
        var repeat = await export.Service.RecordNumbersAsync(new([new(december, "2", "SENTETIK-1"), new(decemberTwo, "2", "SENTETIK-1")]),
            Key("ip17b-repeat"));
        Assert.Equal((AccountingApiStatus.Conflict, AccountingMikroExportCodesV1.NumberTaken, "items[1].mikroVoucherNo"),
            (repeat.Status, repeat.Code, repeat.Field));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.MikroExportRows WHERE CompanyId=@c AND MikroVoucherNo IS NOT NULL", ("@c", CompanyA)));
        Assert.Equal(AccountingApiStatus.Ok, (await export.Service.RecordNumbersAsync(new([new(december, "2", "SENTETIK-1"),
            new(january, "2", "SENTETIK-1")]), Key("ip17b-years"))).Status);
        var taken = await export.Service.RecordNumbersAsync(new([new(decemberTwo, "2", "SENTETIK-1")]), Key("ip17b-taken"));
        Assert.Equal((AccountingApiStatus.Conflict, AccountingMikroExportCodesV1.NumberTaken), (taken.Status, taken.Code));

        var error = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            $"UPDATE accounting.MikroExportRows SET Status = 3, MikroVoucherNo = N'SENTETIK-1', Version = Version + 1 "
            + $"WHERE CompanyId = '{CompanyA:D}' AND JournalId = '{decemberTwo:D}'"));
        Assert.Contains(error.Number, new[] { 2601, 2627 });
        var year = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            $"UPDATE accounting.MikroExportRows SET AccountingYear = 2027 WHERE CompanyId = '{CompanyA:D}' AND JournalId = '{decemberTwo:D}'"));
        Assert.Equal(547, year.Number);
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.MikroExportRows WHERE CompanyId=@c AND MikroVoucherNo=N'SENTETIK-1'", ("@c", CompanyA)));

        // A correction checks only the corrected row's own year: 2027 takes "SENTETIK-2", then the 2026 row may take it too,
        // and a second 2026 holder is refused.
        Assert.Equal(AccountingApiStatus.Ok, (await export.Service.CorrectNumberAsync(january,
            new("3", "SENTETIK-2", "SENTETIK yanlış no"), Key("ip17b-fix-2027"))).Status);
        Assert.Equal(AccountingApiStatus.Ok, (await export.Service.CorrectNumberAsync(december,
            new("3", "SENTETIK-2", "SENTETIK başka yıl"), Key("ip17b-fix-2026"))).Status);
        var sameYear = await export.Service.RecordNumbersAsync(new([new(decemberTwo, "2", "SENTETIK-2")]), Key("ip17b-taken-2"));
        Assert.Equal((AccountingApiStatus.Conflict, AccountingMikroExportCodesV1.NumberTaken), (sameYear.Status, sameYear.Code));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(DISTINCT AccountingYear) FROM accounting.MikroExportRows WHERE CompanyId=@c AND MikroVoucherNo=N'SENTETIK-2'",
            ("@c", CompanyA)));
        // The repeat refusal above left no row on the old number.
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.MikroExportRows WHERE CompanyId=@c AND MikroVoucherNo=N'SENTETIK-1'", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task The_mikro_decisions_migrations_Down_passes_while_harmless_and_refuses_a_k1b_reason_and_a_number_in_two_years()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var guard = Assert.IsType<SqlOperation>(new ApplyMikroExportDecisions().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var invoice = await PostedInvoiceAsync(run, Request(CompanyA));
        var december = await SeedJournalAsync(run, invoice, Ip17bPurpose, new(2026, 12, 31), cari: false);
        var january = await SeedJournalAsync(run, invoice, Ip17bPurpose, new(2027, 1, 2), cari: false);
        await using (var export = new MikroExportScope(run))
        {
            await export.Service.SetOwnerAsync(new(Ip17bPurpose, "Erp", new(2026, 1, 1), "0", "SENTETIK sahip"), Key("ip17b-owner"));
            await export.Service.PrepareAsync(null, Key("ip17b-prepare"));
            // Rows with the old reasons and one owner version: the old schema can hold them, the Down passes.
            await run.ExecuteAsync(guard);
            await export.Service.CreateBatchAsync(new(Guid.NewGuid(), [new(december, "1"), new(january, "1")]), Key("ip17b-batch"));
            await export.Service.RecordNumbersAsync(new([new(december, "2", "SENTETIK-9"), new(january, "2", "SENTETIK-9")]),
                Key("ip17b-number"));
        }

        var twoYears = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52673, twoYears.Number);

        await run.ExecuteAsync($"DELETE FROM accounting.MikroExportRows WHERE CompanyId = '{CompanyA:D}' AND JournalId = '{january:D}'");
        var reversal = await SeedJournalAsync(run, invoice, AccountingSourceDocumentPostingPurposesV1.InvoiceSource, DocumentDate,
            cari: true, linked: invoice);
        await using (var export = new MikroExportScope(run))
        {
            await export.Service.SetOwnerAsync(new(AccountingMikroExportSourceKindsV1.SalesInvoice, "Erp", new(2026, 1, 1), "0",
                "SENTETIK sahip"), Key("ip17b-owner-invoice"));
            await export.Service.PrepareAsync(null, Key("ip17b-prepare-reversal"));
        }

        Assert.Equal(AccountingMikroExportQueueReasonsV1.OriginalNotInMikro, await ReasonAsync(run, reversal));
        var k1b = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52674, k1b.Number);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.MikroExportRows WHERE CompanyId=@c AND QueueReason=N'original_not_in_mikro'", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task A_prepared_unapproved_mapping_version_cannot_turn_a_cash_line_into_a_mikro_cari_line()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var invoice = await PostedInvoiceAsync(run, Request(CompanyA));
        var journal = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: false);
        var cash = await run.ScalarAsync<Guid>(
            "SELECT TOP (1) AccountId FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j AND Debit > 0", ("@c", CompanyA), ("@j", journal));
        // B P2-1: one person prepares (does not activate) a version that maps the "cash" account as receivable.
        await run.ExecuteAsync($"""
            DECLARE @v bigint = (SELECT MAX(MappingVersion) + 1 FROM accounting.PostingAccountMappingVersions WHERE CompanyId = '{CompanyA:D}');
            DECLARE @active bigint = (SELECT MappingVersion FROM accounting.PostingAccountMappingVersions WHERE CompanyId = '{CompanyA:D}' AND Status = 2);
            INSERT INTO accounting.PostingAccountMappingVersions (CompanyId, MappingVersion, EffectiveFrom, Status, Version,
                AccountPlanSourceVersion, AccountPlanSourceSha256, PreparedByUserId, PreparedAtUtc, ActivatedByUserId, ActivatedAtUtc,
                CreatedAtUtc, UpdatedAtUtc)
            SELECT CompanyId, @v, EffectiveFrom, 1, 1, AccountPlanSourceVersion, AccountPlanSourceSha256, PreparedByUserId, PreparedAtUtc,
                NULL, NULL, CreatedAtUtc, UpdatedAtUtc
            FROM accounting.PostingAccountMappingVersions WHERE CompanyId = '{CompanyA:D}' AND MappingVersion = @active;
            INSERT INTO accounting.PostingAccountMappingRows (CompanyId, MappingVersion, LineNumber, Purpose, MappingKey, ItemType,
                LinePurpose, IsExport, AccountId, AccountCode, VatRateCode)
            SELECT CompanyId, @v, LineNumber, Purpose, MappingKey, ItemType, LinePurpose, IsExport, '{cash:D}', N'SENTETIK-KASA', VatRateCode
            FROM accounting.PostingAccountMappingRows
            WHERE CompanyId = '{CompanyA:D}' AND MappingVersion = @active AND MappingKey = N'receivable';
            """);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.PostingAccountMappingVersions WHERE CompanyId=@c AND Status=1", ("@c", CompanyA)));

        var sources = new SourceParties([]);
        await using var export = new MikroExportScope(run, sources);
        await export.Service.SetOwnerAsync(new(Ip17bPurpose, "Erp", new(2026, 1, 1), "0", "SENTETIK sahip"), Key("ip17b-owner"));
        await export.Service.PrepareAsync(null, Key("ip17b-prepare"));
        Assert.Equal((1, "-"), (await StatusAsync(run, journal), await ReasonAsync(run, journal)));
        Assert.Equal(0, sources.Reads);
        var batch = await export.Service.CreateBatchAsync(new(Guid.NewGuid(), [new(journal, "1")]), Key("ip17b-batch"));
        Assert.All(Assert.Single(batch.Resource!.Document.Entries).Lines, line => Assert.Null(line.CounterpartyMikroCode));
    }

    [SqlServerFact]
    public async Task A_mapping_version_activated_after_the_journal_was_recorded_does_not_change_its_cari_lines()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var invoice = await PostedInvoiceAsync(run, Request(CompanyA));
        var journal = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: false);
        var cash = await run.ScalarAsync<Guid>(
            "SELECT TOP (1) AccountId FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j AND Debit > 0", ("@c", CompanyA), ("@j", journal));
        // An approved (activated by another person) version that maps the "cash" account as receivable, activated only after the
        // journal was recorded: the journal keeps the version in force at its recording.
        await run.ExecuteAsync($"""
            DECLARE @v bigint = (SELECT MAX(MappingVersion) + 1 FROM accounting.PostingAccountMappingVersions WHERE CompanyId = '{CompanyA:D}');
            DECLARE @active bigint = (SELECT MappingVersion FROM accounting.PostingAccountMappingVersions WHERE CompanyId = '{CompanyA:D}' AND Status = 2);
            INSERT INTO accounting.PostingAccountMappingVersions (CompanyId, MappingVersion, EffectiveFrom, Status, Version,
                AccountPlanSourceVersion, AccountPlanSourceSha256, PreparedByUserId, PreparedAtUtc, ActivatedByUserId, ActivatedAtUtc,
                CreatedAtUtc, UpdatedAtUtc)
            SELECT CompanyId, @v, EffectiveFrom, 3, 2, AccountPlanSourceVersion, AccountPlanSourceSha256, PreparedByUserId, PreparedAtUtc,
                NEWID(), '2099-01-01T00:00:00+00:00', CreatedAtUtc, UpdatedAtUtc
            FROM accounting.PostingAccountMappingVersions WHERE CompanyId = '{CompanyA:D}' AND MappingVersion = @active;
            INSERT INTO accounting.PostingAccountMappingRows (CompanyId, MappingVersion, LineNumber, Purpose, MappingKey, ItemType,
                LinePurpose, IsExport, AccountId, AccountCode, VatRateCode)
            SELECT CompanyId, @v, LineNumber, Purpose, MappingKey, ItemType, LinePurpose, IsExport, '{cash:D}', N'SENTETIK-KASA', VatRateCode
            FROM accounting.PostingAccountMappingRows
            WHERE CompanyId = '{CompanyA:D}' AND MappingVersion = @active AND MappingKey = N'receivable';
            """);

        var sources = new SourceParties([]);
        await using var export = new MikroExportScope(run, sources);
        await export.Service.SetOwnerAsync(new(Ip17bPurpose, "Erp", new(2026, 1, 1), "0", "SENTETIK sahip"), Key("ip17b-owner"));
        await export.Service.PrepareAsync(null, Key("ip17b-prepare"));
        Assert.Equal((1, "-"), (await StatusAsync(run, journal), await ReasonAsync(run, journal)));
        Assert.Equal(0, sources.Reads);
    }

    [SqlServerFact]
    public async Task A_receipt_rules_own_cari_account_is_recognized_even_when_the_invoice_mapping_does_not_know_it()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var invoice = await PostedInvoiceAsync(run, Request(CompanyA));
        var source = Guid.Parse("e0420000-0000-4000-8000-0000000017d1");
        var bare = Guid.Parse("e0420000-0000-4000-8000-0000000017d2");
        var party = Guid.Parse("e0420000-0000-4000-8000-0000000017d3");
        // The rule's Cari account here is the invoice's last credit account (391.01), which the invoice mapping does not map
        // as receivable: only the receipt's own approved rule names it.
        var receipt = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: false, source: source);
        await SeedNormalDraftAsync(run, receipt, AccountingPostingAccountMappingKeysV1.Receivable);
        var noRole = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: false, source: bare);
        await SeedNormalDraftAsync(run, noRole, "sentetik-customer");

        var sources = new SourceParties(new() { [source] = party, [bare] = party });
        await using var export = new MikroExportScope(run, sources, _ => "SENTETIK-C-RULE");
        await export.Service.SetOwnerAsync(new(Ip17bPurpose, "Erp", new(2026, 1, 1), "0", "SENTETIK sahip"), Key("ip17b-owner"));
        await export.Service.PrepareAsync(null, Key("ip17b-prepare"));
        Assert.Equal(1, await StatusAsync(run, receipt));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved, await ReasonAsync(run, noRole));
        var batch = await export.Service.CreateBatchAsync(new(Guid.NewGuid(), [new(receipt, "1")]), Key("ip17b-batch"));
        var entry = Assert.Single(batch.Resource!.Document.Entries);
        Assert.Equal("SENTETIK-C-RULE", entry.Lines.Single(x => x.LineNumber == 2).CounterpartyMikroCode);
        Assert.Null(entry.Lines.Single(x => x.LineNumber == 1).CounterpartyMikroCode);
    }

    [SqlServerFact]
    public async Task The_real_finance_reader_refuses_a_receipt_read_without_finance_authority_with_a_403_and_writes_no_row()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var invoice = await PostedInvoiceAsync(run, Request(CompanyA));
        var journal = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: true,
            source: Guid.Parse("e0420000-0000-4000-8000-0000000017e1"));
        await using (var owner = new MikroExportScope(run))
        {
            await owner.Service.SetOwnerAsync(new(Ip17bPurpose, "Erp", new(2026, 1, 1), "0", "SENTETIK sahip"), Key("ip17b-owner"));
        }

        // The real reader over the host's real Finance manual receipt service; the SENTETIK actor holds no Finance grant.
        await using var export = MikroExportScope.WithRealFinanceReader(run);
        var refused = await export.Service.PrepareAsync(null, Key("ip17b-prepare"));
        Assert.Equal(AccountingApiStatus.Denied, refused.Status);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.MikroExportRows WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId=@c AND CommandName=@n", ("@c", CompanyA),
            ("@n", AccountingMikroExportCommandNamesV1.Prepare)));
        Assert.NotEqual(Guid.Empty, journal);
    }

    // The approved normal-journal draft the journal was posted from (PostedJournalId = Id): line 1 is the "cash" key, line 2
    // (the journal's credit account) carries the given key.
    private static async Task SeedNormalDraftAsync(Run run, Guid journal, string secondKey)
    {
        await run.ExecuteAsync($"""
            INSERT INTO accounting.NormalJournalDrafts (Id, CompanyId, Status, Version, ContentHash, PreparedByUserId, PreparedAtUtc,
                ApprovedByUserId, ApprovedAtUtc, PeriodId, PostedJournalId, Consumer, MessageId, SourceId, PostingPurpose, PostingRuleVersion,
                CurrencyId, TransactionDate, AccountingDate, ValueDate, RecordedAtUtc, AccountPlanSourceVersion, AccountPlanSourceSha256,
                AccountPlanApprovedByUserId, AccountPlanApprovedAtUtc, PostingRuleApprovedByUserId, PostingRuleApprovedAtUtc, CreatedAtUtc,
                UpdatedAtUtc)
            SELECT Id, CompanyId, 2, 2, REPLICATE('a', 64), NEWID(), SYSDATETIMEOFFSET(), NEWID(), SYSDATETIMEOFFSET(), PeriodId, Id,
                N'SENTETIK-ip17b', CONVERT(nvarchar(36), Id), SourceId, PostingPurpose, PostingRuleVersion, CurrencyId, TransactionDate,
                AccountingDate, NULL, RecordedAtUtc, N'SENTETIK-plan', REPLICATE('a', 64), NEWID(), SYSDATETIMEOFFSET(), NEWID(),
                SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()
            FROM accounting.Journals WHERE CompanyId = '{CompanyA:D}' AND Id = '{journal:D}';
            INSERT INTO accounting.NormalJournalDraftLines (CompanyId, DraftId, LineNumber, MappingKey, Side, AccountId, Amount)
            SELECT CompanyId, JournalId, LineNumber, CASE LineNumber WHEN 1 THEN N'sentetik-cash' ELSE N'{secondKey}' END,
                CASE WHEN Debit > 0 THEN 1 ELSE 2 END, AccountId, Debit + Credit
            FROM accounting.JournalLines WHERE CompanyId = '{CompanyA:D}' AND JournalId = '{journal:D}';
            """);
    }

    private static Task<int> StatusAsync(Run run, Guid journal) => run.ScalarAsync<int>(
        "SELECT Status FROM accounting.MikroExportRows WHERE CompanyId=@c AND JournalId=@j", ("@c", CompanyA), ("@j", journal));

    // "-" stands for no reason (Ready, InFile, InMikro).
    private static Task<string> ReasonAsync(Run run, Guid journal) => run.ScalarAsync<string>(
        "SELECT COALESCE(QueueReason, N'-') FROM accounting.MikroExportRows WHERE CompanyId=@c AND JournalId=@j", ("@c", CompanyA), ("@j", journal));

    // A SENTETIK journal next to the posted invoice journal: its period, currency and accounts. With cari the lines are the
    // invoice's receivable account (mapped as receivable) and its first credit account; without, two credit-side accounts.
    private static async Task<Guid> SeedJournalAsync(Run run, Guid invoice, string purpose, DateOnly date, bool cari,
        Guid? linked = null, Guid? source = null)
    {
        var id = Guid.NewGuid();
        var receivable = await run.ScalarAsync<Guid>(
            "SELECT TOP (1) AccountId FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j AND Debit > 0 ORDER BY LineNumber",
            ("@c", CompanyA), ("@j", invoice));
        var credit = await run.ScalarAsync<Guid>(
            "SELECT TOP (1) AccountId FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j AND Credit > 0 ORDER BY LineNumber",
            ("@c", CompanyA), ("@j", invoice));
        var other = await run.ScalarAsync<Guid>(
            "SELECT TOP (1) AccountId FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId=@j AND Credit > 0 ORDER BY LineNumber DESC",
            ("@c", CompanyA), ("@j", invoice));
        var (debitAccount, creditAccount) = cari ? (credit, receivable) : (credit, other);
        var kind = linked is null ? 1 : 2;
        var day = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        await run.ExecuteAsync($"""
            INSERT INTO accounting.Journals (Id, CompanyId, Kind, SourceId, PostingPurpose, PostingRuleVersion, CurrencyId,
                TransactionDate, AccountingDate, ValueDate, RecordedAtUtc, LinkedJournalId, CorrectionId, PeriodId, StoredAtUtc,
                StoredBy, CorrelationId)
            SELECT '{id:D}', CompanyId, {kind}, '{source ?? Guid.NewGuid():D}', N'{purpose}', N'SENTETIK-rule', CurrencyId, '{day}', '{day}',
                NULL, SYSDATETIMEOFFSET(), {(linked is null ? "NULL" : $"'{linked:D}'")}, NULL, PeriodId, SYSDATETIMEOFFSET(),
                N'SENTETIK', N'SENTETIK-ip17b'
            FROM accounting.Journals WHERE CompanyId = '{CompanyA:D}' AND Id = '{invoice:D}';
            INSERT INTO accounting.JournalLines (CompanyId, JournalId, LineNumber, AccountId, Debit, Credit) VALUES
                ('{CompanyA:D}', '{id:D}', 1, '{debitAccount:D}', 100, 0),
                ('{CompanyA:D}', '{id:D}', 2, '{creditAccount:D}', 0, 100);
            """);
        return id;
    }

    private sealed class SourceParties(Dictionary<Guid, Guid> parties) : IAccountingMikroSourcePartyReaderV1
    {
        public int Reads { get; private set; }

        public Task<AccountingMikroSourcePartyAnswerV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> sourceIds,
            CancellationToken cancellationToken = default)
        {
            Reads += sourceIds.Count;
            return Task.FromResult(new AccountingMikroSourcePartyAnswerV1(AccountingMikroPartyCodeOutcomeV1.Found,
                [.. sourceIds.Select(id => new AccountingMikroSourcePartyV1(id, parties.TryGetValue(id, out var party) ? party : null))]));
        }
    }
}
