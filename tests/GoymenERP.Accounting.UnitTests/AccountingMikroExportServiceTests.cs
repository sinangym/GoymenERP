using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// İP-17 / K1: the Mikro export service and its real store over an in-memory Accounting context (the serializable SQL
/// transaction, check constraints and filtered unique index are proven by the SQL Server facts). Every journal, account,
/// Cari code and actor is SENTETIK.
/// </summary>
public sealed class AccountingMikroExportServiceTests
{
    private static readonly Guid CompanyA = Guid.Parse("a1710000-0000-4000-8000-00000000000a");
    private static readonly Guid CompanyB = Guid.Parse("a1710000-0000-4000-8000-00000000000b");
    private static readonly Guid Actor = Guid.Parse("a1710000-0000-4000-8000-0000000000ac");
    private static readonly Guid Receivable = Guid.Parse("a1710000-0000-4000-8000-000000000120");
    private static readonly Guid Revenue = Guid.Parse("a1710000-0000-4000-8000-000000000600");
    private static readonly Guid Unmapped = Guid.Parse("a1710000-0000-4000-8000-000000000999");
    private static readonly Guid Currency = Guid.Parse("a1710000-0000-4000-8000-0000000000cc");
    private static readonly Guid Party = Guid.Parse("a1710000-0000-4000-8000-0000000000aa");
    private static readonly DateOnly Date = new(2026, 12, 10);

    [Fact]
    public async Task A_sales_invoice_journal_goes_ready_in_file_and_in_mikro_with_one_command_record_and_audit_per_step()
    {
        var run = new Run();
        var journal = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-1");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);

        var prepared = await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        Assert.Equal(AccountingApiStatus.Ok, prepared.Status);
        Assert.Equal((1, 1, 0), (prepared.Resource!.Created, prepared.Resource.Ready, prepared.Resource.Queued));
        var row = await run.RowAsync(CompanyA, journal);
        Assert.Equal(("Ready", "1", "sales-invoice"), (row.Status, row.Version, row.SourceKind));

        var batchId = Guid.NewGuid();
        var batch = await run.Service(CompanyA).CreateBatchAsync(new(batchId, [new(journal, "1")]), Key("batch"));
        Assert.Equal(AccountingApiStatus.Created, batch.Status);
        var entry = Assert.Single(batch.Resource!.Document.Entries);
        Assert.Equal(("SENTETIK-INV-1", "Original"), (entry.SourceDocumentNo, entry.VoucherKind));
        Assert.Equal(["120.01", "600.01"], entry.Lines.Select(x => x.AccountCode));
        Assert.Equal("SENTETIK-C-001", entry.Lines[0].CounterpartyMikroCode);
        Assert.Equal(AccountingMikroExportRulesV1.Sha256(AccountingMikroExportRulesV1.CanonicalJson(batch.Resource.Document)),
            batch.Resource.CanonicalSha256);
        Assert.Equal(("InFile", "2"), ((await run.RowAsync(CompanyA, journal)).Status, (await run.RowAsync(CompanyA, journal)).Version));

        var recorded = await run.Service(CompanyA).RecordNumbersAsync(new([new(journal, "2", "SENTETIK-MAH-1")]), Key("number"));
        Assert.Equal(AccountingApiStatus.Ok, recorded.Status);
        var inMikro = Assert.Single(recorded.Resource!.Items);
        Assert.Equal(("InMikro", "SENTETIK-MAH-1", "3"), (inMikro.Status, inMikro.MikroVoucherNo, inMikro.Version));
        Assert.Equal(3, run.Audits.Count(x => x.EntityType == "Accounting.MikroExportRow"));
        Assert.Single(run.Audits, x => x.EntityType == "Accounting.MikroExportBatch");
        Assert.Equal(4, await run.CountAsync(CompanyA, db => db.Commands.CountAsync()));
    }

    [Fact]
    public async Task The_same_mikro_number_cannot_be_written_to_a_second_journal_and_the_refusal_replays_under_its_key()
    {
        var run = new Run();
        var first = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-1");
        var second = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-2");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(first, "1"), new(second, "1")]), Key("batch"));
        Assert.Equal(AccountingApiStatus.Ok,
            (await run.Service(CompanyA).RecordNumbersAsync(new([new(first, "2", "SENTETIK-MAH-1")]), Key("first"))).Status);

        var key = Key("second");
        var taken = await run.Service(CompanyA).RecordNumbersAsync(new([new(second, "2", "SENTETIK-MAH-1")]), key);
        Assert.Equal((AccountingApiStatus.Conflict, AccountingMikroExportCodesV1.NumberTaken), (taken.Status, taken.Code));
        Assert.Equal("items[0].mikroVoucherNo", taken.Field);
        var replay = await run.Service(CompanyA).RecordNumbersAsync(new([new(second, "2", "SENTETIK-MAH-1")]), key);
        Assert.True(replay.IsReplay);
        Assert.Equal(AccountingMikroExportCodesV1.NumberTaken, replay.Code);
        Assert.Equal("InFile", (await run.RowAsync(CompanyA, second)).Status);

        // A wrongly typed number is corrected only with a reason; the old number is free again and the audit keeps it.
        var corrected = await run.Service(CompanyA).CorrectNumberAsync(first, new("3", "SENTETIK-MAH-9", "SENTETIK yanlış no"), Key("fix"));
        Assert.Equal(("InMikro", "SENTETIK-MAH-9", "4"), (corrected.Resource!.Status, corrected.Resource.MikroVoucherNo, corrected.Resource.Version));
        var audit = Assert.Single(run.Audits, x => x.Operation == "CorrectMikroNumber");
        Assert.Equal("SENTETIK yanlış no", audit.Reason);
        Assert.Contains("SENTETIK-MAH-1", audit.BeforeJson, StringComparison.Ordinal);
        Assert.Equal(AccountingApiStatus.Ok,
            (await run.Service(CompanyA).RecordNumbersAsync(new([new(second, "2", "SENTETIK-MAH-1")]), Key("second-again"))).Status);
    }

    [Fact]
    public async Task An_undefined_owner_an_unmapped_account_and_an_empty_cari_code_each_queue_with_a_typed_reason()
    {
        var run = new Run();
        var noOwner = await run.SeedJournalAsync(CompanyA, "finance.cash-exchange", Receivable, Revenue);
        var unmapped = await run.SeedJournalAsync(CompanyA, "manufacturing-consumed-cost-difference", Unmapped, Revenue);
        var noCode = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-3");
        await run.SetOwnerAsync(CompanyA, "manufacturing-consumed-cost-difference");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        run.CariCode = null;

        var prepared = await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        Assert.Equal((3, 0, 3), (prepared.Resource!.Created, prepared.Resource.Ready, prepared.Resource.Queued));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OwnerUndefined, (await run.RowAsync(CompanyA, noOwner)).QueueReason);
        Assert.Equal(AccountingMikroExportQueueReasonsV1.AccountUnmapped, (await run.RowAsync(CompanyA, unmapped)).QueueReason);
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyCodeMissing, (await run.RowAsync(CompanyA, noCode)).QueueReason);
        var refused = await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(noCode, "1")]), Key("queued-batch"));
        Assert.Equal(AccountingMikroExportCodesV1.StateConflict, refused.Code);

        // The code is filled in Cari: preparing again re-evaluates the queued row to Ready (one version step).
        run.CariCode = "SENTETIK-C-002";
        var again = await run.Service(CompanyA).PrepareAsync(null, Key("prepare-again"));
        Assert.Equal(1, again.Resource!.Reevaluated);
        var row = await run.RowAsync(CompanyA, noCode);
        Assert.Equal(("Ready", null, "2"), (row.Status, row.QueueReason, row.Version));
    }

    [Fact]
    public async Task A_mikro_owned_kind_is_queued_and_never_reaches_a_batch()
    {
        var run = new Run();
        var journal = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-4");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice, "Mikro");
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OwnerIsMikro, (await run.RowAsync(CompanyA, journal)).QueueReason);
    }

    [Fact]
    public async Task A_reversal_journal_gets_its_own_row_and_the_original_row_stays()
    {
        var run = new Run();
        var original = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-5");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(original, "1")]), Key("batch"));
        await run.Service(CompanyA).RecordNumbersAsync(new([new(original, "2", "SENTETIK-MAH-5")]), Key("number"));
        var reversal = await run.SeedReversalAsync(CompanyA, original);

        await run.Service(CompanyA).PrepareAsync(null, Key("prepare-reversal"));
        var rows = (await run.Service(CompanyA).ListRowsAsync(null, 0)).Resource!.Items;
        Assert.Equal(2, rows.Count);
        Assert.Equal(("InMikro", "SENTETIK-MAH-5"), (rows.Single(x => x.JournalId == original).Status,
            rows.Single(x => x.JournalId == original).MikroVoucherNo));
        var reversed = rows.Single(x => x.JournalId == reversal);
        Assert.Equal(("Reversal", original, "Ready", "sales-invoice"), (reversed.JournalKind, reversed.LinkedJournalId, reversed.Status,
            reversed.SourceKind));
        var batch = await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(reversal, "1")]), Key("reversal-batch"));
        var entry = Assert.Single(batch.Resource!.Document.Entries);
        Assert.Equal(("Reversal", original, "SENTETIK-C-001"), (entry.VoucherKind, entry.LinkedJournalId, entry.Lines.Single(x => x.AccountCode == "120.01").CounterpartyMikroCode));
    }

    [Fact]
    public async Task A_rejected_row_keeps_its_reason_and_is_prepared_again_only_on_purpose()
    {
        var run = new Run();
        var journal = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-6");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(journal, "1")]), Key("batch"));
        var rejected = await run.Service(CompanyA).RejectAsync(journal, new("2", "SENTETIK Mikro içe almadı"), Key("reject"));
        Assert.Equal(("Rejected", "SENTETIK Mikro içe almadı"), (rejected.Resource!.Status, rejected.Resource.RejectionReason));
        Assert.Equal(AccountingMikroExportCodesV1.StateConflict,
            (await run.Service(CompanyA).RecordNumbersAsync(new([new(journal, "3", "SENTETIK-MAH-6")]), Key("late-number"))).Code);
        var again = await run.Service(CompanyA).ReprepareAsync(journal, new("3"), Key("reprepare"));
        Assert.Equal(("Ready", null, null, "4"), (again.Resource!.Status, again.Resource.BatchId, again.Resource.RejectionReason, again.Resource.Version));
    }

    [Fact]
    public async Task Rows_are_company_scoped_and_another_company_cannot_touch_them()
    {
        var run = new Run();
        var journal = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-7");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));

        Assert.Empty((await run.Service(CompanyB).ListRowsAsync(null, 0)).Resource!.Items);
        Assert.Empty((await run.Service(CompanyB).ListOwnersAsync()).Resource!.Items);
        var foreign = await run.Service(CompanyB).CreateBatchAsync(new(Guid.NewGuid(), [new(journal, "1")]), Key("foreign"));
        Assert.Equal(AccountingApiStatus.NotFound, foreign.Status);
        var prepared = await run.Service(CompanyB).PrepareAsync(null, Key("prepare-b"));
        Assert.Equal(0, prepared.Resource!.Created);
        Assert.Equal("Ready", (await run.RowAsync(CompanyA, journal)).Status);
    }

    [Fact]
    public async Task Without_a_company_wide_grant_nothing_is_read_or_written()
    {
        var run = new Run();
        var journal = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-8");
        run.Granted = false;
        Assert.Equal(AccountingApiStatus.Denied, (await run.Service(CompanyA).PrepareAsync(null, Key("prepare"))).Status);
        Assert.Equal(AccountingApiStatus.Denied, (await run.Service(CompanyA).ListRowsAsync(null, 0)).Status);
        run.Granted = true;
        run.CompanyWide = false;
        Assert.Equal(AccountingApiStatus.Denied, (await run.Service(CompanyA).PrepareAsync(null, Key("prepare-site"))).Status);
        Assert.Equal(0, await run.CountAsync(CompanyA, db => db.MikroExportRows.CountAsync()));
        Assert.Equal(0, await run.CountAsync(CompanyA, db => db.Commands.CountAsync()));
        Assert.NotEqual(Guid.Empty, journal);
    }

    [Fact]
    public async Task Authority_lost_inside_the_store_transaction_rolls_the_command_back()
    {
        var run = new Run();
        await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-9");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        // Calls: service fence, scope, pre-read fence, store start fence, then the fence inside the transaction is denied.
        run.DenyAfterCalls = run.AuthorityCalls + 4;
        Assert.Equal(AccountingApiStatus.Denied, (await run.Service(CompanyA).PrepareAsync(null, Key("prepare"))).Status);
        Assert.Equal(0, await run.CountAsync(CompanyA, db => db.MikroExportRows.CountAsync()));
    }

    [Fact]
    public async Task The_same_key_replays_the_first_answer_and_another_payload_under_it_is_an_idempotency_conflict()
    {
        var run = new Run();
        var journal = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-10");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        var key = Key("prepare");
        var first = await run.Service(CompanyA, "SENTETIK-corr-1").PrepareAsync(null, key);
        var replay = await run.Service(CompanyA, "SENTETIK-corr-2").PrepareAsync(null, key);
        Assert.True(replay.IsReplay);
        Assert.Equal("SENTETIK-corr-1", replay.OriginalCorrelationId);
        Assert.Equal(first.Resource, replay.Resource);
        Assert.Equal(1, await run.CountAsync(CompanyA, db => db.MikroExportRows.CountAsync()));

        var batchKey = Key("batch");
        Assert.Equal(AccountingApiStatus.Created,
            (await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(journal, "1")]), batchKey)).Status);
        var conflict = await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(journal, "1")]), batchKey);
        Assert.Equal((AccountingApiStatus.Conflict, AccountingApiCodes.IdempotencyConflict), (conflict.Status, conflict.Code));
        Assert.Equal(1, await run.CountAsync(CompanyA, db => db.MikroExportBatches.CountAsync()));
    }

    [Fact]
    public async Task A_stale_version_is_a_recorded_version_conflict_and_the_owner_table_needs_its_current_version()
    {
        var run = new Run();
        var journal = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-11");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        var key = Key("stale");
        var batchId = Guid.NewGuid();
        var stale = await run.Service(CompanyA).CreateBatchAsync(new(batchId, [new(journal, "7")]), key);
        Assert.Equal((AccountingApiStatus.Conflict, AccountingApiCodes.VersionConflict, 7L, 1L),
            (stale.Status, stale.Code, stale.ExpectedVersion, stale.CurrentVersion));
        var replayed = await run.Service(CompanyA).CreateBatchAsync(new(batchId, [new(journal, "7")]), key);
        Assert.True(replayed.IsReplay);
        Assert.Equal((AccountingApiCodes.VersionConflict, 7L, 1L), (replayed.Code, replayed.ExpectedVersion, replayed.CurrentVersion));

        var owner = await run.Service(CompanyA).SetOwnerAsync(new(AccountingMikroExportSourceKindsV1.SalesInvoice, "Mikro", Date,
            "0", "SENTETIK yeniden tanım"), Key("owner-stale"));
        Assert.Equal((AccountingApiCodes.VersionConflict, 0L, 1L), (owner.Code, owner.ExpectedVersion, owner.CurrentVersion));
        var changed = await run.Service(CompanyA).SetOwnerAsync(new(AccountingMikroExportSourceKindsV1.SalesInvoice, "Mikro", Date,
            "1", "SENTETIK Mikro'da tutulur"), Key("owner"));
        Assert.Equal(("Mikro", "2"), (changed.Resource!.Owner, changed.Resource.Version));
    }

    [Theory]
    [InlineData("", "Erp", "0", "SENTETIK", "sourceKind")]
    [InlineData("sales invoice", "Erp", "0", "SENTETIK", "sourceKind")]
    [InlineData("sales-invoice", "erp", "0", "SENTETIK", "owner")]
    [InlineData("sales-invoice", "Erp", "-1", "SENTETIK", "expectedVersion")]
    [InlineData("sales-invoice", "Erp", "0", " ", "reason")]
    public async Task A_malformed_owner_request_is_a_400_and_writes_nothing(string kind, string owner, string version, string reason,
        string field)
    {
        var run = new Run();
        var result = await run.Service(CompanyA).SetOwnerAsync(new(kind, owner, Date, version, reason), Key("bad"));
        Assert.Equal((AccountingApiStatus.Invalid, field), (result.Status, result.Field));
        Assert.Equal(0, await run.CountAsync(CompanyA, db => db.Commands.CountAsync()));
    }

    [Fact]
    public async Task An_unavailable_cari_code_source_is_a_503_and_writes_nothing()
    {
        var run = new Run();
        await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-12");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        run.PartySourceOutcome = AccountingMikroPartyCodeOutcomeV1.Unavailable;
        Assert.Equal(AccountingApiStatus.Unavailable, (await run.Service(CompanyA).PrepareAsync(null, Key("prepare"))).Status);
        Assert.Equal(0, await run.CountAsync(CompanyA, db => db.MikroExportRows.CountAsync()));
        run.PartySourceOutcome = AccountingMikroPartyCodeOutcomeV1.Denied;
        Assert.Equal(AccountingApiStatus.Denied, (await run.Service(CompanyA).PrepareAsync(null, Key("prepare-denied"))).Status);
    }

    [Fact]
    public async Task Preparing_follows_the_keyset_cursor_so_a_queued_row_behind_a_full_window_becomes_ready_and_the_sweep_ends()
    {
        var run = new Run { ReevaluationLimit = 1 };
        await run.SetOwnerAsync(CompanyA, "finance.cash-exchange", "Mikro");
        await run.SetOwnerAsync(CompanyA, "manufacturing-consumed-cost-difference");
        await run.SeedJournalAsync(CompanyA, "finance.cash-exchange", Receivable, Revenue, Guid.Parse("00000001-0000-4000-8000-000000000001"));
        await run.SeedJournalAsync(CompanyA, "finance.cash-exchange", Receivable, Revenue, Guid.Parse("00000002-0000-4000-8000-000000000002"));
        var behind = await run.SeedJournalAsync(CompanyA, "manufacturing-consumed-cost-difference", Unmapped, Revenue,
            Guid.Parse("00000003-0000-4000-8000-000000000003"));
        var first = await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        Assert.Equal((3, 3, false, null), (first.Resource!.Created, first.Resource.Queued, first.Resource.HasMore, first.Resource.NextAfterJournalId));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.AccountUnmapped, (await run.RowAsync(CompanyA, behind)).QueueReason);

        // The mapping is fixed; the two Mikro-owned rows stay queued for good and fill the one-row window in turn.
        run.MapUnmapped = true;
        Guid? cursor = null;
        var steps = new List<AccountingMikroExportPrepareResultV1>();
        do
        {
            var step = await run.Service(CompanyA).PrepareAsync(cursor, Key("sweep"));
            Assert.Equal(AccountingApiStatus.Ok, step.Status);
            steps.Add(step.Resource!);
            cursor = step.Resource!.NextAfterJournalId;
        }
        while (steps[^1].HasMore && steps.Count < 10);

        Assert.Equal(3, steps.Count);
        Assert.Equal([true, true, false], steps.Select(x => x.HasMore));
        Assert.Equal([0, 0, 1], steps.Select(x => x.Reevaluated));
        Assert.Equal(("Ready", null, "2"), ((await run.RowAsync(CompanyA, behind)).Status, (await run.RowAsync(CompanyA, behind)).QueueReason,
            (await run.RowAsync(CompanyA, behind)).Version));

        // The cursor is part of the request: the same key with another cursor is an idempotency conflict; an empty one is a 400.
        var key = Key("cursor");
        Assert.Equal(AccountingApiStatus.Ok, (await run.Service(CompanyA).PrepareAsync(behind, key)).Status);
        Assert.Equal(AccountingApiCodes.IdempotencyConflict, (await run.Service(CompanyA).PrepareAsync(null, key)).Code);
        var empty = await run.Service(CompanyA).PrepareAsync(Guid.Empty, Key("empty"));
        Assert.Equal((AccountingApiStatus.Invalid, "afterJournalId"), (empty.Status, empty.Field));
    }

    [Fact]
    public async Task More_parties_than_one_cari_read_carries_are_read_in_parts_and_never_denied()
    {
        var run = new Run { PartyReadLimit = 1 };
        var first = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-13", Guid.Parse("a1710000-0000-4000-8000-0000000000a1"));
        var second = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-14", Guid.Parse("a1710000-0000-4000-8000-0000000000a2"));
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);

        var prepared = await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        Assert.Equal(AccountingApiStatus.Ok, prepared.Status);
        Assert.Equal((2, 2), (prepared.Resource!.Created, prepared.Resource.Ready));
        Assert.Equal(1, run.LargestPartyRead);
        Assert.Equal(AccountingApiStatus.Created, (await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(),
            [new(first, "1"), new(second, "1")]), Key("batch"))).Status);
        Assert.Equal(1, run.LargestPartyRead);
    }

    [Fact]
    public async Task A_reversal_of_a_correction_walks_back_to_the_original_invoice_voucher()
    {
        var run = new Run();
        var original = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-15");
        var correction = await run.SeedLinkedAsync(CompanyA, original, JournalKind.Correction);
        var reversal = await run.SeedLinkedAsync(CompanyA, correction, JournalKind.Reversal);
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);

        var prepared = await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        Assert.Equal((3, 3), (prepared.Resource!.Created, prepared.Resource.Ready));
        var row = await run.RowAsync(CompanyA, reversal);
        Assert.Equal(("Reversal", correction, "sales-invoice"), (row.JournalKind, row.LinkedJournalId, row.SourceKind));
        var batch = await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(reversal, "1")]), Key("batch"));
        var entry = Assert.Single(batch.Resource!.Document.Entries);
        Assert.Equal(("SENTETIK-INV-15", "SENTETIK-C-001"),
            (entry.SourceDocumentNo, entry.Lines.Single(x => x.AccountCode == "120.01").CounterpartyMikroCode));
    }

    [Fact]
    public async Task A_racing_request_under_the_same_key_answers_the_winners_result()
    {
        var run = new Run();
        await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-16");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        var key = Key("race");
        AccountingApiResult<AccountingMikroExportPrepareResultV1>? winner = null;
        run.RaceBeforeSave = async () => winner = await run.Service(CompanyA, "SENTETIK-corr-winner").PrepareAsync(null, key);

        var loser = await run.Service(CompanyA, "SENTETIK-corr-loser").PrepareAsync(null, key);
        Assert.Equal(AccountingApiStatus.Ok, winner!.Status);
        Assert.Equal((AccountingApiStatus.Ok, true, "SENTETIK-corr-winner"), (loser.Status, loser.IsReplay, loser.OriginalCorrelationId));
        Assert.Equal(winner.Resource, loser.Resource);
        Assert.Equal(1, await run.CountAsync(CompanyA, db => db.MikroExportRows.CountAsync()));

        // Without a recorded winner the loser is a plain concurrent change.
        run.RaceBeforeSave = () => Task.CompletedTask;
        var lost = await run.Service(CompanyA).PrepareAsync(null, Key("lost"));
        Assert.Equal((AccountingApiStatus.Conflict, AccountingStoreCodes.ConcurrentChange), (lost.Status, lost.Code));
    }

    [Fact]
    public async Task The_owner_list_shows_the_source_kinds_seen_on_export_rows_next_to_the_owner_rows()
    {
        var run = new Run();
        await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-17");
        await run.SeedJournalAsync(CompanyA, "finance.cash-exchange", Receivable, Revenue);
        await run.SetOwnerAsync(CompanyA, "sales-invoce");
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));

        var owners = (await run.Service(CompanyA).ListOwnersAsync()).Resource!;
        Assert.Equal(["sales-invoce"], owners.Items.Select(x => x.SourceKind));
        Assert.Equal(["finance.cash-exchange", "sales-invoice"], owners.ObservedSourceKinds);
        Assert.Empty((await run.Service(CompanyB).ListOwnersAsync()).Resource!.ObservedSourceKinds);
    }

    private static string Key(string purpose) => $"SENTETIK-ip17-{purpose}-{Guid.NewGuid():N}";

    private sealed class Run
    {
        private readonly InMemoryDatabaseRoot root = new();
        private readonly string database = "ip17-" + Guid.NewGuid().ToString("N");

        public string? CariCode { get; set; } = "SENTETIK-C-001";
        public int ReevaluationLimit { get; init; } = AccountingMikroExportRulesV1.ReevaluationWindow;
        public int PartyReadLimit { get; init; } = AccountingMikroExportRulesV1.MaximumPartyCodeRead;
        public int LargestPartyRead { get; set; }
        public bool MapUnmapped { get; set; }
        public Func<Task>? RaceBeforeSave { get; set; }
        public bool Granted { get; set; } = true;
        public bool CompanyWide { get; set; } = true;
        public int AuthorityCalls { get; set; }
        public int DenyAfterCalls { get; set; } = int.MaxValue;
        public AccountingMikroPartyCodeOutcomeV1 PartySourceOutcome { get; set; } = AccountingMikroPartyCodeOutcomeV1.Found;
        public List<AuditEventDraft> Audits { get; } = [];

        public AccountingMikroExportServiceV1 Service(Guid company, string correlationId = "SENTETIK-correlation")
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            var context = Context(companyContext);
            var store = new AccountingMikroExportStoreV1(context, companyContext, new Plan(companyContext, this), new PartyCodes(this),
                new Collector(Audits), TimeProvider.System) { ReevaluationLimit = ReevaluationLimit, PartyReadLimit = PartyReadLimit };
            var correlation = new CorrelationContext();
            correlation.Set(correlationId, null, "UnitTest", null, null);
            return new AccountingMikroExportServiceV1(store, new Authority(this), companyContext, new User(company), correlation);
        }

        public async Task SetOwnerAsync(Guid company, string kind, string owner = "Erp")
        {
            var result = await Service(company).SetOwnerAsync(new(kind, owner, new(2026, 1, 1), "0", "SENTETIK sahip"), Key("owner"));
            Assert.Equal(AccountingApiStatus.Ok, result.Status);
        }

        public async Task<AccountingMikroExportRowViewV1> RowAsync(Guid company, Guid journal) =>
            Assert.Single((await Service(company).ListRowsAsync(null, 0)).Resource!.Items, x => x.JournalId == journal);

        public async Task<int> CountAsync(Guid company, Func<AccountingDbContext, Task<int>> count)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            await using var context = Context(companyContext);
            return await count(context);
        }

        public Task<Guid> SeedJournalAsync(Guid company, string purpose, Guid debit, Guid credit, Guid? id = null) =>
            SeedAsync(company, purpose, debit, credit, null, id);

        public async Task<Guid> SeedInvoiceJournalAsync(Guid company, string invoiceNo, Guid? party = null)
        {
            var journal = Guid.NewGuid();
            await SeedAsync(company, AccountingSourceDocumentPostingPurposesV1.InvoiceSource, Receivable, Revenue, null, journal);
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            await using var context = Context(companyContext);
            context.SourceDocumentVoucherDrafts.Add(new AccountingSourceDocumentVoucherDraftRow
            {
                CompanyId = company, Id = journal, DocumentKind = AccountingSourceDocumentKindsV1.SalesInvoice,
                SourceDocumentId = Guid.NewGuid(), InvoiceId = Guid.NewGuid(), FinalizedVersion = 1, SourceActorId = Guid.NewGuid(),
                PartyId = party ?? Party, CurrencyId = Currency, DocumentDate = Date, MappingVersion = 1, Status = 2, JournalId = journal,
                OfficialInvoiceNo = invoiceNo, Version = 2, RowVersion = [1], CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            context.SourceDocumentVoucherDraftLines.AddRange(
                new AccountingSourceDocumentVoucherDraftLineRow { CompanyId = company, DraftId = journal, LineNumber = 1,
                    MappingKey = AccountingPostingAccountMappingKeysV1.Receivable, Side = 1, AccountId = Receivable, Amount = 1440 },
                new AccountingSourceDocumentVoucherDraftLineRow { CompanyId = company, DraftId = journal, LineNumber = 2,
                    MappingKey = AccountingPostingAccountMappingKeysV1.Revenue, Side = 2, AccountId = Revenue, Amount = 1440 });
            await context.SaveChangesAsync();
            return journal;
        }

        public Task<Guid> SeedReversalAsync(Guid company, Guid original) =>
            SeedAsync(company, AccountingSourceDocumentPostingPurposesV1.InvoiceSource, Revenue, Receivable, original, null);

        public Task<Guid> SeedLinkedAsync(Guid company, Guid linked, JournalKind kind) => kind == JournalKind.Reversal
            ? SeedAsync(company, AccountingSourceDocumentPostingPurposesV1.InvoiceSource, Revenue, Receivable, linked, null, kind)
            : SeedAsync(company, AccountingSourceDocumentPostingPurposesV1.InvoiceSource, Receivable, Revenue, linked, null, kind);

        private async Task<Guid> SeedAsync(Guid company, string purpose, Guid debit, Guid credit, Guid? linked, Guid? id,
            JournalKind? kind = null)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            await using var context = Context(companyContext);
            var journal = id ?? Guid.NewGuid();
            context.Journals.Add(new JournalRow
            {
                Id = journal, CompanyId = company,
                Kind = (int)(kind ?? (linked is null ? JournalKind.Original : JournalKind.Reversal)),
                SourceId = Guid.NewGuid(), PostingPurpose = purpose, PostingRuleVersion = "SENTETIK-rule", CurrencyId = Currency,
                TransactionDate = Date, AccountingDate = Date, RecordedAtUtc = DateTimeOffset.UtcNow, LinkedJournalId = linked,
                PeriodId = Guid.NewGuid(), StoredAtUtc = DateTimeOffset.UtcNow, StoredBy = "SENTETIK", CorrelationId = "SENTETIK",
            });
            context.JournalLines.AddRange(
                new JournalLineRow { CompanyId = company, JournalId = journal, LineNumber = 1, AccountId = debit, Debit = 1440 },
                new JournalLineRow { CompanyId = company, JournalId = journal, LineNumber = 2, AccountId = credit, Credit = 1440 });
            await context.SaveChangesAsync();
            return journal;
        }

        private AccountingDbContext Context(CompanyContext companyContext) => new(new DbContextOptionsBuilder<AccountingDbContext>()
            .UseInMemoryDatabase(database, root)
            .AddInterceptors(new Race(this))
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning,
                CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options, companyContext);

        // A same-key race: the first save that sees RaceBeforeSave runs it (the winner, saved first) and then loses its own
        // save the way SQL Server reports a lost race.
        private sealed class Race(Run run) : SaveChangesInterceptor
        {
            public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
                InterceptionResult<int> result, CancellationToken cancellationToken = default)
            {
                if (run.RaceBeforeSave is { } race && eventData.Context!.ChangeTracker.Entries<AccountingCommandRow>().Any())
                {
                    run.RaceBeforeSave = null;
                    await race();
                    throw new DbUpdateConcurrencyException("SENTETIK lost race");
                }

                return result;
            }
        }

        private sealed class Plan(ICompanyContext company, Run run) : IActiveAccountPlanReaderV1
        {
            public Task<ApprovedAccountingSourceCatalogRecordV1?> ReadActiveAsync(CancellationToken cancellationToken = default)
            {
                var id = company.CompanyId;
                var at = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
                var sha = new string('a', 64);
                var mirror = new AccountPlanMirrorV1(id, "SENTETIK-plan", sha, Actor, at,
                    [new(new AccountRef(id, Receivable), "120.01", "SENTETIK alıcılar"), new(new AccountRef(id, Revenue), "600.01", "SENTETIK satışlar"),
                        .. run.MapUnmapped ? [new AccountPlanMirrorRowV1(new AccountRef(id, Unmapped), "999.01", "SENTETIK eşlendi")] : Array.Empty<AccountPlanMirrorRowV1>()]);
                return Task.FromResult<ApprovedAccountingSourceCatalogRecordV1?>(new(Guid.NewGuid(), id,
                    ApprovedAccountingSourceCatalogStatusV1.Active, 1, 1, "SENTETIK", "SENTETIK-plan", sha, sha, Actor, at, Actor, at,
                    new ApprovedAccountingSourcePackageV1(mirror, [])));
            }
        }

        private sealed class PartyCodes(Run run) : IAccountingMikroPartyCodeSourceV1
        {
            public Task<AccountingMikroPartyCodeAnswerV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> partyIds,
                CancellationToken cancellationToken = default)
            {
                run.LargestPartyRead = Math.Max(run.LargestPartyRead, partyIds.Count);
                return Task.FromResult(new AccountingMikroPartyCodeAnswerV1(
                    run.PartySourceOutcome, run.PartySourceOutcome == AccountingMikroPartyCodeOutcomeV1.Found
                        ? [.. partyIds.Select(id => new AccountingMikroPartyCodeV1(id, run.CariCode, null))]
                        : []));
            }
        }

        private sealed class Authority(Run run) : IErpAuthorityRevalidationService
        {
            public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
                CancellationToken cancellationToken = default)
            {
                run.AuthorityCalls++;
                Assert.Contains(permission, AccountingMikroExportPermissionNamesV1.All);
                var granted = run.Granted && run.AuthorityCalls <= run.DenyAfterCalls;
                return Task.FromResult(granted
                    ? new PermissionScope(true, run.CompanyWide, new HashSet<string>(["SENTETIK-MUH"]), new HashSet<Guid>(),
                        new HashSet<Guid>(), new HashSet<Guid>())
                    : PermissionScope.Denied);
            }
        }

        private sealed class User(Guid company) : ICurrentUser
        {
            public bool IsAuthenticated => true;
            public string UserId => Actor.ToString("D");
            public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
            public bool CanAccessCompany(Guid companyId) => companyId == company;
        }

        private sealed class Collector(List<AuditEventDraft> audits) : IAuditEventCollector
        {
            public void Enqueue(AuditEventDraft auditEvent) => audits.Add(auditEvent);
        }
    }
}
