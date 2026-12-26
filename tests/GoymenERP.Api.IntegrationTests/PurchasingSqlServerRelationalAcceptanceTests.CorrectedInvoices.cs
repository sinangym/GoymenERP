using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>ALS-D168 on real SQL: the old invoice waits open, the corrected one makes the only debt, another person ends the old one. SENTETIK.</summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_corrected_invoice_of_the_goods_that_stayed_makes_the_only_debt_and_ends_the_waiting_one_after_a_check()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddPurchaseInvoiceCorrection().DownOperations[0]).Sql;
        // 10 received, 2 returned, 10 billed.
        var receipt = await TenReceivedAsync(run);
        var returned = await ReturnBeforeInvoiceAsync(run, receipt, "2");
        var old = await StoreRateInvoiceAsync(run, receipt, 10m, 35m, finalize: false, recordedOnly: true);
        await run.ExecuteAsync(guard);
        Assert.Null(await TryCloseAsync(run, old, receipt, returned, "SENTETIK-wait"));
        Assert.Equal(52760, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        var advance = await StateAsync(run, receipt.OrderId);

        var view = await CorrectionAsync(run, old.Id);
        var row = Assert.Single(view.Receipts);
        Assert.Equal(("10", "2", "8", "0"), (row.AcceptedQuantity, row.ReturnedQuantity, row.RemainingQuantity, row.InvoicedQuantity));
        Assert.Equal(("80.00", null, 0), (view.ExpectedNet, view.ConfirmedPayable, view.Documents.Count)); // Expected and confirmed are apart.
        Assert.Equal(PurchaseIncomingInvoice.StateConflict, await TryMatchAsync(run, old, receipt, "8", version: "2")); // It never becomes a debt itself.

        var corrected = await StoreRateInvoiceAsync(run, receipt, 8m, 35m, finalize: false, recordedOnly: true);
        Assert.Equal(PurchaseIncomingInvoice.CorrectionMismatch, await LinkAsync(run, old.Id, "2", corrected.Id)); // Not matched to the goods yet.
        Assert.Null(await TryMatchAsync(run, corrected, receipt, "8"));
        Assert.Null(await LinkAsync(run, old.Id, "2", corrected.Id));
        Assert.Equal(PurchaseIncomingInvoice.CorrectionNotReady, await SettleAsync(run, old.Id, "3", corrected.Id));
        await FinalizeAsync(run, corrected.Id);
        Assert.Equal((PurchaseOrderAdvanceStateV1.FullyInvoiced, null), await StateAsync(run, receipt.OrderId));
        Assert.NotEqual(advance, await StateAsync(run, receipt.OrderId));
        view = await CorrectionAsync(run, old.Id);
        Assert.Equal(("8", "80.00", true), (view.Receipts[0].InvoicedQuantity, view.ExpectedNet, Assert.Single(view.Documents).Linked));

        var before = await DebtFactsAsync(run);
        Assert.Equal(PurchaseIncomingInvoice.MakerChecker, await SettleAsync(run, old.Id, "3", corrected.Id, byLinker: true));
        Assert.Null(await SettleAsync(run, old.Id, "3", corrected.Id));
        // The end of the old one writes no stock, debt or advance: the corrected invoice alone has a binding and an event.
        Assert.Equal(before, await DebtFactsAsync(run));
        Assert.Equal((1, 8m, 0), (before.Events, before.Bound, before.OldEvents(old.Id)));
        Assert.Equal((PurchaseOrderAdvanceStateV1.FullyInvoiced, null), await StateAsync(run, receipt.OrderId));
        Assert.Null(await AwaitedAsync(run));
        await using var reading = run.Store(CompanyA);
        var ended = (await ((IPurchasingIncomingInvoiceStoreV1)reading.Store).FindIncomingInvoiceAsync(old.Id))!;
        Assert.Equal((4L, PurchaseIncomingInvoiceStatus.Closed, corrected.Id), (ended.Version, ended.Status, ended.Closure!.Correction!.Current.CorrectedInvoiceId));
        Assert.Equal("1,6,6,5", await StatusesAsync(run, old.Id));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=@id AND EventType=N'purchasing.incoming-invoice.settle-correction.recorded.v1'",
            ("@id", old.Id.ToString())));
    }

    [SqlServerFact]
    public async Task A_corrected_invoice_is_refused_when_it_is_of_another_receipt_too_small_or_already_corrects_another_invoice()
    {
        await using var run = await Run.StartAsync();
        var receipt = await TenReceivedAsync(run); var elsewhere = await TenReceivedAsync(run);
        var returned = await ReturnBeforeInvoiceAsync(run, receipt, "4");
        // 6 stayed. The first wrong invoice billed 5, its correction 6: wrong again.
        var first = await StoreRateInvoiceAsync(run, receipt, 5m, 35m, finalize: false, recordedOnly: true);
        var second = await StoreRateInvoiceAsync(run, receipt, 6m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryCloseAsync(run, first, receipt, returned, "SENTETIK-first")); // Takes 4: one piece of it stayed.
        Assert.Equal(PurchaseIncomingInvoice.ReturnAlreadyUsed, await TryCloseAsync(run, second, receipt, returned, "SENTETIK-second"));
        Assert.Null(await TryCloseAsync(run, second, receipt, returned, "SENTETIK-chain", first.Id)); // The chain has the same 4; 2 of its 6 stayed.

        var other = await StoreRateInvoiceAsync(run, elsewhere, 6m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryMatchAsync(run, other, elsewhere, "6", finalize: true));
        Assert.Equal(PurchaseIncomingInvoice.CorrectionMismatch, await LinkAsync(run, second.Id, "2", other.Id));
        Assert.Empty((await CorrectionAsync(run, second.Id)).Documents);

        var small = await StoreRateInvoiceAsync(run, receipt, 1m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryMatchAsync(run, small, receipt, "1", finalize: true));
        Assert.Null(await LinkAsync(run, second.Id, "2", small.Id));
        Assert.Equal(PurchaseIncomingInvoice.CorrectionIncomplete, await SettleAsync(run, second.Id, "3", small.Id));
        // One document may end the whole chain of wrong invoices it corrects.
        var right = await StoreRateInvoiceAsync(run, receipt, 5m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryMatchAsync(run, right, receipt, "5", finalize: true));
        Assert.Null(await LinkAsync(run, second.Id, "3", right.Id));
        Assert.Null(await LinkAsync(run, first.Id, "2", right.Id));

        var answers = await Task.WhenAll(new[] { "SENTETIK-a", "SENTETIK-b" }.Select(key => Task.Run(() => SettleAsync(run, second.Id, "4", right.Id, key: key))));
        Assert.Single(answers, answer => answer is null); // Two people at once: one ends it, the other is refused.
        Assert.Contains(Assert.Single(answers, answer => answer is not null), new[] { PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.LineBusy, PurchasingStoreCodes.ConcurrentChange });
        Assert.Null(await SettleAsync(run, first.Id, "3", right.Id));
    }

    /// <summary>Whoever only matched the corrected document, or whose link was replaced, checks nothing; a document recorded before the wrong one corrects nothing.</summary>
    [SqlServerFact]
    public async Task Only_a_person_outside_the_corrected_document_ends_the_wait_and_an_earlier_document_is_never_the_corrected_one()
    {
        const string matcher = "a1b2c3d4-0000-4000-8000-00000000000a", linker = "a1b2c3d4-0000-4000-8000-00000000000b";
        await using var run = await Run.StartAsync();
        var receipt = await TenReceivedAsync(run); var returned = await ReturnBeforeInvoiceAsync(run, receipt, "2");
        // 8 billed, 2 of them back: 6 stayed. A matched document holds its goods, so 1 + 1 + 6 shares the 8 that are here.
        var old = await StoreRateInvoiceAsync(run, receipt, 8m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryCloseAsync(run, old, receipt, returned, "SENTETIK-wait"));
        var earlier = await StoreRateInvoiceAsync(run, receipt, 1m, 35m, finalize: false, recordedOnly: true, recordedAt: AcceptanceTime.AddMinutes(-1));
        Assert.Null(await TryMatchAsync(run, earlier, receipt, "1"));
        Assert.Empty((await CorrectionAsync(run, old.Id)).Documents);
        Assert.Equal(PurchaseIncomingInvoice.CorrectionMismatch, await LinkAsync(run, old.Id, "2", earlier.Id));

        var replaced = await StoreRateInvoiceAsync(run, receipt, 1m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryMatchAsync(run, replaced, receipt, "1"));
        Assert.Null(await LinkAsync(run, old.Id, "2", replaced.Id, by: linker));
        var corrected = await StoreRateInvoiceAsync(run, receipt, 6m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryMatchAsync(run, corrected, receipt, "6", by: matcher));
        Assert.Null(await LinkAsync(run, old.Id, "3", corrected.Id));
        await FinalizeAsync(run, corrected.Id);
        foreach (var person in new[] { matcher, matcher.ToUpperInvariant(), linker })
            Assert.Equal(PurchaseIncomingInvoice.MakerChecker, await SettleAsync(run, old.Id, "4", corrected.Id, by: person));
        Assert.Null(await SettleAsync(run, old.Id, "4", corrected.Id));
    }

    /// <summary>Two chains that share a receipt: the document linked to one of them is not free for the other.</summary>
    [SqlServerFact]
    public async Task One_corrected_invoice_does_not_end_two_unrelated_waiting_invoices()
    {
        await using var run = await Run.StartAsync();
        var receipt = await TenReceivedAsync(run);
        var returns = new[] { await ReturnBeforeInvoiceAsync(run, receipt, "1"), await ReturnBeforeInvoiceAsync(run, receipt, "1") };
        var first = await StoreRateInvoiceAsync(run, receipt, 5m, 35m, finalize: false, recordedOnly: true);
        var second = await StoreRateInvoiceAsync(run, receipt, 5m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryCloseAsync(run, first, receipt, returns[0], "SENTETIK-one"));
        Assert.Null(await TryCloseAsync(run, second, receipt, returns[1], "SENTETIK-two"));
        var corrected = await StoreRateInvoiceAsync(run, receipt, 4m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryMatchAsync(run, corrected, receipt, "4", finalize: true));
        Assert.Null(await LinkAsync(run, first.Id, "2", corrected.Id));
        Assert.Equal(PurchaseIncomingInvoice.CorrectionAlreadyUsed, await LinkAsync(run, second.Id, "2", corrected.Id));
        Assert.Equal(PurchaseIncomingInvoice.CorrectionAlreadyUsed, Assert.Single((await CorrectionAsync(run, second.Id)).Documents).BlockedCode);
        Assert.Null(Assert.Single((await CorrectionAsync(run, first.Id)).Documents).BlockedCode);
        Assert.Null(await SettleAsync(run, first.Id, "3", corrected.Id));
        Assert.Equal(PurchaseIncomingInvoice.CorrectionAlreadyUsed, await LinkAsync(run, second.Id, "2", corrected.Id)); // Also after the first one is over.
    }

    /// <summary>The two waiting invoices are of different orders, so no order lock is shared: only what each command read holds the other back.</summary>
    [SqlServerFact]
    public async Task One_corrected_invoice_of_two_orders_linked_by_two_people_at_once_ends_only_one_waiting_invoice()
    {
        await using var run = await Run.StartAsync();
        var (waiting, corrected) = await TwoOrdersOneCorrectionAsync(run);
        var bothRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var reads = 0; var overlapped = 0;
        var answers = await Task.WhenAll(waiting.Select(old => Task.Run(() => LinkAsync(run, old, "2", corrected, async () =>
        {
            if (Interlocked.Increment(ref reads) == 2) bothRead.TrySetResult();
            if (await Task.WhenAny(bothRead.Task, Task.Delay(TimeSpan.FromSeconds(30))) == bothRead.Task) Interlocked.Increment(ref overlapped);
        }))));
        Assert.Equal(2, overlapped); // Both saw the document free before either wrote.
        Assert.Single(answers, answer => answer is null);
        Assert.Equal(PurchasingProblemCodesV1.ConcurrentChange, Assert.Single(answers, answer => answer is not null));
        var refused = waiting[Array.FindIndex(answers, answer => answer is not null)];
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions WHERE Status=6 AND Version=3"));
        Assert.Equal(PurchaseIncomingInvoice.CorrectionAlreadyUsed, await LinkAsync(run, refused, "2", corrected));
    }

    [SqlServerFact]
    public async Task A_link_that_loses_a_deadlock_while_it_reads_is_a_conflict_and_not_an_outage()
    {
        await using var run = await Run.StartAsync();
        var (waiting, corrected) = await TwoOrdersOneCorrectionAsync(run);
        // The two shapes of one lost deadlock: while rows are read, and before the statement answers at all (EF wraps that one).
        foreach (var hold in new[] { "UPDATE purchasing.InvoiceReceiptBindings SET Quantity = Quantity",
            "ALTER TABLE purchasing.InvoiceReceiptBindings ADD Sentetik int NULL" })
        {
            await using var holder = new SqlConnection(run.Factory.DatabaseConnectionString); await holder.OpenAsync();
            await using var transaction = (SqlTransaction)await holder.BeginTransactionAsync();
            async Task HoldAsync(string sql)
            {
                await using var command = new SqlCommand(sql, holder, transaction) { CommandTimeout = 60 };
                command.Parameters.AddWithValue("@old", waiting[0]);
                await command.ExecuteNonQueryAsync();
            }

            await HoldAsync($"SET DEADLOCK_PRIORITY HIGH; {hold}");
            var link = Task.Run(() => LinkAsync(run, waiting[0], "2", corrected));
            for (var waited = 0; await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @spid", ("@spid", holder.ServerProcessId)) == 0; waited++)
            {
                Assert.False(link.IsCompleted); Assert.True(waited < 300);
                await Task.Delay(100);
            }

            await HoldAsync("SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions WITH (XLOCK, ROWLOCK) WHERE InvoiceId = @old");
            await transaction.RollbackAsync();
            Assert.Equal(PurchasingProblemCodesV1.ConcurrentChange, await link);
        }

        Assert.Null(await LinkAsync(run, waiting[0], "2", corrected));
    }

    /// <summary>4 went back: A billed 2 of them and B, its correction, 1 of the same. C is no part of that chain and has the other 2.</summary>
    [SqlServerFact]
    public async Task A_chain_takes_of_a_return_what_its_largest_invoice_took_and_leaves_the_rest_to_another_invoice()
    {
        await using var run = await Run.StartAsync();
        var receipt = await TenReceivedAsync(run); var returned = await ReturnBeforeInvoiceAsync(run, receipt, "4");
        // An expense line keeps A open although the goods it bills all went back.
        var a = await RecordWithExpenseAsync(run, 2m);
        var b = await StoreRateInvoiceAsync(run, receipt, 1m, 35m, finalize: false, recordedOnly: true);
        var c = await StoreRateInvoiceAsync(run, receipt, 2m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryCloseAsync(run, a, receipt, returned, "SENTETIK-a"));
        Assert.Null(await TryCloseAsync(run, b, receipt, returned, "SENTETIK-b", a.Id));
        Assert.Null(await TryCloseAsync(run, c, receipt, returned, "SENTETIK-c"));
        await using var reading = run.Store(CompanyA);
        var closure = (await ((IPurchasingIncomingInvoiceStoreV1)reading.Store).FindIncomingInvoiceAsync(c.Id))!.Closure!;
        Assert.Equal((PurchaseInvoiceClosureKind.GoodsReturned, 2m), (closure.Kind, Assert.Single(closure.Returns).Quantity));
        var more = await StoreRateInvoiceAsync(run, receipt, 1m, 35m, finalize: false, recordedOnly: true);
        Assert.Equal(PurchaseIncomingInvoice.ReturnAlreadyUsed, await TryCloseAsync(run, more, receipt, returned, "SENTETIK-more"));
    }

    [SqlServerFact]
    public async Task A_waiting_invoice_closes_when_the_rest_of_its_goods_went_back_too()
    {
        await using var run = await Run.StartAsync();
        var receipt = await TenReceivedAsync(run);
        var first = await ReturnBeforeInvoiceAsync(run, receipt, "2");
        var old = await StoreRateInvoiceAsync(run, receipt, 10m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryCloseAsync(run, old, receipt, first, "SENTETIK-wait"));
        Assert.Equal(PurchaseIncomingInvoice.StateConflict, await CloseAllAsync([first], "SENTETIK-early"));
        var rest = await ReturnBeforeInvoiceAsync(run, receipt, "8");
        Assert.Equal("0", Assert.Single((await CorrectionAsync(run, old.Id)).Receipts).RemainingQuantity);
        Assert.Null(await CloseAllAsync([first, rest], "SENTETIK-all"));
        Assert.Equal("1,6,5", await StatusesAsync(run, old.Id));
        Assert.Null(await AwaitedAsync(run));

        async Task<string?> CloseAllAsync(Guid[] returns, string key)
        {
            await using var scope = run.Store(CompanyA);
            try
            {
                await ClosingWorkflow(run, scope).CloseAsync(old.Id, new("2", "SENTETIK kalanı da iade", [.. returns.Select(item =>
                    new PurchaseInvoiceReturnSelectionV1(receipt.OrderId, receipt.AcceptanceId, item))]), new(key, run.Correlation, null, AcceptanceTime));
                return null;
            }
            catch (PurchasingServiceException refused) { return refused.Code; }
        }
    }

    [SqlServerFact]
    public async Task An_order_without_a_known_price_leaves_the_expected_amount_unknown()
    {
        await using var run = await Run.StartAsync();
        var receipt = await InvoiceRateReceiptAsync(run); // No price on the order line.
        var returned = await ReturnBeforeInvoiceAsync(run, receipt, "1");
        var old = await StoreRateInvoiceAsync(run, receipt, 4m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryCloseAsync(run, old, receipt, returned, "SENTETIK-unpriced"));
        var view = await CorrectionAsync(run, old.Id);
        Assert.Equal((null, null, "3"), (view.ExpectedNet, view.Receipts[0].ExpectedNet, view.Receipts[0].RemainingQuantity));
    }

    private static Task<PurchaseInvoiceReceiptMatch> TenReceivedAsync(Run run) => InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit), 10m, "10");

    private static async Task<PurchaseIncomingInvoice> RecordWithExpenseAsync(Run run, decimal quantity)
    {
        var id = Guid.NewGuid(); var goods = new PurchaseInvoiceAmounts(quantity * 10m, quantity * 2m, 0m); var expense = new PurchaseInvoiceAmounts(5m, 1m, 0m);
        var amounts = new PurchaseInvoiceAmounts(goods.Net + 5m, goods.Vat + 1m, 0m);
        PurchaseInvoiceAmounts Functional(PurchaseInvoiceAmounts value) => new(value.Net * 35m, value.Vat * 35m, 0m);
        var invoice = PurchaseIncomingInvoice.Record(id, CompanyA, AcceptanceSupplier, AcceptanceAccount, InvoiceCostRateCurrency, InvoiceRateFunctionalCurrency, 2, 2, 35m,
            new(Guid.NewGuid(), 1, new string('a', 64), "SENTETIK-" + id.ToString("N"), Guid.NewGuid(), Day), amounts, Functional(amounts),
            [new(Guid.NewGuid(), 1, AcceptanceProduct, AcceptanceUnit, quantity, "material", "resale", 20m, goods, Functional(goods)),
                new(Guid.NewGuid(), 2, Guid.Empty, AcceptanceUnit, 1m, "Expense", "expense", 20m, expense, Functional(expense))],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, Day.AddDays(30), amounts.Payable, Functional(amounts).Payable)], run.Actor, AcceptanceTime);
        await using var scope = run.Store(CompanyA); var key = "expense-record-" + id.ToString("N");
        await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).RecordIncomingInvoiceAsync(invoice, run.Envelope(key), Hash(key), _ => Task.CompletedTask);
        return invoice;
    }

    /// <summary>Two orders, each with a waiting invoice, and one document that bills what stayed of both.</summary>
    private static async Task<(Guid[] Waiting, Guid Corrected)> TwoOrdersOneCorrectionAsync(Run run)
    {
        var receipts = new[] { await TenReceivedAsync(run), await TenReceivedAsync(run) }; var waiting = new List<Guid>();
        Assert.NotEqual(receipts[0].OrderId, receipts[1].OrderId);
        foreach (var receipt in receipts)
        {
            var returned = await ReturnBeforeInvoiceAsync(run, receipt, "2");
            var old = await StoreRateInvoiceAsync(run, receipt, 10m, 35m, finalize: false, recordedOnly: true);
            Assert.Null(await TryCloseAsync(run, old, receipt, returned, "SENTETIK-two-orders-" + old.Id.ToString("N")));
            waiting.Add(old.Id);
        }

        var id = Guid.NewGuid(); var line = new PurchaseInvoiceAmounts(80m, 16m, 0m); var amounts = new PurchaseInvoiceAmounts(160m, 32m, 0m);
        PurchaseInvoiceAmounts Functional(PurchaseInvoiceAmounts value) => new(value.Net * 35m, value.Vat * 35m, 0m);
        var invoice = PurchaseIncomingInvoice.Record(id, CompanyA, AcceptanceSupplier, AcceptanceAccount, InvoiceCostRateCurrency, InvoiceRateFunctionalCurrency, 2, 2, 35m,
            new(Guid.NewGuid(), 1, new string('a', 64), "SENTETIK-" + id.ToString("N"), Guid.NewGuid(), Day), amounts, Functional(amounts),
            [.. receipts.Select((_, index) => new PurchaseInvoiceLine(Guid.NewGuid(), index + 1, AcceptanceProduct, AcceptanceUnit, 8m, "material", "resale", 20m, line, Functional(line)))],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, Day.AddDays(30), amounts.Payable, Functional(amounts).Payable)], run.Actor, AcceptanceTime);
        await using var scope = run.Store(CompanyA); var key = "two-orders-record-" + id.ToString("N");
        await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).RecordIncomingInvoiceAsync(invoice, run.Envelope(key), Hash(key), _ => Task.CompletedTask);
        await using var matching = run.Store(CompanyA);
        _ = await InvoiceWorkflow(run, matching, new(_ => Task.CompletedTask), InvoiceMatchSource(matching, new())).MatchAsync(id,
            new("1", [.. receipts.Select((receipt, index) => new PurchaseInvoiceReceiptSelectionV1(invoice.Lines[index].Id, receipt.OrderId, receipt.AcceptanceId, "8"))]),
            new("SENTETIK-two-orders-match", run.Correlation, null, AcceptanceTime));
        return ([.. waiting], id);
    }

    /// <summary>Lets a test act between what the command read and what it writes.</summary>
    private sealed class AfterCorrectionRead(IPurchaseIncomingInvoiceMatchSourceV1 source, Func<Task> after) : IPurchaseIncomingInvoiceMatchSourceV1
    {
        public async Task<PurchaseInvoiceCorrectionSourceV1> ReadCorrectionAsync(PurchaseIncomingInvoice invoice, CancellationToken cancellationToken = default)
        {
            var read = await source.ReadCorrectionAsync(invoice, cancellationToken);
            await after();
            return read;
        }

        public Task<PurchaseIncomingInvoiceMatchSourceV1> ReadAsync(PurchaseIncomingInvoice invoice, IReadOnlyList<PurchaseInvoiceReceiptSelectionV1> selected,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private static async Task<PurchaseInvoiceCorrectionViewV1> CorrectionAsync(Run run, Guid invoice)
    {
        await using var scope = run.Store(CompanyA);
        return await ClosingWorkflow(run, scope).ReadCorrectionAsync(invoice);
    }

    private static async Task<string?> LinkAsync(Run run, Guid old, string version, Guid corrected, Func<Task>? afterRead = null, string? by = null)
    {
        await using var scope = run.Store(CompanyA); IPurchaseIncomingInvoiceMatchSourceV1 source = InvoiceMatchSource(scope, new());
        if (afterRead is not null) source = new AfterCorrectionRead(source, afterRead);
        try
        {
            await (by is not null ? ClosingWorkflow(run, scope, by) : InvoiceWorkflow(run, scope, new(_ => Task.CompletedTask), source)).LinkCorrectionAsync(old, new(version, corrected),
                new("SENTETIK-link-" + Guid.NewGuid().ToString("N"), run.Correlation, null, AcceptanceTime));
            return null;
        }
        catch (PurchasingServiceException refused) { return refused.Code; }
    }

    private static async Task<string?> SettleAsync(Run run, Guid old, string version, Guid corrected, bool byLinker = false, string key = "SENTETIK-settle",
        string by = "SENTETIK-invoice-closer")
    {
        await using var scope = run.Store(CompanyA);
        var service = byLinker ? InvoiceWorkflow(run, scope, new(_ => Task.CompletedTask), InvoiceMatchSource(scope, new())) : ClosingWorkflow(run, scope, by);
        try
        {
            await service.SettleCorrectionAsync(old, new(version, corrected, "SENTETIK kontrol edildi"), new(key + Guid.NewGuid().ToString("N"), run.Correlation, null, AcceptanceTime));
            return null;
        }
        catch (PurchasingServiceException refused) { return refused.Code; }
    }

    private static async Task FinalizeAsync(Run run, Guid invoice)
    {
        await using var scope = run.Store(CompanyA);
        await InvoiceWorkflow(run, scope, new(_ => Task.CompletedTask), InvoiceMatchSource(scope, new())).FinalizeAsync(invoice, new("2"),
            new("SENTETIK-final-" + invoice.ToString("N"), run.Correlation, null, AcceptanceTime));
    }

    private sealed record DebtFacts(int Events, decimal Bound, string EventInvoices, long OrderVersions)
    {
        public int OldEvents(Guid old) => EventInvoices.Contains(old.ToString("D"), StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private static async Task<DebtFacts> DebtFactsAsync(Run run) => new(
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OutboxMessages WHERE AggregateType=N'Purchasing.IncomingInvoice'"),
        await run.ScalarAsync<decimal>("SELECT ISNULL(SUM(Quantity),0) FROM purchasing.InvoiceReceiptBindings"),
        await run.ScalarAsync<string>("SELECT ISNULL(STRING_AGG(CONVERT(nvarchar(36),AggregateId),','),'') FROM purchasing.OutboxMessages WHERE AggregateType=N'Purchasing.IncomingInvoice'"),
        await run.ScalarAsync<long>("SELECT SUM(Version) FROM purchasing.PurchaseOrders"));

    private static Task<string> StatusesAsync(Run run, Guid invoice) => run.ScalarAsync<string>(
        "SELECT STRING_AGG(CONVERT(varchar(2),Status),',') WITHIN GROUP (ORDER BY Version) FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId=@id", ("@id", invoice));
}
