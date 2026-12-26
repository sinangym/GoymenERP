using System.Diagnostics;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D293, the opening side: an opening invoice line takes its document's lock and reads the other side again
/// before it is recorded. Both sides are the real writers (the admission service and the opening batch service) with the real
/// cut-off guard; a pause sits only in the SENTETIK authority port. SENTETIK numbers, Cari and amounts only.
/// </summary>
public sealed partial class FinanceOpenItemOpeningBatchSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_invoice_saved_while_the_opening_line_is_applied_is_seen_under_the_documents_lock_and_there_is_one_debt()
    {
        await using var run = await Run.StartAsync();
        run.GuardFully(new MovableCutoff(OpeningCutoff));
        var supplier = run.Party("CAR-000941", "SENTETIK TEDARIKCI KILIT", purchaseCode: "320.01.SNT941", isSupplier: true);

        // The invoice has passed its last check and holds the document; the opening file is prepared, sent and approved meanwhile.
        var pause = new Pause(LastCheckBeforeThePurchaseSave);
        var invoice = run.AdmitInvoiceAsync(supplier, FinanceInvoiceProducerV1.Purchasing, "race-941", OpeningCutoff.AddDays(4), "120000",
            sourceDocumentNo: "SNT-941", onAuthority: pause.At);
        await pause.Reached(invoice);
        var submitted = await run.SubmitAsync(PayablesKind, Csv(
            "MIKRO,P-941,320.01.SNT941,Fatura,snt 941,2026-12-20,,TRY,120000,120000,,",
            "MIKRO,P-942,320.01.SNT941,Fatura,SNT-942,2026-12-20,,TRY,50,50,,"), "race-941");
        var approval = run.ApproveAsync(submitted, "race-941-approve");
        await run.WaitForApplicationLockAsync(approval);
        pause.Release();
        Assert.Equal(CommandOutcome.Succeeded, (await invoice).Outcome);

        var stopped = await approval;
        Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.ApplyRefused), (stopped!.Status, stopped.Code));
        var issue = Assert.Single(stopped.Issues);
        Assert.Equal((2, FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp), (issue.LineNumber, issue.Code));
        // One debt of 120.000, and the file's other line.
        Assert.Equal(["120000", "50"], await run.DebtsAsync(supplier));

        // The same decision again: the same answer, no second debt; the waiting line shows the invoice and can be taken out.
        var replayed = await run.ApproveAsync(submitted, "race-941-approve");
        Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.ApplyRefused, 2, FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp),
            (replayed!.Status, replayed.Code, Assert.Single(replayed.Issues).LineNumber, replayed.Issues[0].Code));
        Assert.Equal(["120000", "50"], await run.DebtsAsync(supplier));
        await using var scope = run.Open(CompanyA, SecondApprover);
        var waiting = Assert.Single((await scope.Service.ReadPendingLinesAsync(submitted.BatchId, default)).Items);
        Assert.Equal((2, FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp), (waiting.LineNumber, Assert.Single(waiting.Blocks).Code));
        var view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
        Assert.Equal((1, FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp), (view.AppliedLines, view.ApplyFailureCode));
        var excluded = await scope.Service.ExcludeLinesAsync(submitted.BatchId, new ExcludeFinanceOpenItemOpeningLinesV1(view.Version,
            view.ContentSha256, [2], "SENTETIK fatura ERP'de kayitli"), scope.Context, Key("race-941-exclude"), default);
        Assert.Equal((1, null), (excluded.Result.Batch.ExcludedLines, excluded.Result.Batch.ApplyFailureCode));
    }

    [SqlServerFact]
    public async Task An_opening_line_recorded_while_the_invoice_is_on_its_way_refuses_the_invoice_and_a_replay_adds_nothing()
    {
        await using var run = await Run.StartAsync();
        run.GuardFully(new MovableCutoff(OpeningCutoff));
        var supplier = run.Party("CAR-000943", "SENTETIK TEDARIKCI ONCE", purchaseCode: "320.01.SNT943", isSupplier: true);

        // The invoice passed its first check (no opening line yet) and has not taken the document's lock; the opening then records it.
        var pause = new Pause(LastCheckBeforeThePurchaseLock);
        var invoice = run.AdmitInvoiceAsync(supplier, FinanceInvoiceProducerV1.Purchasing, "first-943", OpeningCutoff.AddDays(4), "120000",
            sourceDocumentNo: "SNT-943", onAuthority: pause.At);
        await pause.Reached(invoice);
        var submitted = await run.SubmitAsync(PayablesKind, Csv("MIKRO,P-943,320.01.SNT943,Fatura,SNT 943,2026-12-20,,TRY,120000,120000,,"), "first-943");
        Assert.Null(await run.ApproveAsync(submitted, "first-943-approve"));
        pause.Release();

        var refused = await invoice;
        Assert.Equal((CommandOutcome.ValidationFailed, "finance_invoice_in_opening"), (refused.Outcome, Assert.Single(refused.Issues).Code));
        Assert.Equal((submitted.BatchId, 2), (Assert.Single(refused.OpeningCandidates!).BatchId, refused.OpeningCandidates![0].LineNumber));
        Assert.Null(await run.ApproveAsync(submitted, "first-943-approve"));
        Assert.Equal(["120000"], await run.DebtsAsync(supplier));
    }

    [SqlServerFact]
    public async Task Both_writers_free_running_on_the_same_documents_leave_exactly_one_debt_each()
    {
        await using var run = await Run.StartAsync();
        run.GuardFully(new MovableCutoff(OpeningCutoff));
        for (var round = 0; round < 8; round++)
        {
            var number = 950 + round;
            var customer = run.Party($"CAR-000{number}", "SENTETIK MUSTERI YARIS", salesCode: $"120.01.SNT{number}", isCustomer: true);
            var file = Csv($"MIKRO,R-{number},120.01.SNT{number},Fatura,SNT2026000000{number},2026-12-20,,TRY,120000,120000,,");
            var opening = Task.Run(async () =>
            {
                try
                {
                    return await run.ApproveAsync(await run.SubmitUncheckedAsync(ReceivablesKind, file, $"free-{number}"), $"free-{number}-approve");
                }
                catch (FinanceOpenItemOpeningBatchException refused)
                {
                    return refused;
                }
            });
            await Task.Delay(round * 12);
            var invoice = await run.AdmitInvoiceAsync(customer, FinanceInvoiceProducerV1.Sales, $"free-{number}", OpeningCutoff.AddDays(4),
                "120000", officialNo: $"SNT2026000000{number}");
            var stopped = await opening;

            Assert.Equal(["120000"], await run.DebtsAsync(customer));
            if (invoice.Outcome == CommandOutcome.Succeeded)
                Assert.Equal(FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp, Assert.Single(stopped!.Issues).Code);
            else
                Assert.Equal((null, "finance_invoice_in_opening"), (stopped, Assert.Single(invoice.Issues).Code));
        }
    }

    [SqlServerFact]
    public async Task A_cutoff_change_waiting_between_the_two_writers_makes_no_deadlock_and_the_next_line_is_judged_by_the_new_day()
    {
        await using var run = await Run.StartAsync();
        var cutoff = new MovableCutoff(OpeningCutoff);
        run.GuardFully(cutoff);
        var supplier = run.Party("CAR-000961", "SENTETIK TEDARIKCI KESIM", purchaseCode: "320.01.SNT961", isSupplier: true);
        var pause = new Pause(LastCheckBeforeThePurchaseSave);
        var invoice = run.AdmitInvoiceAsync(supplier, FinanceInvoiceProducerV1.Purchasing, "cutoff-961", OpeningCutoff.AddDays(4), "120000",
            sourceDocumentNo: "SNT-961", onAuthority: pause.At);
        await pause.Reached(invoice);
        var submitted = await run.SubmitAsync(PayablesKind, Csv(
            "MIKRO,P-961,320.01.SNT961,Fatura,SNT-961,2026-12-01,,TRY,120000,120000,,",
            "MIKRO,P-962,320.01.SNT961,Fatura,SNT-962,2026-12-20,,TRY,50,50,,"), "cutoff-961");
        var approval = run.ApproveAsync(submitted, "cutoff-961-approve");
        await run.WaitForApplicationLockAsync(approval);

        // Both writers hold the cut-off Shared; the change waits for both, and the opening's next line waits behind the change.
        var change = run.HoldingAsync([FinanceOpeningCutoffLockV1.Resource(CompanyA)], () =>
        {
            cutoff.Day = new DateOnly(2026, 12, 15);
            return Task.CompletedTask;
        });
        await run.WaitForApplicationLockAsync(change, waiting: 2);
        pause.Release();

        var clock = Stopwatch.StartNew();
        Assert.Equal(CommandOutcome.Succeeded, (await invoice).Outcome);
        await change;
        var stopped = await approval;
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(FinanceInvoiceDocumentLock.LockTimeoutMilliseconds / 1000), $"Waited {clock.Elapsed}.");
        Assert.Equal([(2, FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp), (3, FinanceOpenItemOpeningBatchCodesV1.DocumentAfterOpeningCutoff)],
            stopped!.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        Assert.Equal(["120000"], await run.DebtsAsync(supplier));
    }

    [SqlServerFact]
    public async Task A_document_held_too_long_leaves_the_line_waiting_with_its_number_and_continuing_the_batch_records_it()
    {
        await using var run = await Run.StartAsync();
        run.GuardFully(new MovableCutoff(OpeningCutoff));
        var supplier = run.Party("CAR-000971", "SENTETIK TEDARIKCI BEKLER", purchaseCode: "320.01.SNT971", isSupplier: true);
        var submitted = await run.SubmitAsync(PayablesKind, Csv(
            "MIKRO,P-971,320.01.SNT971,Fatura,SNT-971,2026-12-20,,TRY,120000,120000,,",
            // An advance carries another number: it takes no document lock.
            "MIKRO,P-972,320.01.SNT971,Avans,SNT-971,2026-12-20,,TRY,30,30,,"), "held-971");
        await run.HoldingAsync([DocumentLock(supplier, "SNT-971")], async () =>
        {
            var stopped = await run.ApproveAsync(submitted, "held-971-approve");
            Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.ApplyRefused), (stopped!.Status, stopped.Code));
            Assert.Equal((2, FinanceOpenItemOpeningBatchCodesV1.DocumentLockUnavailable),
                (Assert.Single(stopped.Issues).LineNumber, stopped.Issues[0].Code));
            Assert.Equal(["30"], await run.DebtsAsync(supplier));
        });
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            Assert.Equal((1, FinanceOpenItemOpeningBatchCodesV1.DocumentLockUnavailable), (view.AppliedLines, view.ApplyFailureCode));
            // Nothing blocks it any more: it is continued, not excluded.
            Assert.Empty(Assert.Single((await scope.Service.ReadPendingLinesAsync(submitted.BatchId, default)).Items).Blocks);
        }

        Assert.Null(await run.ApproveAsync(submitted, "held-971-approve"));
        Assert.Equal(["120000", "30"], await run.DebtsAsync(supplier));
    }

    [SqlServerFact]
    public async Task A_file_of_several_invoices_and_a_session_taking_the_same_documents_in_reverse_do_not_deadlock()
    {
        await using var run = await Run.StartAsync();
        run.GuardFully(new MovableCutoff(OpeningCutoff));
        var supplier = run.Party("CAR-000981", "SENTETIK TEDARIKCI TERS", purchaseCode: "320.01.SNT981", isSupplier: true);
        string[] numbers = [.. Enumerable.Range(1, 12).Select(index => $"SNT-981-{index:00}")];
        var submitted = await run.SubmitAsync(PayablesKind, Csv([.. numbers.Select((number, index) =>
            $"MIKRO,P-981-{index},320.01.SNT981,Fatura,{number},2026-12-20,,TRY,{100 + index},{100 + index},,")]), "reverse-981");

        // The other session takes the documents in the file's reverse order one after another and keeps them all to the end.
        var approval = Task.Run(() => run.ApproveAsync(submitted, "reverse-981-approve"));
        var reverse = run.HoldingAsync([.. numbers.Reverse().Select(number => DocumentLock(supplier, number))], () => Task.CompletedTask, stepMilliseconds: 15);
        // The admissions of the same invoices, also in reverse, meet the file's lines: every one is refused.
        foreach (var number in numbers.Reverse())
            Assert.Equal("finance_invoice_in_opening", Assert.Single((await run.AdmitInvoiceAsync(supplier, FinanceInvoiceProducerV1.Purchasing,
                $"reverse-{number}", OpeningCutoff.AddDays(4), "100", sourceDocumentNo: number)).Issues).Code);
        await reverse;
        Assert.Null(await approval);
        Assert.Equal(numbers.Length, (await run.DebtsAsync(supplier)).Length);
    }

    [SqlServerFact]
    public async Task Two_suppliers_with_one_number_are_two_debts_and_one_document_written_differently_is_one_line()
    {
        await using var run = await Run.StartAsync();
        var first = run.Party("CAR-000991", "SENTETIK TEDARIKCI A", purchaseCode: "320.01.SNT991", isSupplier: true);
        var second = run.Party("CAR-000992", "SENTETIK TEDARIKCI B", purchaseCode: "320.01.SNT992", isSupplier: true);
        run.Party("CAR-000993", "SENTETIK MUSTERI A", salesCode: "120.01.SNT993", isCustomer: true);
        run.Party("CAR-000994", "SENTETIK MUSTERI B", salesCode: "120.01.SNT994", isCustomer: true);

        // Purchases: a supplier's number is its own. The invoice of the one does not stop the opening line of the other.
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitInvoiceAsync(first, FinanceInvoiceProducerV1.Purchasing, "own-990",
            OpeningCutoff.AddDays(4), "10", sourceDocumentNo: "SNT-990")).Outcome);
        var both = await run.SubmitAndApproveAsync(PayablesKind, Csv(
            "MIKRO,P-991,320.01.SNT991,Fatura,ABC-001,2026-12-20,,TRY,120000,120000,,",
            "MIKRO,P-992,320.01.SNT992,Fatura,ABC-001,2026-12-20,,TRY,120000,120000,,",
            "MIKRO,P-993,320.01.SNT992,Fatura,SNT-990,2026-12-20,,TRY,10,10,,"), "suppliers", preview => Assert.Empty(preview.Issues));
        Assert.Equal(3, both.AppliedLines);
        Assert.Equal(["10", "120000"], await run.DebtsAsync(first));
        Assert.Equal(["10", "120000"], await run.DebtsAsync(second));

        await using var scope = run.Open(CompanyA, Preparer);
        // One file: the same document twice, however it is written and whatever its dates; for sales also on another Cari.
        var payables = await scope.Service.PreviewAsync(PayablesKind, "SENTETIK-yazim.csv", Csv(
            "MIKRO,Y-1,320.01.SNT991,Fatura,XYZ-7,2026-12-20,,TRY,5,5,,",
            "MIKRO,Y-2,320.01.SNT991,Fatura,xyz 7,2026-11-20,,TRY,6,6,,",
            // Another number (a leading zero counts) and an advance with the same number are not that invoice.
            "MIKRO,Y-3,320.01.SNT991,Fatura,XYZ-07,2026-12-20,,TRY,7,7,,",
            "MIKRO,Y-4,320.01.SNT991,Avans,XYZ-7,2026-12-20,,TRY,8,8,,",
            // Already in the other batch, written differently.
            "MIKRO,Y-5,320.01.SNT991,Fatura,abc 001,2026-10-01,,TRY,9,9,,"), default);
        Assert.Equal([(3, FinanceOpenItemOpeningBatchCodesV1.DocumentDuplicate), (6, FinanceOpenItemOpeningBatchCodesV1.DocumentInOpenBatch)],
            payables.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        var receivables = await scope.Service.PreviewAsync(ReceivablesKind, "SENTETIK-yazim-alacak.csv", Csv(
            "MIKRO,Y-6,120.01.SNT993,Fatura,SNT-A-1,2026-12-20,,TRY,5,5,,",
            "MIKRO,Y-7,120.01.SNT994,Fatura,snta1,2026-12-20,,TRY,5,5,,"), default);
        // Our own number on two customers: both lines are named, each with the other one.
        Assert.Equal([(2, FinanceOpenItemOpeningBatchCodesV1.DocumentOnOtherParty, 3), (3, FinanceOpenItemOpeningBatchCodesV1.DocumentOnOtherParty, 2)],
            receivables.Issues.Select(issue => (issue.LineNumber, issue.Code, issue.OtherLineNumber!.Value)));
        var refused = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => scope.Service.SubmitAsync(ReceivablesKind,
            "SENTETIK-yazim-alacak.csv", Csv("MIKRO,Y-6,120.01.SNT993,Fatura,SNT-A-1,2026-12-20,,TRY,5,5,,",
                "MIKRO,Y-7,120.01.SNT994,Fatura,snta1,2026-12-20,,TRY,5,5,,"), receivables.ContentSha256, scope.Context, Key("written"), default));
        Assert.Equal((422, FinanceOpenItemOpeningBatchCodesV1.HasIssues, 2), (refused.Status, refused.Code, refused.Issues.Count));
    }

    [SqlServerFact]
    public async Task Two_batches_that_both_hold_one_document_make_one_debt_when_they_are_approved_together()
    {
        await using var run = await Run.StartAsync();
        run.GuardFully(new MovableCutoff(OpeningCutoff));
        var one = run.Party("CAR-000995", "SENTETIK MUSTERI BIR", salesCode: "120.01.SNT995", isCustomer: true);
        var two = run.Party("CAR-000996", "SENTETIK MUSTERI IKI", salesCode: "120.01.SNT996", isCustomer: true);
        var first = await run.SubmitAsync(ReceivablesKind, Csv("MIKRO,B-1,120.01.SNT995,Fatura,SNT-B-1,2026-12-20,,TRY,120000,120000,,"), "batch-1");
        var second = await run.SubmitAsync(ReceivablesKind, Csv("MIKRO,B-2,120.01.SNT996,Fatura,SNT-B-2,2026-12-20,,TRY,120000,120000,,"), "batch-2");
        // Two files submitted at the same moment each miss the other (the preview takes no lock): that state, written directly.
        await run.ExecuteAsync("UPDATE finance.OpenItemOpeningBatchLines SET DocumentNumber = N'snt b 1' WHERE BatchId = @batch", ("@batch", second.BatchId));

        // Both approvals reach the document while it is held, so both have passed their own checks before either records it.
        Task<FinanceOpenItemOpeningBatchException?>[] approvals = [];
        await run.HoldingAsync([FinanceInvoiceDocumentIdentity.Of(CompanyA, receivable: true, one.PartyId, "SNT-B-1")!.Value.LockResource], async () =>
        {
            approvals = [run.ApproveAsync(first, "batch-1-approve"), run.ApproveAsync(second, "batch-2-approve")];
            await run.WaitForApplicationLockAsync(Task.WhenAll(approvals), waiting: 2);
        });
        var refused = Assert.Single(await Task.WhenAll(approvals), answer => answer is not null)!;
        Assert.Equal((FinanceOpenItemOpeningBatchCodesV1.ApplyRefused, 2, FinanceOpenItemOpeningBatchCodesV1.DocumentInOpenBatch),
            (refused.Code, Assert.Single(refused.Issues).LineNumber, refused.Issues[0].Code));
        Assert.Equal(["120000"], [.. await run.DebtsAsync(one), .. await run.DebtsAsync(two)]);
        // The other file stays excludable: its pending view shows the same block.
        var recorded = await run.ScalarAsync<Guid>("SELECT line.BatchId FROM finance.OpenItemOpeningBatchLines AS line "
            + "JOIN finance.OpenItems AS item ON item.CompanyId = line.CompanyId AND item.Id = line.OpenItemId");
        var blocked = recorded == first.BatchId ? second : first;
        await using var scope = run.Open(CompanyA, Approver);
        Assert.Equal(FinanceOpenItemOpeningBatchCodesV1.DocumentInOpenBatch, Assert.Single(Assert.Single(
            (await scope.Service.ReadPendingLinesAsync(blocked.BatchId, default)).Items).Blocks).Code);
    }

    // The admission asks its authority: 1 at the start, 2 and 3 in the first opening check, 4 and 5 in the second one (under the
    // document's lock), 6 right before the save. A purchase claims no official number; a sale's claim adds two checks before the lock.
    private const int LastCheckBeforeThePurchaseLock = 3;
    private const int LastCheckBeforeThePurchaseSave = 6;

    private static string DocumentLock(Party supplier, string number) =>
        FinanceInvoiceDocumentIdentity.Of(CompanyA, receivable: false, supplier.PartyId, number)!.Value.LockResource;

    /// <summary>SENTETIK: a cut-off day a test moves while the writers run.</summary>
    private sealed class MovableCutoff(DateOnly day) : IFinanceOpeningCutoffDateReadPortV1
    {
        public DateOnly Day { get; set; } = day;

        public Task<FinanceOpeningCutoffDateAnswerV1> ReadAsync(Guid companyId, CancellationToken ct = default) =>
            Task.FromResult(new FinanceOpeningCutoffDateAnswerV1(FinanceOpeningCutoffDateStatusV1.Found, Day, null));
    }

    private sealed partial class Run
    {
        /// <summary>
        /// The cut-off guard as the host composes it: it knows the company, so the cut-off lock is each transaction's first step.
        /// The opening journal is not released.
        /// </summary>
        public void GuardFully(IFinanceOpeningCutoffDateReadPortV1 cutoff)
        {
            Cutoff = cutoff;
            var company = new CompanyContext();
            company.Set(CompanyA);
            GuardServices = new ServiceCollection()
                .AddSingleton<ICompanyContext>(company)
                .AddSingleton(cutoff)
                .AddSingleton<IFinanceOpeningReleaseReadPortV1>(new FixedGate(FinanceOpeningReleaseStateV1.NotReleased))
                .BuildServiceProvider();
        }

        /// <summary>Submits without asserting a clean preview (its issues come back as the 422 refusal).</summary>
        public async Task<FinanceOpenItemOpeningBatchViewV1> SubmitUncheckedAsync(string kind, byte[] file, string key)
        {
            await using var scope = Open(CompanyA, Preparer);
            var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(file));
            return (await scope.Service.SubmitAsync(kind, $"SENTETIK-{key}.csv", file, sha, scope.Context, Key(key), default)).View;
        }

        /// <summary>Approves the batch as submitted; null when every line is recorded, else the refusal.</summary>
        public async Task<FinanceOpenItemOpeningBatchException?> ApproveAsync(FinanceOpenItemOpeningBatchViewV1 submitted, string key)
        {
            await using var scope = Open(CompanyA, Approver);
            try
            {
                await scope.Service.DecideAsync(submitted.BatchId,
                    new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null), scope.Context, Key(key), default);
                return null;
            }
            catch (FinanceOpenItemOpeningBatchException refused)
            {
                return refused;
            }
        }

        /// <summary>The amounts of the Cari's open items that are not cancelled, in ordinal order.</summary>
        public async Task<string[]> DebtsAsync(Party party)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(
                "SELECT OutstandingAmountText FROM finance.OpenItems WHERE CompanyAccountId = @account AND Status <> 3", connection);
            command.Parameters.AddWithValue("@account", party.CompanyAccountId);
            var amounts = new List<string>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) amounts.Add(reader.GetString(0));
            return [.. amounts.Order(StringComparer.Ordinal)];
        }

        /// <summary>Another session takes these application locks Exclusive in the given order, runs <paramref name="body"/> and ends.</summary>
        public async Task HoldingAsync(IReadOnlyList<string> resources, Func<Task> body, int stepMilliseconds = 0)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            foreach (var resource in resources)
            {
                await using var command = new SqlCommand("DECLARE @r int; EXEC @r = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', "
                    + "@LockOwner = N'Transaction', @LockTimeout = 15000; SELECT @r;", connection, transaction);
                command.Parameters.AddWithValue("@resource", resource);
                Assert.True((int)(await command.ExecuteScalarAsync())! >= 0, "The other session did not get the lock.");
                if (stepMilliseconds > 0) await Task.Delay(stepMilliseconds);
            }

            await body();
            await transaction.CommitAsync();
        }

        /// <summary>Returns once <paramref name="waiting"/> sessions wait for an application lock; the work must still be running.</summary>
        public async Task WaitForApplicationLockAsync(Task work, int waiting = 1)
        {
            for (var round = 0; round < 100; round++)
            {
                if (await ScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = N'APPLICATION' "
                        + "AND request_status = N'WAIT' AND resource_database_id = DB_ID()") >= waiting) return;
                Assert.False(work.IsCompleted, "The work ended without waiting for the lock.");
                await Task.Delay(100);
            }

            Assert.Fail("No session waited for the lock.");
        }
    }
}
