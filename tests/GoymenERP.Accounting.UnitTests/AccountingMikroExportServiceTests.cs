using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Infrastructure;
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
    private static readonly Guid ReceivableSub = Guid.Parse("a1710000-0000-4000-8000-000000001202");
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
        Assert.Equal((3, 1), (prepared.Resource!.Created, prepared.Resource.Ready));
        var row = await run.RowAsync(CompanyA, reversal);
        Assert.Equal(("Reversal", correction, "sales-invoice", AccountingMikroExportQueueReasonsV1.OriginalNotInMikro),
            (row.JournalKind, row.LinkedJournalId, row.SourceKind, row.QueueReason));
        // İP-17 K1b: each link waits for the journal it is linked to, so the chain reaches Mikro in order.
        await run.ToMikroAsync(CompanyA, original, "1", "SENTETIK-MAH-15");
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare-correction"));
        Assert.Equal(("Ready", AccountingMikroExportQueueReasonsV1.OriginalNotInMikro),
            ((await run.RowAsync(CompanyA, correction)).Status, (await run.RowAsync(CompanyA, reversal)).QueueReason));
        await run.ToMikroAsync(CompanyA, correction, "2", "SENTETIK-MAH-16");
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare-reversal"));
        Assert.Equal("Ready", (await run.RowAsync(CompanyA, reversal)).Status);
        var batch = await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(reversal, "2")]), Key("batch"));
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

    [Fact]
    public async Task An_owner_change_from_erp_to_mikro_leaves_earlier_journals_going_from_the_erp_and_later_ones_in_mikro()
    {
        var run = new Run();
        var before = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-20", date: new(2026, 11, 20));
        var after = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-21", date: new(2026, 12, 10));
        var tooEarly = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-22", date: new(2025, 12, 31));
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        Assert.Equal("Ready", (await run.RowAsync(CompanyA, before)).Status);

        // #1189 7884027915 item 1: the owner becomes Mikro from 1 Dec; the November journal, not yet exported, keeps the ERP.
        var changed = await run.Service(CompanyA).SetOwnerAsync(new(AccountingMikroExportSourceKindsV1.SalesInvoice, "Mikro",
            new(2026, 12, 1), "1", "SENTETIK Aralık'tan Mikro"), Key("owner-mikro"));
        Assert.Equal(("Mikro", "2"), (changed.Resource!.Owner, changed.Resource.Version));
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare-again"));
        Assert.Equal(("Ready", null), ((await run.RowAsync(CompanyA, before)).Status, (await run.RowAsync(CompanyA, before)).QueueReason));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OwnerIsMikro, (await run.RowAsync(CompanyA, after)).QueueReason);
        // The ERP owner's own effectiveFrom (1 Jan 2026) still holds: an earlier journal has no owner in force.
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OwnerNotEffective, (await run.RowAsync(CompanyA, tooEarly)).QueueReason);
        Assert.Equal(AccountingApiStatus.Created, (await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(before, "1")]),
            Key("batch"))).Status);

        var owners = (await run.Service(CompanyA).ListOwnersAsync()).Resource!;
        Assert.Equal([("Erp", "1"), ("Mikro", "2")], owners.History.Select(x => (x.Owner, x.Version)));
        Assert.Equal(("Mikro", "2"), (Assert.Single(owners.Items).Owner, owners.Items[0].Version));
    }

    [Fact]
    public async Task A_reversal_waits_until_its_original_is_in_mikro_and_the_batch_evaluates_it_again()
    {
        var run = new Run();
        var original = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-23");
        var reversal = await run.SeedReversalAsync(CompanyA, original);
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        Assert.Equal(("Queued", AccountingMikroExportQueueReasonsV1.OriginalNotInMikro),
            ((await run.RowAsync(CompanyA, reversal)).Status, (await run.RowAsync(CompanyA, reversal)).QueueReason));
        Assert.Equal(AccountingMikroExportCodesV1.StateConflict, (await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(),
            [new(original, "1"), new(reversal, "1")]), Key("both"))).Code);

        // The original in a file is not yet in Mikro: the reversal still waits.
        await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(original, "1")]), Key("original-batch"));
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare-in-file"));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OriginalNotInMikro, (await run.RowAsync(CompanyA, reversal)).QueueReason);

        // A row forced to Ready behind the rule's back is refused when the batch evaluates it again.
        await run.ForceReadyAsync(CompanyA, reversal);
        var forced = await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(reversal, "2")]), Key("forced"));
        Assert.Equal((AccountingApiStatus.Conflict, AccountingMikroExportCodesV1.RowNotReady), (forced.Status, forced.Code));

        await run.Service(CompanyA).RecordNumbersAsync(new([new(original, "2", "SENTETIK-MAH-23")]), Key("number"));
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare-in-mikro"));
        Assert.Equal(AccountingApiStatus.Created, (await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(),
            [new(reversal, "2")]), Key("reversal-batch"))).Status);
    }

    [Fact]
    public async Task A_non_invoice_journal_takes_the_cari_code_from_its_source_documents_party_and_waits_when_it_cannot()
    {
        var run = new Run();
        run.SeedCariAccount(CompanyA, Receivable, AccountingPostingAccountMappingKeysV1.Receivable);
        var receiptSource = Guid.Parse("a1710000-0000-4000-8000-0000000005a1");
        var unknownSource = Guid.Parse("a1710000-0000-4000-8000-0000000005a2");
        run.SourceParties[receiptSource] = Party;
        var receipt = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, Receivable, source: receiptSource);
        var unknown = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, Receivable, source: unknownSource);
        var noCari = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, Revenue);
        await run.SetOwnerAsync(CompanyA, "finance-receipt");

        var prepared = await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        Assert.Equal((3, 2, 1), (prepared.Resource!.Created, prepared.Resource.Ready, prepared.Resource.Queued));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved, (await run.RowAsync(CompanyA, unknown)).QueueReason);
        Assert.Equal("Ready", (await run.RowAsync(CompanyA, noCari)).Status);
        var batch = await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(receipt, "1")]), Key("batch"));
        var entry = Assert.Single(batch.Resource!.Document.Entries);
        Assert.Equal("SENTETIK-C-001", entry.Lines.Single(x => x.AccountCode == "120.01").CounterpartyMikroCode);
        Assert.Null(entry.Lines.Single(x => x.AccountCode == "600.01").CounterpartyMikroCode);
        Assert.Equal([receiptSource, unknownSource], run.SourceReads.Distinct().Order());

        // The party is known but its Cari has no Mikro code: the row waits as counterparty_code_missing.
        var empty = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, Receivable, source: receiptSource);
        run.CariCode = null;
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare-empty"));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyCodeMissing, (await run.RowAsync(CompanyA, empty)).QueueReason);

        // A denied source read refuses the step; nothing is written.
        run.SourceOutcome = AccountingMikroPartyCodeOutcomeV1.Denied;
        await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, Receivable, source: Guid.NewGuid());
        Assert.Equal(AccountingApiStatus.Denied, (await run.Service(CompanyA).PrepareAsync(null, Key("prepare-denied"))).Status);
    }

    [Fact]
    public async Task One_mikro_number_is_unique_within_a_year_and_may_be_used_again_in_another_year()
    {
        var run = new Run();
        var december = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-24", date: new(2026, 12, 31));
        var january = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-25", date: new(2027, 1, 2));
        var decemberTwo = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-26", date: new(2026, 12, 30));
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(december, "1"), new(january, "1"), new(decemberTwo, "1")]),
            Key("batch"));

        var sameYear = await run.Service(CompanyA).RecordNumbersAsync(new([new(december, "2", "1"), new(decemberTwo, "2", "1")]), Key("same"));
        Assert.Equal((AccountingApiStatus.Conflict, AccountingMikroExportCodesV1.NumberTaken, "items[1].mikroVoucherNo"),
            (sameYear.Status, sameYear.Code, sameYear.Field));
        Assert.Equal(("InFile", "InFile"), ((await run.RowAsync(CompanyA, december)).Status, (await run.RowAsync(CompanyA, decemberTwo)).Status));
        var twoYears = await run.Service(CompanyA).RecordNumbersAsync(new([new(december, "2", "1"), new(january, "2", "1")]), Key("years"));
        Assert.Equal(AccountingApiStatus.Ok, twoYears.Status);
        var taken = await run.Service(CompanyA).RecordNumbersAsync(new([new(decemberTwo, "2", "1")]), Key("taken"));
        Assert.Equal(AccountingMikroExportCodesV1.NumberTaken, taken.Code);
        // A correction is year-scoped too: 2027 holds "2", so the 2026 journal may take "2"; then 2026's "2" is taken.
        Assert.Equal(AccountingApiStatus.Ok,
            (await run.Service(CompanyA).CorrectNumberAsync(january, new("3", "2", "SENTETIK düzeltme"), Key("fix"))).Status);
        Assert.Equal(AccountingApiStatus.Ok,
            (await run.Service(CompanyA).CorrectNumberAsync(december, new("3", "2", "SENTETIK başka yıl"), Key("fix-dec"))).Status);
        Assert.Equal(AccountingMikroExportCodesV1.NumberTaken,
            (await run.Service(CompanyA).RecordNumbersAsync(new([new(decemberTwo, "2", "2")]), Key("taken-2"))).Code);
    }

    [Fact]
    public async Task The_number_year_is_the_accounting_dates_year_not_the_document_date()
    {
        var run = new Run();
        // Document (transaction) date 31 Dec 2026, accounting date 2 Jan 2027: the number belongs to 2027.
        var lateBooked = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-27", date: new(2027, 1, 2), transactionDate: new(2026, 12, 31));
        var january = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-28", date: new(2027, 1, 5));
        var december = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-29", date: new(2026, 12, 31));
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(lateBooked, "1"), new(january, "1"), new(december, "1")]),
            Key("batch"));
        Assert.Equal(AccountingApiStatus.Ok,
            (await run.Service(CompanyA).RecordNumbersAsync(new([new(lateBooked, "2", "7"), new(december, "2", "7")]), Key("ok"))).Status);
        var taken = await run.Service(CompanyA).RecordNumbersAsync(new([new(january, "2", "7")]), Key("taken"));
        Assert.Equal(AccountingMikroExportCodesV1.NumberTaken, taken.Code);
        Assert.Equal(2027, await run.CountAsync(CompanyA, db => db.MikroExportRows.Where(x => x.JournalId == lateBooked)
            .Select(x => x.AccountingYear).SingleAsync()));
    }

    [Fact]
    public async Task A_prepared_unapproved_mapping_draft_cannot_turn_a_cash_line_into_a_cari_line()
    {
        var run = new Run();
        // B P2-1: a Prepared (not activated by another person) version maps the "cash" account (Revenue here) as receivable.
        run.SeedCariAccount(CompanyA, Revenue, AccountingPostingAccountMappingKeysV1.Receivable, AccountingPostingAccountMappingStatusV1.Prepared);
        var journal = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, Revenue);
        await run.SetOwnerAsync(CompanyA, "finance-receipt");
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        Assert.Equal(("Ready", null), ((await run.RowAsync(CompanyA, journal)).Status, (await run.RowAsync(CompanyA, journal)).QueueReason));
        Assert.Empty(run.SourceReads);

        // Once a version with it is approved (Superseded later counts too), the line is a Cari line.
        run.SeedCariAccount(CompanyA, Revenue, AccountingPostingAccountMappingKeysV1.Receivable, AccountingPostingAccountMappingStatusV1.Superseded, 2);
        var approved = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, Revenue);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare-approved"));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved, (await run.RowAsync(CompanyA, approved)).QueueReason);
    }

    [Fact]
    public async Task A_receipts_own_rule_names_its_cari_line_even_on_an_account_the_invoice_mapping_does_not_know()
    {
        var run = new Run();
        var source = Guid.Parse("a1710000-0000-4000-8000-0000000005b1");
        var bare = Guid.Parse("a1710000-0000-4000-8000-0000000005b2");
        run.SourceParties[source] = Party;
        run.SourceParties[bare] = Party;
        // A P3-1: the receipt rule uses 120.02 under the receivable key; the invoice mapping knows only 120.01 (or nothing).
        var receipt = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, ReceivableSub, source: source);
        run.SeedNormalDraft(CompanyA, receipt, (Revenue, "cash"), (ReceivableSub, AccountingPostingAccountMappingKeysV1.Receivable));
        // A receipt whose rule names no Cari line, while its source has a Cari: it waits instead of going out codeless.
        var noRole = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, ReceivableSub, source: bare);
        run.SeedNormalDraft(CompanyA, noRole, (Revenue, "cash"), (ReceivableSub, "customer"));
        await run.SetOwnerAsync(CompanyA, "finance-receipt");

        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        Assert.Equal("Ready", (await run.RowAsync(CompanyA, receipt)).Status);
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved, (await run.RowAsync(CompanyA, noRole)).QueueReason);
        var batch = await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(receipt, "1")]), Key("batch"));
        var entry = Assert.Single(batch.Resource!.Document.Entries);
        Assert.Equal("SENTETIK-C-001", entry.Lines.Single(x => x.AccountCode == "120.02").CounterpartyMikroCode);
        Assert.Null(entry.Lines.Single(x => x.AccountCode == "600.01").CounterpartyMikroCode);
    }

    [Fact]
    public async Task With_the_real_finance_reader_a_denied_receipt_read_is_a_403_an_unavailable_one_a_503_and_nothing_is_written()
    {
        var run = new Run();
        run.SeedCariAccount(CompanyA, Receivable, AccountingPostingAccountMappingKeysV1.Receivable);
        var source = Guid.Parse("a1710000-0000-4000-8000-0000000005c1");
        var journal = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, Receivable, source: source);
        await run.SetOwnerAsync(CompanyA, "finance-receipt");
        FinanceMikroSourcePartyReaderV1 Real(Func<Guid, GoymenERP.Modules.Finance.Contracts.ReadResult<GoymenERP.Modules.Finance.Contracts.SourceDetail>> answer) =>
            FinanceMikroSourcePartyReaderTests.Reader(new FinanceMikroSourcePartyReaderTests.Receipts { Answer = answer }, companyId: CompanyA,
                user: new FinanceMikroSourcePartyReaderTests.User(CompanyA) { Id = Actor.ToString("D") });

        run.SourceReader = Real(_ => new(GoymenERP.Modules.Finance.Contracts.ReadOutcome.Denied, null));
        Assert.Equal(AccountingApiStatus.Denied, (await run.Service(CompanyA).PrepareAsync(null, Key("denied"))).Status);
        run.SourceReader = Real(_ => new(GoymenERP.Modules.Finance.Contracts.ReadOutcome.Unavailable, null));
        Assert.Equal(AccountingApiStatus.Unavailable, (await run.Service(CompanyA).PrepareAsync(null, Key("unavailable"))).Status);
        run.SourceReader = Real(_ => throw new InvalidOperationException("SENTETIK Finance down"));
        Assert.Equal(AccountingApiStatus.Unavailable, (await run.Service(CompanyA).PrepareAsync(null, Key("failing"))).Status);
        // A receipt answered for another company is refused (503), never read as "code missing".
        run.SourceReader = Real(id => FinanceMikroSourcePartyReaderTests.Found(id, CompanyB, Party));
        Assert.Equal(AccountingApiStatus.Unavailable, (await run.Service(CompanyA).PrepareAsync(null, Key("foreign"))).Status);
        Assert.Equal(0, await run.CountAsync(CompanyA, db => db.MikroExportRows.CountAsync()));

        // A missing receipt is no party: the row waits unresolved; a found one gives its party's code.
        run.SourceReader = Real(_ => new(GoymenERP.Modules.Finance.Contracts.ReadOutcome.NotFound, null));
        await run.Service(CompanyA).PrepareAsync(null, Key("not-found"));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved, (await run.RowAsync(CompanyA, journal)).QueueReason);
        run.SourceReader = Real(id => FinanceMikroSourcePartyReaderTests.Found(id, CompanyA, Party));
        await run.Service(CompanyA).PrepareAsync(null, Key("found"));
        Assert.Equal("Ready", (await run.RowAsync(CompanyA, journal)).Status);
    }

    [Fact]
    public async Task The_cari_mapping_net_is_the_approved_version_in_force_when_the_journal_was_recorded()
    {
        var run = new Run();
        // v1 (approved before the journal, superseded later) maps Receivable; v2, activated after the journal was recorded,
        // maps Revenue instead. The journal keeps v1: its Receivable line is the Cari line, its Revenue line is not.
        run.SeedCariAccount(CompanyA, Receivable, AccountingPostingAccountMappingKeysV1.Receivable,
            AccountingPostingAccountMappingStatusV1.Superseded, 1, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        run.SeedCariAccount(CompanyA, Revenue, AccountingPostingAccountMappingKeysV1.Receivable,
            AccountingPostingAccountMappingStatusV1.Active, 2, new DateTimeOffset(2099, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var source = Guid.Parse("a1710000-0000-4000-8000-0000000005d1");
        run.SourceParties[source] = Party;
        var journal = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, Receivable, source: source);
        await run.SetOwnerAsync(CompanyA, "finance-receipt");
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        var batch = await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(journal, "1")]), Key("batch"));
        var entry = Assert.Single(batch.Resource!.Document.Entries);
        Assert.Equal("SENTETIK-C-001", entry.Lines.Single(x => x.AccountCode == "120.01").CounterpartyMikroCode);
        Assert.Null(entry.Lines.Single(x => x.AccountCode == "600.01").CounterpartyMikroCode);

        // With no approved version in force at recording time (only a later one), the account net is empty for it.
        var lone = new Run();
        lone.SeedCariAccount(CompanyA, Receivable, AccountingPostingAccountMappingKeysV1.Receivable,
            AccountingPostingAccountMappingStatusV1.Active, 1, new DateTimeOffset(2099, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var early = await lone.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, Receivable);
        await lone.SetOwnerAsync(CompanyA, "finance-receipt");
        await lone.Service(CompanyA).PrepareAsync(null, Key("prepare-lone"));
        Assert.Equal("Ready", (await lone.RowAsync(CompanyA, early)).Status);
        Assert.Empty(lone.SourceReads);
    }

    // ---- İP-17 K1c: a named kind without a party contract and a receivable/payable line (koordinatör 18.16; 14.50 kartı
    // madde 2, R18-7; #1189 7885362903 açık). The receivable/payable account is told only by the journal's own approved rule
    // or by the approved invoice mapping in force when it was recorded; such a line is a Cari line and a named expense
    // payment or transfer carries no party, so the fiş waits counterparty_unresolved. No account-code prefix is read.

    private const string ExpensePaymentKind = "sentetik-expense-payment";

    [Fact]
    public async Task A_named_expense_payment_whose_rule_names_a_receivable_line_waits_unresolved_and_never_goes_out_codeless()
    {
        var run = new Run();
        var source = Guid.Parse("a1710000-0000-4000-8000-000000000611");
        var journal = await run.SeedJournalAsync(CompanyA, ExpensePaymentKind, Revenue, ReceivableSub, source: source);
        run.SeedNormalDraft(CompanyA, journal, (Revenue, "sentetik-expense"), (ReceivableSub, AccountingPostingAccountMappingKeysV1.Receivable));
        await run.SetOwnerAsync(CompanyA, ExpensePaymentKind);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));

        var row = await run.RowAsync(CompanyA, journal);
        Assert.Equal(("Queued", AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved), (row.Status, row.QueueReason));
        Assert.Equal([source], run.SourceReads);
        var refused = await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(journal, row.Version)]), Key("batch"));
        Assert.Equal(AccountingMikroExportCodesV1.StateConflict, refused.Code);
    }

    [Fact]
    public async Task A_named_expense_payment_whose_receivable_line_is_in_the_mapping_in_force_at_recording_waits_unresolved()
    {
        var run = new Run();
        run.SeedCariAccount(CompanyA, Receivable, AccountingPostingAccountMappingKeysV1.Receivable);
        var source = Guid.Parse("a1710000-0000-4000-8000-000000000612");
        var journal = await run.SeedJournalAsync(CompanyA, ExpensePaymentKind, Revenue, Receivable, source: source);
        // The rule names neither line receivable/payable: only the approved mapping in force at recording knows the account.
        run.SeedNormalDraft(CompanyA, journal, (Revenue, "sentetik-expense"), (Receivable, "sentetik-bank"));
        await run.SetOwnerAsync(CompanyA, ExpensePaymentKind);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));

        var row = await run.RowAsync(CompanyA, journal);
        Assert.Equal(("Queued", AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved), (row.Status, row.QueueReason));
        Assert.Equal([source], run.SourceReads);
    }

    [Fact]
    public async Task A_line_the_rule_names_both_receivable_and_payable_has_no_cari_role_and_waits_unresolved_even_with_a_party()
    {
        var run = new Run();
        var conflicted = Guid.Parse("a1710000-0000-4000-8000-000000000613");
        var single = Guid.Parse("a1710000-0000-4000-8000-000000000614");
        run.SourceParties[conflicted] = Party;
        run.SourceParties[single] = Party;
        var journal = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, ReceivableSub, source: conflicted);
        run.SeedNormalDraft(CompanyA, journal, (Revenue, "cash"), (ReceivableSub, AccountingPostingAccountMappingKeysV1.Receivable),
            (ReceivableSub, AccountingPostingAccountMappingKeysV1.Payable));
        // The same journal with one role is Ready with its Cari code: only the conflicting role keeps the first one waiting.
        var control = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, ReceivableSub, source: single);
        run.SeedNormalDraft(CompanyA, control, (Revenue, "cash"), (ReceivableSub, AccountingPostingAccountMappingKeysV1.Receivable));
        await run.SetOwnerAsync(CompanyA, "finance-receipt");
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));

        var row = await run.RowAsync(CompanyA, journal);
        Assert.Equal(("Queued", AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved), (row.Status, row.QueueReason));
        Assert.Equal("Ready", (await run.RowAsync(CompanyA, control)).Status);
    }

    [Fact]
    public async Task Known_limit_a_receivable_account_line_in_neither_the_rule_nor_the_approved_mapping_goes_ready_without_a_cari_code()
    {
        // BİLİNEN SINIR (src/backend/Modules/Accounting/README.md, K1c "Açık kalanlar", #1189 7885362903 açık): a line the
        // journal's own rule and the approved mapping in force at recording both leave unnamed is only "an account" to the
        // export; telling it receivable/payable needs an approved account classification source (a separate decision), never
        // an account-code prefix. Today such a fiş of a named kind without a party contract is Ready and its line has no Cari
        // code. Sinan karar S27 (a; KARARLAR.md, 958426ba): no code change for 4 January; Accounting puts every 120/320 sub-account
        // into the mapping it approves, so the gap closes by that process. This test documents the behaviour; it is not the target.
        var run = new Run();
        var source = Guid.Parse("a1710000-0000-4000-8000-000000000615");
        var journal = await run.SeedJournalAsync(CompanyA, ExpensePaymentKind, Revenue, ReceivableSub, source: source);
        run.SeedNormalDraft(CompanyA, journal, (Revenue, "sentetik-expense"), (ReceivableSub, "sentetik-bank"));
        await run.SetOwnerAsync(CompanyA, ExpensePaymentKind);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));

        Assert.Equal("Ready", (await run.RowAsync(CompanyA, journal)).Status);
        var batch = await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(journal, "1")]), Key("batch"));
        var entry = Assert.Single(batch.Resource!.Document.Entries);
        Assert.Null(entry.Lines.Single(x => x.AccountCode == "120.02").CounterpartyMikroCode);
    }

    // ---- İP-17 K1c: missing data, return from the source, selection ------------------------------------------------------

    [Fact]
    public async Task A_queued_row_names_its_missing_cari_code_and_after_the_code_is_completed_its_reevaluation_makes_it_ready()
    {
        var run = new Run { CariCode = null };
        var journal = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-K1C-1");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));

        var page = await run.Service(CompanyA).ListRowDetailsAsync("Queued", 0);
        var detail = Assert.Single(page.Resource!.Items);
        Assert.Equal((journal, AccountingMikroExportQueueReasonsV1.CounterpartyCodeMissing, AccountingMikroExportResolutionsV1.CounterpartyCode),
            (detail.Row.JournalId, detail.Row.QueueReason, detail.Resolution));
        Assert.Equal((true, Party, AccountingMikroExportRulesV1.SalesPartyRole), (detail.PartyVisible, detail.Party!.PartyId, detail.Party.Role));
        Assert.Equal([new AccountingMikroExportAccountRefV1(Receivable, "120.01", "SENTETIK alıcılar")], detail.Accounts);
        Assert.Equal((AccountingSourceDocumentPostingPurposesV1.InvoiceSource, AccountingSourceDocumentKindsV1.SalesInvoice, "SENTETIK-INV-K1C-1"),
            (detail.Source.PostingPurpose, detail.Source.DocumentKind, detail.Source.DocumentNo));

        // Still missing: the reevaluation keeps the reason and steps no version (the key is still recorded and replays).
        var unchangedKey = Key("reevaluate-unchanged");
        var unchanged = await run.Service(CompanyA).ReevaluateAsync(journal, new(detail.Row.Version), unchangedKey);
        Assert.Equal((AccountingApiStatus.Ok, "Queued", detail.Row.Version), (unchanged.Status, unchanged.Resource!.Status, unchanged.Resource.Version));
        Assert.True((await run.Service(CompanyA).ReevaluateAsync(journal, new(detail.Row.Version), unchangedKey)).IsReplay);

        // The code is completed at the Cari card; the return re-evaluates the same row with its current version.
        run.CariCode = "SENTETIK-C-K1C";
        var audits = run.Audits.Count;
        var ready = await run.Service(CompanyA).ReevaluateAsync(journal, new(detail.Row.Version), Key("reevaluate"));
        Assert.Equal(("Ready", (long.Parse(detail.Row.Version) + 1).ToString()), (ready.Resource!.Status, ready.Resource.Version));
        var audit = Assert.Single(run.Audits.Skip(audits));
        Assert.Equal(("accounting.mikro-export.row.reevaluated.v1", "Reevaluate"), (audit.EventType, audit.Operation));
        Assert.Null((await run.Service(CompanyA).ReadRowDetailAsync(journal)).Resource!.Resolution);
    }

    [Fact]
    public async Task Reevaluation_is_for_open_rows_only_and_a_stale_version_is_a_recorded_conflict()
    {
        var run = new Run();
        var journal = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-K1C-2");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        var stale = await run.Service(CompanyA).ReevaluateAsync(journal, new("9"), Key("stale"));
        Assert.Equal((AccountingApiStatus.Conflict, AccountingApiCodes.VersionConflict), (stale.Status, stale.Code));
        await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(journal, "1")]), Key("batch"));
        var inFile = await run.Service(CompanyA).ReevaluateAsync(journal, new("2"), Key("in-file"));
        Assert.Equal((AccountingApiStatus.Conflict, AccountingMikroExportCodesV1.StateConflict), (inFile.Status, inFile.Code));
        // #1499 K1c review B P3-6: a Rejected row goes back only by re-prepare; re-evaluation is a recorded 409.
        Assert.Equal(AccountingApiStatus.Ok, (await run.Service(CompanyA).RejectAsync(journal, new("2", "SENTETIK ret"), Key("reject"))).Status);
        var rejectedKey = Key("rejected");
        var rejected = await run.Service(CompanyA).ReevaluateAsync(journal, new("3"), rejectedKey);
        Assert.Equal((AccountingApiStatus.Conflict, AccountingMikroExportCodesV1.StateConflict, "journalId"),
            (rejected.Status, rejected.Code, rejected.Field));
        Assert.True((await run.Service(CompanyA).ReevaluateAsync(journal, new("3"), rejectedKey)).IsReplay);
        Assert.Equal(("Rejected", "3"), ((await run.RowAsync(CompanyA, journal)).Status, (await run.RowAsync(CompanyA, journal)).Version));
        Assert.Equal(AccountingApiStatus.NotFound, (await run.Service(CompanyB).ReevaluateAsync(journal, new("2"), Key("foreign"))).Status);
        Assert.Equal(AccountingApiStatus.Invalid, (await run.Service(CompanyA).ReevaluateAsync(journal, new("02"), Key("bad"))).Status);
    }

    [Fact]
    public async Task A_row_far_down_the_list_is_read_by_its_journal_and_another_companys_row_is_not_found()
    {
        var run = new Run();
        Guid last = Guid.Empty;
        for (var index = 0; index < 60; index++)
            last = await run.SeedInvoiceJournalAsync(CompanyA, $"SENTETIK-INV-K1C-L{index:00}", date: new DateOnly(2026, 12, 1).AddDays(index % 20));
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        var first = await run.Service(CompanyA).ListRowDetailsAsync("Ready", 0);
        Assert.Equal((50, 50), (first.Resource!.Items.Count, first.Resource.NextOffset));
        Assert.Equal(last, (await run.Service(CompanyA).ReadRowDetailAsync(last)).Resource!.Row.JournalId);
        Assert.Equal(AccountingApiStatus.NotFound, (await run.Service(CompanyB).ReadRowDetailAsync(last)).Status);
        Assert.Equal(AccountingApiStatus.NotFound, (await run.Service(CompanyA).ReadRowDetailAsync(Guid.NewGuid())).Status);
        Assert.Equal(AccountingApiStatus.Invalid, (await run.Service(CompanyA).ListRowDetailsAsync("queued", 0)).Status);
    }

    [Fact]
    public async Task Details_leave_out_the_cari_and_the_accounts_without_their_own_read_permissions()
    {
        var run = new Run { CariCode = null, PartyReadGranted = false, PlanReadGranted = false };
        await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-K1C-3");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        var detail = Assert.Single((await run.Service(CompanyA).ListRowDetailsAsync("Queued", 0)).Resource!.Items);
        Assert.Equal((false, (AccountingMikroExportPartyRefV1?)null, false), (detail.PartyVisible, detail.Party, detail.AccountsVisible));
        Assert.Empty(detail.Accounts);
        // The reason and who completes it stay visible: they are the export's own facts.
        Assert.Equal(AccountingMikroExportResolutionsV1.CounterpartyCode, detail.Resolution);
        run.Granted = false;
        Assert.Equal(AccountingApiStatus.Denied, (await run.Service(CompanyA).ListRowDetailsAsync("Queued", 0)).Status);
    }

    [Fact]
    public async Task Without_the_mikro_export_permission_the_reevaluation_and_the_detail_reads_are_denied_and_write_nothing()
    {
        // #K1c review A P3-4: the fence of each K1c entry point, not only of the list.
        var run = new Run { CariCode = null };
        var journal = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-K1C-DENY");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        var before = await run.RowAsync(CompanyA, journal);
        Assert.Equal("Queued", before.Status);
        var audits = run.Audits.Count;

        run.Granted = false;
        Assert.Equal(AccountingApiStatus.Denied, (await run.Service(CompanyA).ListRowDetailsAsync("Queued", 0)).Status);
        Assert.Equal(AccountingApiStatus.Denied, (await run.Service(CompanyA).ReadRowDetailAsync(journal)).Status);
        var reevaluated = await run.Service(CompanyA).ReevaluateAsync(journal, new(before.Version), Key("reevaluate-denied"));
        Assert.Equal((AccountingApiStatus.Denied, (AccountingMikroExportRowViewV1?)null), (reevaluated.Status, reevaluated.Resource));

        run.Granted = true;
        var after = await run.RowAsync(CompanyA, journal);
        Assert.Equal((before.Status, before.QueueReason, before.Version), (after.Status, after.QueueReason, after.Version));
        Assert.Equal(audits, run.Audits.Count);
    }

    [Fact]
    public async Task A_granted_but_not_company_wide_detail_permission_hides_the_cari_and_the_accounts()
    {
        // #K1c review A P3-5: the Cari and account plan reads must be company-wide; a narrower grant shows neither.
        var run = new Run { CariCode = null, DetailCompanyWide = false };
        await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-K1C-6");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        var detail = Assert.Single((await run.Service(CompanyA).ListRowDetailsAsync("Queued", 0)).Resource!.Items);
        Assert.Equal((false, (AccountingMikroExportPartyRefV1?)null, false), (detail.PartyVisible, detail.Party, detail.AccountsVisible));
        Assert.Empty(detail.Accounts);
        run.DetailCompanyWide = true;
        var shown = Assert.Single((await run.Service(CompanyA).ListRowDetailsAsync("Queued", 0)).Resource!.Items);
        Assert.Equal((true, true), (shown.PartyVisible, shown.AccountsVisible));
    }

    [Fact]
    public async Task An_unmapped_account_is_named_without_a_mikro_code_and_has_no_path_to_guess()
    {
        var run = new Run();
        var journal = await run.SeedJournalAsync(CompanyA, "finance-receipt", Unmapped, Revenue);
        await run.SetOwnerAsync(CompanyA, "finance-receipt");
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        var detail = (await run.Service(CompanyA).ReadRowDetailAsync(journal)).Resource!;
        Assert.Equal((AccountingMikroExportQueueReasonsV1.AccountUnmapped, AccountingMikroExportResolutionsV1.AccountPlan),
            (detail.Row.QueueReason, detail.Resolution));
        Assert.Equal([new AccountingMikroExportAccountRefV1(Unmapped, null, null)], detail.Accounts);
    }

    [Fact]
    public async Task An_unnamed_source_kind_without_a_cari_role_line_waits_role_undetermined_until_the_package_names_it()
    {
        // İP-17 K1c (Sinan karar 2, NEEDS-SINAN 7885362903 seçenek kartıyla uygulandı): a rule-posted journal whose source kind
        // the active package cannot name and on which no line carries the Cari role waits; it never goes out codeless.
        var run = new Run();
        var unnamed = Guid.Parse("a1710000-0000-4000-8000-0000000005f1");
        var expense = Guid.Parse("a1710000-0000-4000-8000-0000000005f2");
        run.UnnamedSources.Add(unnamed);
        var journal = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, ReceivableSub, source: unnamed);
        run.SeedNormalDraft(CompanyA, journal, (Revenue, "cash"), (ReceivableSub, "sentetik-customer"));
        // A named kind without a party contract (an expense payment) and no Cari line still goes Ready.
        var named = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, ReceivableSub, source: expense);
        run.SeedNormalDraft(CompanyA, named, (Revenue, "cash"), (ReceivableSub, "sentetik-expense"));
        await run.SetOwnerAsync(CompanyA, "finance-receipt");
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));

        var detail = (await run.Service(CompanyA).ReadRowDetailAsync(journal)).Resource!;
        Assert.Equal(("Queued", AccountingMikroExportQueueReasonsV1.CounterpartyRoleUndetermined, AccountingMikroExportResolutionsV1.AccountPlan),
            (detail.Row.Status, detail.Row.QueueReason, detail.Resolution));
        Assert.Equal("Ready", (await run.RowAsync(CompanyA, named)).Status);
        var refused = await run.Service(CompanyA).CreateBatchAsync(new(Guid.NewGuid(), [new(journal, detail.Row.Version)]), Key("batch"));
        Assert.Equal(AccountingMikroExportCodesV1.StateConflict, refused.Code);

        // The package names the kind (a new approved package binds the source): the re-evaluation makes it Ready.
        run.UnnamedSources.Remove(unnamed);
        var ready = await run.Service(CompanyA).ReevaluateAsync(journal, new(detail.Row.Version), Key("reevaluate"));
        Assert.Equal("Ready", ready.Resource!.Status);
        // A journal posted without a rule draft is not asked for its kind: it stays as before (Ready without a Cari line).
        var plain = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, Revenue);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare-plain"));
        Assert.Equal("Ready", (await run.RowAsync(CompanyA, plain)).Status);
    }

    [Fact]
    public void The_role_undetermined_rule_applies_only_without_a_cari_line_and_party()
    {
        var lines = new[] { new AccountingMikroExportJournalLineV1(1, Revenue, 1, 0, false), new AccountingMikroExportJournalLineV1(2, Receivable, 0, 1, false) };
        var facts = new AccountingMikroExportJournalFactsV1(CompanyA, Guid.NewGuid(), 1, null, "finance-receipt", Date, Date, Currency, null, null,
            null, null, null, lines, SourceKindNamed: false);
        var owner = new AccountingMikroExportOwnerFactV1(AccountingMikroExportOwnerKindV1.Erp, new(2026, 1, 1));
        string? Code(Guid _) => "100";
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyRoleUndetermined,
            AccountingMikroExportRulesV1.Evaluate(facts, owner, Code, null).QueueReason);
        Assert.Equal(AccountingMikroExportRowStatusV1.Ready, AccountingMikroExportRulesV1.Evaluate(facts with { SourceKindNamed = true }, owner, Code, null).Status);
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved,
            AccountingMikroExportRulesV1.Evaluate(facts with { PartyId = Party }, owner, Code, null).QueueReason);
        var cari = facts with { PartyId = Party, PartyRole = "sales", Lines = [lines[0], lines[1] with { IsCounterpartyLine = true }] };
        Assert.Equal(AccountingMikroExportRowStatusV1.Ready, AccountingMikroExportRulesV1.Evaluate(cari, owner, Code, "SENTETIK-C").Status);
        Assert.Contains(AccountingMikroExportQueueReasonsV1.CounterpartyRoleUndetermined, AccountingMikroExportQueueReasonsV1.All);
    }

    [Fact]
    public async Task The_row_detail_names_the_packages_source_kind_and_null_where_it_names_none()
    {
        // İP-17 K1d (Sinan S7, KARARLAR.md "Ek ~17.47 UTC"): the screen opens the source receipt only for a named receipt kind.
        var run = new Run();
        var receiptSource = Guid.Parse("a1710000-0000-4000-8000-0000000006a1");
        var unnamedSource = Guid.Parse("a1710000-0000-4000-8000-0000000006a2");
        run.Kinds[receiptSource] = NormalJournalSourceKindsV1.RecordedManualReceipt;
        run.UnnamedSources.Add(unnamedSource);
        run.SeedCariAccount(CompanyA, Receivable, AccountingPostingAccountMappingKeysV1.Receivable);
        var receipt = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, Receivable, source: receiptSource);
        var unnamed = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, Receivable, source: unnamedSource);
        var invoice = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-K1D-1");
        await run.SetOwnerAsync(CompanyA, "finance-receipt");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));

        var receiptDetail = (await run.Service(CompanyA).ReadRowDetailAsync(receipt)).Resource!;
        Assert.Equal((AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved, NormalJournalSourceKindsV1.RecordedManualReceipt, receiptSource),
            (receiptDetail.Row.QueueReason, receiptDetail.Source.SourceKind, receiptDetail.Source.SourceId));
        Assert.Null((await run.Service(CompanyA).ReadRowDetailAsync(unnamed)).Resource!.Source.SourceKind);
        Assert.Null((await run.Service(CompanyA).ReadRowDetailAsync(invoice)).Resource!.Source.SourceKind);

        // The source read already named the kind: the page resolves no kind again. Without the Cari read the source is not
        // read, and the kind comes from the catalog once per distinct source of the page.
        run.KindResolves = 0;
        await run.Service(CompanyA).ListRowDetailsAsync("Queued", 0);
        Assert.Equal(1, run.KindResolves); // the unnamed source: the reader answered no kind for it
        run.PartyReadGranted = false;
        run.KindResolves = 0;
        var hidden = await run.Service(CompanyA).ListRowDetailsAsync("Queued", 0);
        Assert.Equal(2, run.KindResolves);
        Assert.Equal(NormalJournalSourceKindsV1.RecordedManualReceipt,
            Assert.Single(hidden.Resource!.Items, x => x.Row.JournalId == receipt).Source.SourceKind);
    }

    [Fact]
    public async Task A_linked_row_recorded_under_another_source_names_no_source_kind()
    {
        // K1d review P3: the kind comes from the root source, the screen's link from the row's own SourceId. A reversal recorded
        // under another source would open that other document as a receipt, so its kind is null (fail-closed); a reversal
        // recorded under the same source keeps the kind.
        var run = new Run();
        var receiptSource = Guid.Parse("a1710000-0000-4000-8000-0000000006b1");
        var otherSource = Guid.Parse("a1710000-0000-4000-8000-0000000006b2");
        run.Kinds[receiptSource] = NormalJournalSourceKindsV1.RecordedManualReceipt;
        run.Kinds[otherSource] = NormalJournalSourceKindsV1.RecordedManualReceipt;
        run.SeedCariAccount(CompanyA, Receivable, AccountingPostingAccountMappingKeysV1.Receivable);
        var receipt = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, Receivable, source: receiptSource);
        var sameSource = await run.SeedNormalReversalAsync(CompanyA, "finance-receipt", receipt, receiptSource);
        var otherSourced = await run.SeedNormalReversalAsync(CompanyA, "finance-receipt", receipt, otherSource);
        await run.SetOwnerAsync(CompanyA, "finance-receipt");
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));

        Assert.Equal((NormalJournalSourceKindsV1.RecordedManualReceipt, receiptSource), Source(await run.Service(CompanyA).ReadRowDetailAsync(sameSource)));
        Assert.Equal(((string?)null, otherSource), Source(await run.Service(CompanyA).ReadRowDetailAsync(otherSourced)));
        Assert.Equal((NormalJournalSourceKindsV1.RecordedManualReceipt, receiptSource), Source(await run.Service(CompanyA).ReadRowDetailAsync(receipt)));

        // The page names the same: the other-sourced reversal's own source is never resolved under the root's kind.
        run.PartyReadGranted = false;
        run.KindResolves = 0;
        var page = (await run.Service(CompanyA).ListRowDetailsAsync(null, 0)).Resource!.Items;
        Assert.Null(Assert.Single(page, x => x.Row.JournalId == otherSourced).Source.SourceKind);
        Assert.Equal(NormalJournalSourceKindsV1.RecordedManualReceipt, Assert.Single(page, x => x.Row.JournalId == sameSource).Source.SourceKind);
        Assert.Equal(1, run.KindResolves);

        static (string? Kind, Guid SourceId) Source(AccountingApiResult<AccountingMikroExportRowDetailV1> detail) =>
            (detail.Resource!.Source.SourceKind, detail.Resource.Source.SourceId);
    }

    [Theory]
    [InlineData("Receivable")]
    [InlineData("receivable ")]
    [InlineData("customer-receivable")]
    [InlineData("payables")]
    public async Task A_rule_key_that_is_not_exactly_receivable_or_payable_names_no_cari_line_and_the_receipt_waits(string key)
    {
        // #1499 review A P3-2: the Cari role is read from the approved package's key spelled exactly receivable / payable.
        var run = new Run();
        var source = Guid.Parse("a1710000-0000-4000-8000-0000000005e1");
        run.SourceParties[source] = Party;
        var receipt = await run.SeedJournalAsync(CompanyA, "finance-receipt", Revenue, ReceivableSub, source: source);
        run.SeedNormalDraft(CompanyA, receipt, (Revenue, "cash"), (ReceivableSub, key));
        await run.SetOwnerAsync(CompanyA, "finance-receipt");
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        Assert.Equal(("Queued", AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved),
            ((await run.RowAsync(CompanyA, receipt)).Status, (await run.RowAsync(CompanyA, receipt)).QueueReason));
    }

    [Fact]
    public async Task An_invoice_with_a_party_but_no_cari_role_line_waits_unresolved()
    {
        // #1499 review B P3 (3): the "party but no Cari line" rule holds for invoice journals too.
        var run = new Run();
        var invoice = await run.SeedInvoiceJournalAsync(CompanyA, "SENTETIK-INV-K1C-5", receivableKey: "customer");
        await run.SetOwnerAsync(CompanyA, AccountingMikroExportSourceKindsV1.SalesInvoice);
        await run.Service(CompanyA).PrepareAsync(null, Key("prepare"));
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved, (await run.RowAsync(CompanyA, invoice)).QueueReason);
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
        public bool PartyReadGranted { get; set; } = true;
        public bool PlanReadGranted { get; set; } = true;
        public bool DetailCompanyWide { get; set; } = true;
        public bool CompanyWide { get; set; } = true;
        public int AuthorityCalls { get; set; }
        public int DenyAfterCalls { get; set; } = int.MaxValue;
        public AccountingMikroPartyCodeOutcomeV1 PartySourceOutcome { get; set; } = AccountingMikroPartyCodeOutcomeV1.Found;
        public Dictionary<Guid, Guid> SourceParties { get; } = [];
        public List<Guid> SourceReads { get; } = [];
        public HashSet<Guid> UnnamedSources { get; } = [];
        public Dictionary<Guid, string> Kinds { get; } = [];
        public int KindResolves { get; set; }
        public IAccountingMikroSourcePartyReaderV1? SourceReader { get; set; }
        public AccountingMikroPartyCodeOutcomeV1 SourceOutcome { get; set; } = AccountingMikroPartyCodeOutcomeV1.Found;
        public List<AuditEventDraft> Audits { get; } = [];

        public AccountingMikroExportServiceV1 Service(Guid company, string correlationId = "SENTETIK-correlation")
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            var context = Context(companyContext);
            var store = new AccountingMikroExportStoreV1(context, companyContext, new Plan(companyContext, this), new PartyCodes(this),
                new Collector(Audits), TimeProvider.System, SourceReader ?? new SourcePartyReader(this), new KindCatalog(this)) { ReevaluationLimit = ReevaluationLimit, PartyReadLimit = PartyReadLimit };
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

        public Task<Guid> SeedJournalAsync(Guid company, string purpose, Guid debit, Guid credit, Guid? id = null, Guid? source = null) =>
            SeedAsync(company, purpose, debit, credit, null, id, source: source);

        public Task<Guid> SeedNormalReversalAsync(Guid company, string purpose, Guid linked, Guid source) =>
            SeedAsync(company, purpose, Receivable, Revenue, linked, null, JournalKind.Reversal, source: source);

        public async Task ToMikroAsync(Guid company, Guid journal, string number, string mikroNo)
        {
            var version = (await RowAsync(company, journal)).Version;
            Assert.Equal(AccountingApiStatus.Created, (await Service(company).CreateBatchAsync(new(Guid.NewGuid(), [new(journal, version)]),
                Key("to-mikro-batch"))).Status);
            var inFile = (await RowAsync(company, journal)).Version;
            Assert.Equal(AccountingApiStatus.Ok, (await Service(company).RecordNumbersAsync(new([new(journal, inFile, mikroNo)]),
                Key("to-mikro-number-" + number))).Status);
        }

        public async Task ForceReadyAsync(Guid company, Guid journal)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            await using var context = Context(companyContext);
            var row = await context.MikroExportRows.SingleAsync(x => x.JournalId == journal);
            row.Status = (int)AccountingMikroExportRowStatusV1.Ready;
            row.QueueReason = null;
            row.Version++;
            await context.SaveChangesAsync();
        }

        public void SeedCariAccount(Guid company, Guid account, string mappingKey,
            AccountingPostingAccountMappingStatusV1 status = AccountingPostingAccountMappingStatusV1.Active, long version = 1,
            DateTimeOffset? activatedAtUtc = null)
        {
            var approved = status != AccountingPostingAccountMappingStatusV1.Prepared;
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            using var context = Context(companyContext);
            context.PostingAccountMappingVersions.Add(new AccountingPostingAccountMappingVersionRow
            {
                CompanyId = company, MappingVersion = version, EffectiveFrom = new(2026, 1, 1), Status = (int)status, Version = 1,
                AccountPlanSourceVersion = "SENTETIK-plan", AccountPlanSourceSha256 = new string('a', 64), PreparedByUserId = Guid.NewGuid(),
                PreparedAtUtc = DateTimeOffset.UtcNow, CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow, RowVersion = [1],
                ActivatedByUserId = approved ? Guid.NewGuid() : null,
                ActivatedAtUtc = approved ? activatedAtUtc ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) : null,
            });
            context.PostingAccountMappingRows.Add(new AccountingPostingAccountMappingEntryRow
            {
                CompanyId = company, MappingVersion = version, LineNumber = 1, Purpose = "SENTETIK", MappingKey = mappingKey,
                AccountId = account, AccountCode = "SENTETIK",
            });
            context.SaveChanges();
        }

        // The normal-journal draft the journal was posted from: its rule's mapping keys name the Cari role of each account.
        public void SeedNormalDraft(Guid company, Guid journal, params (Guid Account, string Key)[] lines)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            using var context = Context(companyContext);
            var draft = Guid.NewGuid();
            context.NormalJournalDrafts.Add(new NormalJournalDraftRow
            {
                Id = draft, CompanyId = company, Status = 2, Version = 2, RowVersion = [1], PostedJournalId = journal,
                SourceId = Guid.NewGuid(), PostingPurpose = "SENTETIK", PostingRuleVersion = "SENTETIK", ContentHash = "SENTETIK",
                Consumer = "SENTETIK", MessageId = "SENTETIK",
            });
            var number = 0;
            foreach (var (account, key) in lines)
            {
                context.NormalJournalDraftLines.Add(new NormalJournalDraftLineRow
                {
                    CompanyId = company, DraftId = draft, LineNumber = ++number, MappingKey = key, Side = 1, AccountId = account, Amount = 1,
                });
            }

            context.SaveChanges();
        }

        public async Task<Guid> SeedInvoiceJournalAsync(Guid company, string invoiceNo, Guid? party = null, DateOnly? date = null,
            DateOnly? transactionDate = null, string receivableKey = AccountingPostingAccountMappingKeysV1.Receivable)
        {
            var journal = Guid.NewGuid();
            await SeedAsync(company, AccountingSourceDocumentPostingPurposesV1.InvoiceSource, Receivable, Revenue, null, journal,
                date: date, transactionDate: transactionDate);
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
                    MappingKey = receivableKey, Side = 1, AccountId = Receivable, Amount = 1440 },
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
            JournalKind? kind = null, DateOnly? date = null, Guid? source = null, DateOnly? transactionDate = null)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            await using var context = Context(companyContext);
            var journal = id ?? Guid.NewGuid();
            context.Journals.Add(new JournalRow
            {
                Id = journal, CompanyId = company,
                Kind = (int)(kind ?? (linked is null ? JournalKind.Original : JournalKind.Reversal)),
                SourceId = source ?? Guid.NewGuid(), PostingPurpose = purpose, PostingRuleVersion = "SENTETIK-rule", CurrencyId = Currency,
                TransactionDate = transactionDate ?? date ?? Date, AccountingDate = date ?? Date, RecordedAtUtc = DateTimeOffset.UtcNow, LinkedJournalId = linked,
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
                        new(new AccountRef(id, ReceivableSub), "120.02", "SENTETIK tahsilat alıcıları"),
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

        private sealed class SourcePartyReader(Run run) : IAccountingMikroSourcePartyReaderV1
        {
            public Task<AccountingMikroSourcePartyAnswerV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> sourceIds,
                CancellationToken cancellationToken = default)
            {
                run.SourceReads.AddRange(sourceIds);
                return Task.FromResult(new AccountingMikroSourcePartyAnswerV1(run.SourceOutcome,
                    run.SourceOutcome == AccountingMikroPartyCodeOutcomeV1.Found
                        ? [.. sourceIds.Select(id => new AccountingMikroSourcePartyV1(id,
                            run.SourceParties.TryGetValue(id, out var party) ? party : null, !run.UnnamedSources.Contains(id),
                            run.Kinds.GetValueOrDefault(id)))]
                        : []));
            }
        }

        // The package's source kind catalog (Accounting's own); counts its reads so the K1d detail read proves its cost.
        private sealed class KindCatalog(Run run) : IApprovedNormalJournalSourceKindCatalogV1
        {
            public Task<string?> ResolveKindAsync(Guid companyId, Guid sourceId, CancellationToken cancellationToken = default)
            {
                run.KindResolves++;
                return Task.FromResult(run.Kinds.TryGetValue(sourceId, out var kind) ? kind : null);
            }
        }

        private sealed class Authority(Run run) : IErpAuthorityRevalidationService
        {
            public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
                CancellationToken cancellationToken = default)
            {
                // İP-17 K1c: the details measure the Cari and account plan read permissions (counted apart from the fence).
                if (permission == ErpPermissions.CounterpartyPartiesRead || permission == AccountPlanPermissionNamesV1.Read)
                {
                    var detail = permission == ErpPermissions.CounterpartyPartiesRead ? run.PartyReadGranted : run.PlanReadGranted;
                    return Task.FromResult(detail
                        ? new PermissionScope(true, run.DetailCompanyWide, new HashSet<string>(["SENTETIK-MUH"]), new HashSet<Guid>(), new HashSet<Guid>(),
                            new HashSet<Guid>())
                        : PermissionScope.Denied);
                }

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
