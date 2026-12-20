using GoymenERP.Modules.Accounting.Application;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-17 K1c over SQL Server (Sinan karar 7): a queued journal names its missing Cari code, the code is completed at the
/// source, the return re-evaluates that one row (even behind more than a thousand rows) and it becomes Ready; the user's own
/// selection of two Ready rows makes the package, and a third row that lost its eligibility after the selection refuses the
/// whole package until a new selection. Also #1499 review A P3-3: another company may hold the same Mikro number in the
/// same year. The original invoice journal is posted by the real voucher flow; the other journals are SENTETIK rows next
/// to it (same period and accounts). The Cari code source and the source party reader are SENTETIK doubles.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_missing_cari_code_completed_at_the_source_is_reevaluated_to_ready_and_only_the_selected_rows_make_the_package()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var invoice = await PostedInvoiceAsync(run, Request(CompanyA));
        // A thousand filler rows (Ready, earlier date) put the queued journal at list position 1,001 and beyond.
        await SeedFillerRowsAsync(run, invoice, 1000);
        var missingSource = Guid.Parse("e0420000-0000-4000-8000-0000000017f1");
        var party = Guid.Parse("e0420000-0000-4000-8000-0000000017f2");
        var missing = await SeedJournalAsync(run, invoice, Ip17bPurpose, new(2026, 11, 29), cari: true, source: missingSource);
        var first = await SeedJournalAsync(run, invoice, Ip17bPurpose, new(2026, 11, 29), cari: false);
        var second = await SeedJournalAsync(run, invoice, Ip17bPurpose, new(2026, 11, 29), cari: false);
        var third = await SeedJournalAsync(run, invoice, Ip17bPurpose, new(2026, 11, 29), cari: false);
        var codes = new Dictionary<Guid, string?> { [party] = null };

        await using var export = new MikroExportScope(run, new SourceParties(new() { [missingSource] = party }), id => codes.GetValueOrDefault(id));
        await export.Service.SetOwnerAsync(new(Ip17bPurpose, "Erp", new(2026, 1, 1), "0", "SENTETIK sahip"), Key("k1c-owner"));
        var prepared = await export.Service.PrepareAsync(null, Key("k1c-prepare"));
        Assert.Equal(AccountingApiStatus.Ok, prepared.Status);
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyCodeMissing, await ReasonAsync(run, missing));

        // The queued row names its reason, who completes it, its Cari and its Cari line account; it is past position 1,000.
        var detail = (await export.Service.ReadRowDetailAsync(missing)).Resource!;
        Assert.Equal((AccountingMikroExportResolutionsV1.CounterpartyCode, party, AccountingMikroExportRulesV1.SalesPartyRole),
            (detail.Resolution, detail.Party!.PartyId, detail.Party.Role));
        Assert.Equal("120.01", Assert.Single(detail.Accounts).Code);
        Assert.Equal(1003, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.MikroExportRows WHERE CompanyId=@c AND Status=1", ("@c", CompanyA)));
        var firstPage = (await export.Service.ListRowDetailsAsync("Ready", 0)).Resource!;
        Assert.Equal(50, firstPage.NextOffset);
        Assert.DoesNotContain(firstPage.Items, x => x.Row.JournalId == missing);

        // Still missing: the re-evaluation keeps the reason and steps no version.
        var still = await export.Service.ReevaluateAsync(missing, new(detail.Row.Version), Key("k1c-still"));
        Assert.Equal(("Queued", detail.Row.Version), (still.Resource!.Status, still.Resource.Version));

        // The code is defined at the Cari card; the return re-evaluates the same row with its current version: Ready, one
        // version step, one command record and one audit event.
        codes[party] = "SENTETIK-C-K1C";
        var ready = await export.Service.ReevaluateAsync(missing, new(detail.Row.Version), Key("k1c-reevaluate"));
        Assert.Equal((AccountingApiStatus.Ok, "Ready", "2"), (ready.Status, ready.Resource!.Status, ready.Resource.Version));
        Assert.Equal((1, "-"), (await StatusAsync(run, missing), await ReasonAsync(run, missing)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId=@c AND EventType=N'accounting.mikro-export.row.reevaluated.v1' AND EntityId=@j",
            ("@c", CompanyA), ("@j", missing.ToString("D"))));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId=@c AND CommandName=@n", ("@c", CompanyA),
            ("@n", AccountingMikroExportCommandNamesV1.Reevaluate)));

        // The user selects three Ready rows; the third loses its eligibility after the selection (its Cari code is emptied
        // again at the source): the whole package is refused, nothing is written, and the refused row is named.
        codes[party] = null;
        var refused = await export.Service.CreateBatchAsync(new(Guid.NewGuid(),
            [new(first, "1"), new(second, "1"), new(missing, "2")]), Key("k1c-batch-refused"));
        Assert.Equal((AccountingApiStatus.Conflict, AccountingMikroExportCodesV1.RowNotReady, "rows[2].journalId"),
            (refused.Status, refused.Code, refused.Field));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.MikroExportBatches WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(1004, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.MikroExportRows WHERE CompanyId=@c AND Status=1", ("@c", CompanyA)));

        // A new selection of only the two chosen Ready rows makes the package; the third Ready row stays Ready.
        var batch = await export.Service.CreateBatchAsync(new(Guid.NewGuid(), [new(first, "1"), new(second, "1")]), Key("k1c-batch"));
        Assert.Equal(AccountingApiStatus.Created, batch.Status);
        Assert.Equal(new[] { first, second }.Order(), batch.Resource!.Document.Entries.Select(x => x.JournalId).Order());
        Assert.Equal(2, batch.Resource.EntryCount);
        Assert.Equal((2, 2, 1), (await StatusAsync(run, first), await StatusAsync(run, second), await StatusAsync(run, third)));
    }

    [SqlServerFact]
    public async Task Another_company_may_hold_the_same_mikro_number_in_the_same_year()
    {
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var invoice = await PostedInvoiceAsync(run, Request(CompanyA));
        var journal = await SeedJournalAsync(run, invoice, Ip17bPurpose, new(2026, 11, 20), cari: false);

        // Company B: a journal of the same date on its own period, its export row InMikro with "SENTETIK-SAME" in 2026.
        var foreignJournal = Guid.NewGuid();
        var foreignBatch = Guid.NewGuid();
        await run.ExecuteAsync($"""
            DECLARE @period uniqueidentifier = NEWID();
            INSERT INTO accounting.Periods (Id, CompanyId, StartsOn, EndsOn, Status, PreparedByUserId, PreparedAtUtc, ApprovedByUserId,
                ApprovedAtUtc, ClosedByUserId, ClosedAtUtc, Version, CreatedAtUtc, UpdatedAtUtc)
            SELECT @period, '{CompanyB:D}', p.StartsOn, p.EndsOn, p.Status, p.PreparedByUserId, p.PreparedAtUtc, p.ApprovedByUserId,
                p.ApprovedAtUtc, p.ClosedByUserId, p.ClosedAtUtc, p.Version, p.CreatedAtUtc, p.UpdatedAtUtc
            FROM accounting.Periods p WHERE p.CompanyId = '{CompanyA:D}'
                AND p.Id = (SELECT PeriodId FROM accounting.Journals WHERE CompanyId = '{CompanyA:D}' AND Id = '{journal:D}');
            INSERT INTO accounting.Journals (Id, CompanyId, Kind, SourceId, PostingPurpose, PostingRuleVersion, CurrencyId,
                TransactionDate, AccountingDate, ValueDate, RecordedAtUtc, LinkedJournalId, CorrectionId, PeriodId, StoredAtUtc,
                StoredBy, CorrelationId)
            SELECT '{foreignJournal:D}', '{CompanyB:D}', 1, NEWID(), PostingPurpose, PostingRuleVersion, CurrencyId, TransactionDate,
                AccountingDate, NULL, RecordedAtUtc, NULL, NULL, @period, StoredAtUtc, StoredBy, CorrelationId
            FROM accounting.Journals WHERE CompanyId = '{CompanyA:D}' AND Id = '{journal:D}';
            INSERT INTO accounting.MikroExportBatches (CompanyId, Id, ContractVersion, CanonicalJson, CanonicalSha256, EntryCount, CreatedBy,
                CreatedAtUtc, CorrelationId)
            VALUES ('{CompanyB:D}', '{foreignBatch:D}', N'accounting-mikro-export-canonical.v1', N'{EmptyJson}', REPLICATE('a', 64), 1, NEWID(),
                SYSDATETIMEOFFSET(), N'SENTETIK-k1c');
            INSERT INTO accounting.MikroExportRows (CompanyId, JournalId, SourceKind, JournalKind, LinkedJournalId, AccountingDate,
                AccountingYear, Status, QueueReason, BatchId, MikroVoucherNo, RejectionReason, Version, UpdatedBy, CreatedAtUtc, UpdatedAtUtc)
            VALUES ('{CompanyB:D}', '{foreignJournal:D}', N'{Ip17bPurpose}', 1, NULL, '2026-11-20', 2026, 3, NULL, '{foreignBatch:D}',
                N'SENTETIK-SAME', NULL, 3, NEWID(), SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
            """);

        await using var export = new MikroExportScope(run);
        await export.Service.SetOwnerAsync(new(Ip17bPurpose, "Erp", new(2026, 1, 1), "0", "SENTETIK sahip"), Key("k1c-owner"));
        await export.Service.PrepareAsync(null, Key("k1c-prepare"));
        await export.Service.CreateBatchAsync(new(Guid.NewGuid(), [new(journal, "1")]), Key("k1c-batch"));
        var written = await export.Service.RecordNumbersAsync(new([new(journal, "2", "SENTETIK-SAME")]), Key("k1c-number"));
        Assert.Equal(AccountingApiStatus.Ok, written.Status);
        // The service and the filtered unique index (CompanyId, AccountingYear, MikroVoucherNo) both accept it: one holder each.
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(DISTINCT CompanyId) FROM accounting.MikroExportRows WHERE AccountingYear=2026 AND MikroVoucherNo=N'SENTETIK-SAME'"));
    }

    [SqlServerFact]
    public async Task An_unnamed_source_kind_without_a_cari_role_line_waits_role_undetermined_and_goes_ready_once_the_package_names_it()
    {
        // İP-17 K1c (Sinan karar 2; NEEDS-SINAN #1189 7885362903 seçenek kartıyla uygulandı, #1189 kaydı açık).
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var invoice = await PostedInvoiceAsync(run, Request(CompanyA));
        var source = Guid.Parse("e0420000-0000-4000-8000-0000000017a1");
        var journal = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: false, source: source);
        await SeedNormalDraftAsync(run, journal, "sentetik-expense");
        string? kind = null;
        await using var export = MikroExportScope.WithKinds(run, id => id == source ? kind : null);
        await export.Service.SetOwnerAsync(new(Ip17bPurpose, "Erp", new(2026, 1, 1), "0", "SENTETIK sahip"), Key("k1c-role-owner"));
        await export.Service.PrepareAsync(null, Key("k1c-role-prepare"));

        // The database check holds the new typed reason; the row waits and the batch refuses it.
        Assert.Equal((5, AccountingMikroExportQueueReasonsV1.CounterpartyRoleUndetermined), (await StatusAsync(run, journal), await ReasonAsync(run, journal)));
        var detail = (await export.Service.ReadRowDetailAsync(journal)).Resource!;
        Assert.Equal(AccountingMikroExportResolutionsV1.AccountPlan, detail.Resolution);
        // İP-17 K1d (Sinan S7): the row detail names no kind while the package names none.
        Assert.Null(detail.Source.SourceKind);
        var refused = await export.Service.CreateBatchAsync(new(Guid.NewGuid(), [new(journal, detail.Row.Version)]), Key("k1c-role-batch"));
        Assert.Equal(AccountingMikroExportCodesV1.StateConflict, refused.Code);
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(
            new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.QueueMikroExportRoleUndetermined().DownOperations[0]).Sql;
        var down = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52675, down.Number);

        // The package names the source kind (an expense payment: no party contract) and the re-evaluation makes it Ready.
        kind = GoymenERP.Modules.Accounting.Application.NormalJournalSourceKindsV1.RecordedExpensePayment;
        var ready = await export.Service.ReevaluateAsync(journal, new(detail.Row.Version), Key("k1c-role-reevaluate"));
        Assert.Equal(("Ready", "2"), (ready.Resource!.Status, ready.Resource.Version));
        Assert.Equal((1, "-"), (await StatusAsync(run, journal), await ReasonAsync(run, journal)));
        Assert.Equal((GoymenERP.Modules.Accounting.Application.NormalJournalSourceKindsV1.RecordedExpensePayment, source),
            ((await export.Service.ReadRowDetailAsync(journal)).Resource!.Source.SourceKind,
                (await export.Service.ReadRowDetailAsync(journal)).Resource!.Source.SourceId));
        await run.ExecuteAsync(guard);
    }

    [SqlServerFact]
    public async Task A_named_expense_payment_with_a_rule_or_mapping_receivable_line_waits_unresolved_and_only_an_unnamed_line_goes_ready()
    {
        // İP-17 K1c (koordinatör 18.16; 14.50 kartı madde 2, R18-7; #1189 7885362903 açık): with the real Finance reader and
        // the source kind named an expense payment (no party contract), a line the journal's own rule or the approved mapping in
        // force at recording names receivable/payable is a Cari line, so the fiş waits counterparty_unresolved.
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var invoice = await PostedInvoiceAsync(run, Request(CompanyA));
        var byRule = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: false,
            source: Guid.Parse("e0420000-0000-4000-8000-0000000017e1"));
        await SeedNormalDraftAsync(run, byRule, AccountingPostingAccountMappingKeysV1.Receivable);
        var byMapping = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: true,
            source: Guid.Parse("e0420000-0000-4000-8000-0000000017e2"));
        await SeedNormalDraftAsync(run, byMapping, "sentetik-bank");
        var conflicted = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: false,
            source: Guid.Parse("e0420000-0000-4000-8000-0000000017e3"));
        await SeedNormalDraftAsync(run, conflicted, AccountingPostingAccountMappingKeysV1.Receivable);
        await run.ExecuteAsync($"""
            INSERT INTO accounting.NormalJournalDraftLines (CompanyId, DraftId, LineNumber, MappingKey, Side, AccountId, Amount)
            SELECT CompanyId, DraftId, 3, N'{AccountingPostingAccountMappingKeysV1.Payable}', Side, AccountId, Amount
            FROM accounting.NormalJournalDraftLines WHERE CompanyId = '{CompanyA:D}' AND DraftId = '{conflicted:D}' AND LineNumber = 2;
            """);
        // BİLİNEN SINIR (README, K1c "Açık kalanlar"; Sinan karar S27: no code change, the approved mapping holds every
        // 120/320 sub-account by process): the invoice's receivable account, recorded before any approved mapping
        // version was activated and named by no receivable/payable key in its rule, is only "an account" to the export.
        var unnamed = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: true,
            source: Guid.Parse("e0420000-0000-4000-8000-0000000017e4"));
        await run.ExecuteAsync($"""
            UPDATE accounting.Journals SET RecordedAtUtc = DATEADD(day, -1, (SELECT MIN(ActivatedAtUtc)
                FROM accounting.PostingAccountMappingVersions WHERE CompanyId = '{CompanyA:D}' AND ActivatedAtUtc IS NOT NULL))
            WHERE CompanyId = '{CompanyA:D}' AND Id = '{unnamed:D}';
            """);
        await SeedNormalDraftAsync(run, unnamed, "sentetik-bank");

        await using var export = MikroExportScope.WithKinds(run,
            _ => GoymenERP.Modules.Accounting.Application.NormalJournalSourceKindsV1.RecordedExpensePayment);
        await export.Service.SetOwnerAsync(new(Ip17bPurpose, "Erp", new(2026, 1, 1), "0", "SENTETIK sahip"), Key("k1c-named-owner"));
        await export.Service.PrepareAsync(null, Key("k1c-named-prepare"));

        foreach (var journal in new[] { byRule, byMapping, conflicted })
            Assert.Equal((5, AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved), (await StatusAsync(run, journal), await ReasonAsync(run, journal)));
        var refused = await export.Service.CreateBatchAsync(new(Guid.NewGuid(), [new(byRule, "1")]), Key("k1c-named-batch-refused"));
        Assert.Equal(AccountingMikroExportCodesV1.StateConflict, refused.Code);
        Assert.Equal((1, "-"), (await StatusAsync(run, unnamed), await ReasonAsync(run, unnamed)));
        var batch = await export.Service.CreateBatchAsync(new(Guid.NewGuid(), [new(unnamed, "1")]), Key("k1c-named-batch"));
        Assert.All(Assert.Single(batch.Resource!.Document.Entries).Lines, line => Assert.Null(line.CounterpartyMikroCode));
    }

    [SqlServerFact]
    public async Task The_host_built_mikro_store_names_the_active_packages_receipt_kind_through_its_real_catalog()
    {
        // K1d review P3: the store the host builds by DI takes the real approved-package kind catalog (an optional constructor
        // argument, so a dropped registration would silently name no kind). The run's active package binds the SENTETIK source
        // 30000000-…-0001 as a recorded manual receipt; a source the package does not bind names none.
        await using var run = await Run.StartAsync(true);
        await OpenVoucherPeriod(run);
        var invoice = await PostedInvoiceAsync(run, Request(CompanyA));
        var boundSource = Guid.Parse("30000000-0000-4000-8000-000000000001");
        var receipt = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: false, source: boundSource);
        var unbound = await SeedJournalAsync(run, invoice, Ip17bPurpose, DocumentDate, cari: false,
            source: Guid.Parse("e0420000-0000-4000-8000-0000000017d1"));
        await using (var export = new MikroExportScope(run))
        {
            await export.Service.SetOwnerAsync(new(Ip17bPurpose, "Erp", new(2026, 1, 1), "0", "SENTETIK sahip"), Key("k1d-di-owner"));
            await export.Service.PrepareAsync(null, Key("k1d-di-prepare"));
        }

        using var scope = run.Factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>().Set(CompanyA);
        var store = scope.ServiceProvider.GetRequiredService<IAccountingMikroExportStoreV1>();
        Assert.IsType<GoymenERP.Modules.Accounting.Infrastructure.Persistence.AccountingMikroExportStoreV1>(store);
        async Task<AccountingMikroExportSourceRefV1> SourceAsync(Guid journal) => Assert.Single((await store.ListRowDetailsAsync(
            null, journal, 0, includeParty: false, includeAccounts: false, _ => Task.CompletedTask)).Items).Source;

        Assert.Equal((NormalJournalSourceKindsV1.RecordedManualReceipt, boundSource),
            ((await SourceAsync(receipt)).SourceKind, (await SourceAsync(receipt)).SourceId));
        Assert.Null((await SourceAsync(unbound)).SourceKind);
    }

    private const string EmptyJson = "{}";

    // Ready export rows for SENTETIK filler journals dated before the K1c journals (their own rows, written next to the invoice).
    private static async Task SeedFillerRowsAsync(Run run, Guid invoice, int count)
    {
        await run.ExecuteAsync($"""
            DECLARE @debit uniqueidentifier = (SELECT TOP (1) AccountId FROM accounting.JournalLines
                WHERE CompanyId = '{CompanyA:D}' AND JournalId = '{invoice:D}' AND Credit > 0 ORDER BY LineNumber);
            DECLARE @credit uniqueidentifier = (SELECT TOP (1) AccountId FROM accounting.JournalLines
                WHERE CompanyId = '{CompanyA:D}' AND JournalId = '{invoice:D}' AND Credit > 0 ORDER BY LineNumber DESC);
            DECLARE @ids TABLE (Id uniqueidentifier PRIMARY KEY);
            INSERT INTO @ids SELECT TOP ({count}) NEWID() FROM sys.all_objects a CROSS JOIN sys.all_objects b;
            INSERT INTO accounting.Journals (Id, CompanyId, Kind, SourceId, PostingPurpose, PostingRuleVersion, CurrencyId,
                TransactionDate, AccountingDate, ValueDate, RecordedAtUtc, LinkedJournalId, CorrectionId, PeriodId, StoredAtUtc,
                StoredBy, CorrelationId)
            SELECT i.Id, j.CompanyId, 1, NEWID(), N'{Ip17bPurpose}', N'SENTETIK-rule', j.CurrencyId, '2026-11-02', '2026-11-02', NULL,
                SYSDATETIMEOFFSET(), NULL, NULL, j.PeriodId, SYSDATETIMEOFFSET(), N'SENTETIK', N'SENTETIK-k1c'
            FROM @ids i CROSS JOIN accounting.Journals j WHERE j.CompanyId = '{CompanyA:D}' AND j.Id = '{invoice:D}';
            INSERT INTO accounting.JournalLines (CompanyId, JournalId, LineNumber, AccountId, Debit, Credit)
            SELECT '{CompanyA:D}', Id, 1, @debit, 1, 0 FROM @ids UNION ALL SELECT '{CompanyA:D}', Id, 2, @credit, 0, 1 FROM @ids;
            INSERT INTO accounting.MikroExportRows (CompanyId, JournalId, SourceKind, JournalKind, LinkedJournalId, AccountingDate,
                AccountingYear, Status, QueueReason, BatchId, MikroVoucherNo, RejectionReason, Version, UpdatedBy, CreatedAtUtc, UpdatedAtUtc)
            SELECT '{CompanyA:D}', Id, N'{Ip17bPurpose}', 1, NULL, '2026-11-02', 2026, 1, NULL, NULL, NULL, NULL, 1, NEWID(),
                SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET() FROM @ids;
            """);
    }
}
