using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>ALS-D157 on real SQL: an invoice of goods that went back before it came. SENTETIK.</summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_invoice_of_partly_returned_goods_makes_no_debt_and_waits_until_the_corrected_one_is_matched()
    {
        await using var run = await Run.StartAsync();
        var receipt = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit));
        var invoice = await StoreRateInvoiceAsync(run, receipt, 4m, 35m, finalize: false, recordedOnly: true);
        var returned = await ReturnBeforeInvoiceAsync(run, receipt, "2");
        Assert.Equal(("PurchaseInvoice", returned, "2"), await AwaitedAsync(run));

        await using var scope = run.Store(CompanyA);
        var service = InvoiceWorkflow(run, scope, new(_ => Task.CompletedTask), InvoiceMatchSource(scope, new()));
        var metadata = new PurchasingCommandMetadata("SENTETIK-returned-match", run.Correlation, null, AcceptanceTime);
        // Received 4, returned 2, billed 4: only 2 can be matched and the other 2 may not become a difference to approve.
        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => service.MatchAsync(invoice.Id,
            new("1", [new(invoice.Lines[0].Id, receipt.OrderId, receipt.AcceptanceId, "2")]), metadata));
        Assert.Equal((409, PurchaseIncomingInvoice.ReturnedGoodsBilled), (refused.Status, refused.Code));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceReceiptBindings"));

        // The recorder may not decide it; another person may. The invoice stays open, waits for a corrected one and owes nothing.
        var close = new PurchaseIncomingInvoiceCloseRequestV1("1", "SENTETIK düzeltilmiş fatura istendi", [new(receipt.OrderId, receipt.AcceptanceId, returned)]);
        Assert.Equal(PurchaseIncomingInvoice.MakerChecker, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            service.CloseAsync(invoice.Id, close, metadata with { IdempotencyKey = "SENTETIK-close-maker" }))).Code);
        Assert.Equal(1L, await run.ScalarAsync<long>("SELECT MAX(Version) FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId=@id", ("@id", invoice.Id)));
        await using var closing = run.Store(CompanyA);
        var closer = ClosingWorkflow(run, closing);
        var closed = await closer.CloseAsync(invoice.Id, close, metadata with { IdempotencyKey = "SENTETIK-close" });
        Assert.Equal((PurchaseIncomingInvoiceStatus.AwaitingCorrection, PurchaseInvoiceClosureKind.CorrectedInvoiceExpected), (closed.Invoice.Status, closed.Invoice.Closure!.Kind));
        Assert.Equal((2m, receipt.AcceptanceId), (Assert.Single(closed.Invoice.Closure.Returns).Quantity, closed.Invoice.Closure.Returns[0].AcceptanceId));
        Assert.True((await closer.CloseAsync(invoice.Id, close, metadata with { IdempotencyKey = "SENTETIK-close" })).IsReplay);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OutboxMessages WHERE AggregateId=@id", ("@id", invoice.Id)));
        Assert.Equal(("PurchaseInvoice", returned, "2"), await AwaitedAsync(run)); // The corrected invoice has not come yet.

        // It comes for the 2 that stayed: no difference, and the return waits for nothing any more.
        var corrected = await StoreRateInvoiceAsync(run, receipt, 2m, 35m, finalize: false, recordedOnly: true);
        await using var matching = run.Store(CompanyA);
        var matched = await InvoiceWorkflow(run, matching, new(_ => Task.CompletedTask), InvoiceMatchSource(matching, new())).MatchAsync(corrected.Id,
            new("1", [new(corrected.Lines[0].Id, receipt.OrderId, receipt.AcceptanceId, "2")]), metadata with { IdempotencyKey = "SENTETIK-corrected" });
        Assert.Empty(matched.Invoice.Restore().Variances);
        Assert.Null(await AwaitedAsync(run));
    }

    [SqlServerFact]
    public async Task An_invoice_of_wholly_returned_goods_closes_with_its_reason_and_the_closure_migration_keeps_it()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddPurchaseInvoiceClosure().DownOperations[0]).Sql;
        var receipt = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit));
        var invoice = await StoreRateInvoiceAsync(run, receipt, 4m, 35m, finalize: false, recordedOnly: true);
        var returned = await ReturnBeforeInvoiceAsync(run, receipt, "4");
        await run.ExecuteAsync(guard);

        await using var scope = run.Store(CompanyA);
        var service = ClosingWorkflow(run, scope);
        var metadata = new PurchasingCommandMetadata("SENTETIK-whole-other", run.Correlation, null, AcceptanceTime);
        // A return of another order explains nothing.
        Assert.Equal(PurchaseIncomingInvoice.SourceMismatch, (await Assert.ThrowsAsync<PurchasingServiceException>(() => service.CloseAsync(invoice.Id,
            new("1", "SENTETIK", [new(Guid.NewGuid(), receipt.AcceptanceId, returned)]), metadata))).Code);
        var closed = await service.CloseAsync(invoice.Id, new("1", "SENTETIK malın tamamı iade edildi", [new(receipt.OrderId, receipt.AcceptanceId, returned)]),
            metadata with { IdempotencyKey = "SENTETIK-whole" });
        Assert.Equal(PurchaseInvoiceClosureKind.GoodsReturned, closed.Invoice.Closure!.Kind);
        Assert.Null(await AwaitedAsync(run));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=@id AND EventType=N'purchasing.incoming-invoice.close.recorded.v1'",
            ("@id", invoice.Id.ToString())));

        Assert.Equal(52692, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions WHERE Status=5"));
    }

    [SqlServerFact]
    public async Task One_return_closes_one_invoice_once_also_when_two_people_close_at_the_same_time()
    {
        await using var run = await Run.StartAsync();
        var receipt = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit));
        var first = await StoreRateInvoiceAsync(run, receipt, 3m, 35m, finalize: false, recordedOnly: true);
        var second = await StoreRateInvoiceAsync(run, receipt, 3m, 35m, finalize: false, recordedOnly: true);
        var returned = await ReturnBeforeInvoiceAsync(run, receipt, "3");

        // Both invoices bill 3 pieces and only 3 went back: whoever comes second is refused, the invoice stays open.
        var answers = await Task.WhenAll(new[] { first, second }.Select(invoice => Task.Run(() => TryCloseAsync(run, invoice, receipt, returned, "SENTETIK-race"))));
        Assert.Single(answers, answer => answer is null);
        var refused = Assert.Single(answers, answer => answer is not null);
        Assert.Contains(refused, new[] { PurchaseIncomingInvoice.ReturnAlreadyUsed, PurchasingProblemCodesV1.LineBusy, PurchasingStoreCodes.ConcurrentChange });
        var open = answers[0] is null ? second : first;
        Assert.Equal(PurchaseIncomingInvoice.ReturnAlreadyUsed, await TryCloseAsync(run, open, receipt, returned, "SENTETIK-after"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions WHERE Status=5"));
        Assert.Equal(1L, await run.ScalarAsync<long>("SELECT MAX(Version) FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId=@id", ("@id", open.Id)));
    }

    [SqlServerFact]
    public async Task A_partly_used_return_keeps_its_rest_for_the_next_invoice_and_a_used_one_no_longer_counts_as_unbilled()
    {
        await using var run = await Run.StartAsync();
        var receipt = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit));
        var returned = await ReturnBeforeInvoiceAsync(run, receipt, "3");
        var two = await StoreRateInvoiceAsync(run, receipt, 2m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryCloseAsync(run, two, receipt, returned, "SENTETIK-two"));
        Assert.Equal(("PurchaseInvoice", returned, "1"), await AwaitedAsync(run)); // 3 went back, 2 are explained.

        // One piece is left: it closes an invoice of 1, not one of 2 as a whole.
        var one = await StoreRateInvoiceAsync(run, receipt, 1m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryCloseAsync(run, one, receipt, returned, "SENTETIK-one"));
        Assert.Null(await AwaitedAsync(run));
        var more = await StoreRateInvoiceAsync(run, receipt, 1m, 35m, finalize: false, recordedOnly: true);
        Assert.Equal(PurchaseIncomingInvoice.ReturnAlreadyUsed, await TryCloseAsync(run, more, receipt, returned, "SENTETIK-more"));

        // 4 received, 3 back and explained: 2 billed for the 1 that stayed is an ordinary difference for an approver, not returned goods.
        var last = await StoreRateInvoiceAsync(run, receipt, 2m, 35m, finalize: false, recordedOnly: true);
        await using var matching = run.Store(CompanyA);
        var matched = await InvoiceWorkflow(run, matching, new(_ => Task.CompletedTask), InvoiceMatchSource(matching, new())).MatchAsync(last.Id,
            new("1", [new(last.Lines[0].Id, receipt.OrderId, receipt.AcceptanceId, "1")]), new("SENTETIK-last", run.Correlation, null, AcceptanceTime));
        Assert.Contains(matched.Invoice.Restore().Variances, item => item is { Kind: "Quantity", Expected: 1m, Actual: 2m });
    }

    /// <summary>Received 4, returned 2. The invoice of 4 is closed, its correction is wrong again.</summary>
    [SqlServerFact]
    public async Task A_second_wrong_invoice_closes_only_after_the_one_it_corrects_and_frees_nothing_for_another_invoice()
    {
        await using var run = await Run.StartAsync();
        var receipt = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit));
        var returned = await ReturnBeforeInvoiceAsync(run, receipt, "2");
        var first = await BillAsync(4m);
        Assert.Null(await CloseAsync(first, null));
        var second = await BillAsync(1m);
        Assert.Equal(PurchaseIncomingInvoice.ReturnAlreadyUsed, await CloseAsync(second, null));
        foreach (var wrong in new[] { Guid.NewGuid(), (await BillAsync(4m)).Id }) // Unknown, and not closed.
            Assert.Equal(PurchaseIncomingInvoice.PreviousNotAwaitingCorrection, await CloseAsync(second, wrong));
        Assert.Null(await CloseAsync(second, first.Id));
        Assert.Equal(("PurchaseInvoice", returned, "2"), await AwaitedAsync(run)); // The return still explains two pieces, once.

        // The second one billed a single returned piece. The other piece is no new right for an invoice outside the chain.
        var third = await BillAsync(2m);
        Assert.Equal(PurchaseIncomingInvoice.ReturnAlreadyUsed, await CloseAsync(third, null));
        Assert.Equal(PurchaseIncomingInvoice.PreviousNotAwaitingCorrection, await CloseAsync(third, first.Id)); // Only the last one is open.
        Assert.Null(await CloseAsync(third, second.Id));
        await using (var reading = run.Store(CompanyA))
        {
            var closure = (await ((IPurchasingIncomingInvoiceStoreV1)reading.Store).FindIncomingInvoiceAsync(third.Id))!.Closure!;
            Assert.Equal((PurchaseInvoiceClosureKind.CorrectedInvoiceExpected, (Guid?)second.Id, 2m), (closure.Kind, closure.PreviousInvoiceId, Assert.Single(closure.Returns).Quantity));
        }

        // The right invoice of the 2 that stayed is matched without a difference; after it nothing corrects the chain any more.
        var right = await BillAsync(2m); var late = await BillAsync(4m);
        await using var matching = run.Store(CompanyA);
        var matched = await InvoiceWorkflow(run, matching, new(_ => Task.CompletedTask), InvoiceMatchSource(matching, new())).MatchAsync(right.Id,
            new("1", [new(right.Lines[0].Id, receipt.OrderId, receipt.AcceptanceId, "2")]), new("SENTETIK-right", run.Correlation, null, AcceptanceTime));
        Assert.Empty(matched.Invoice.Restore().Variances);
        Assert.Null(await AwaitedAsync(run));
        Assert.Equal(PurchaseIncomingInvoice.PreviousNotAwaitingCorrection, await CloseAsync(late, third.Id));

        Task<PurchaseIncomingInvoice> BillAsync(decimal quantity) => StoreRateInvoiceAsync(run, receipt, quantity, 35m, finalize: false, recordedOnly: true);
        Task<string?> CloseAsync(PurchaseIncomingInvoice invoice, Guid? previous) =>
            TryCloseAsync(run, invoice, receipt, returned, "SENTETIK-chain-" + Guid.NewGuid().ToString("N"), previous);
    }

    [SqlServerFact]
    public async Task A_return_of_one_receipt_never_closes_the_invoice_of_another_receipt_whose_goods_are_still_here()
    {
        await using var run = await Run.StartAsync();
        var back = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit));
        var kept = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit));
        var returned = await ReturnBeforeInvoiceAsync(run, back, "4");
        var invoice = await StoreRateInvoiceAsync(run, kept, 4m, 35m, finalize: false, recordedOnly: true);

        Assert.Equal(PurchaseIncomingInvoice.ReturnOfOtherReceipt, await TryCloseAsync(run, invoice, back with { AcceptanceId = kept.AcceptanceId }, returned, "SENTETIK-other"));
        Assert.Equal(PurchaseIncomingInvoice.SourceMismatch, await TryCloseAsync(run, invoice, kept, returned, "SENTETIK-other-order"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions WHERE Status=5"));
        Assert.Equal(("PurchaseInvoice", returned, "4"), await AwaitedAsync(run));

        // The goods that stayed are owed and their invoice is matched as usual.
        await using var matching = run.Store(CompanyA);
        var matched = await InvoiceWorkflow(run, matching, new(_ => Task.CompletedTask), InvoiceMatchSource(matching, new())).MatchAsync(invoice.Id,
            new("1", [new(invoice.Lines[0].Id, kept.OrderId, kept.AcceptanceId, "4")]), new("SENTETIK-kept", run.Correlation, null, AcceptanceTime));
        Assert.Empty(matched.Invoice.Restore().Variances);
    }

    /// <summary>What the page offers is what the command takes: the open rest of a return, of this supplier and these goods, while the invoice is open.</summary>
    [SqlServerFact]
    public async Task The_closure_options_of_an_invoice_are_the_returns_its_closing_command_accepts()
    {
        await using var run = await Run.StartAsync();
        var receipt = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit));
        var other = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit));
        var returned = await ReturnBeforeInvoiceAsync(run, receipt, "3");
        var others = await ReturnBeforeInvoiceAsync(run, other, "1");
        var two = await StoreRateInvoiceAsync(run, receipt, 2m, 35m, finalize: false, recordedOnly: true);
        var one = await StoreRateInvoiceAsync(run, receipt, 1m, 35m, finalize: false, recordedOnly: true);
        // Both orders are this supplier's and this product's: which receipt the invoice is for is the person's choice, so both are offered.
        Assert.Equal([(returned, receipt.AcceptanceId, "3", null), (others, other.AcceptanceId, "1", null)],
            (await OfferedAsync(two)).OrderByDescending(item => item.Open, StringComparer.Ordinal)); // Recorded at the same fixed time.
        // A return on another account of the same supplier, or in another currency, is none of this invoice's.
        foreach (var column in new[] { "CompanyAccountId", "CurrencyId" })
        {
            var value = await run.ScalarAsync<Guid>($"SELECT {column} FROM purchasing.PurchaseOrders WHERE Id=@id", ("@id", other.OrderId));
            await run.ExecuteAsync($"UPDATE purchasing.PurchaseOrders SET {column} = NEWID() WHERE Id = '{other.OrderId:D}'");
            Assert.Equal([(returned, receipt.AcceptanceId, "3", null)], await OfferedAsync(two));
            await run.ExecuteAsync($"UPDATE purchasing.PurchaseOrders SET {column} = '{value:D}' WHERE Id = '{other.OrderId:D}'");
            Assert.Equal(2, (await OfferedAsync(two)).Count());
        }
        // Goods the invoice does not have are not offered.
        await run.ExecuteAsync($"UPDATE purchasing.PurchaseOrderLines SET ProductId = NEWID() WHERE OrderId = '{other.OrderId:D}'");
        Assert.Equal([(returned, receipt.AcceptanceId, "3", null)], await OfferedAsync(two));
        Assert.Null(await TryCloseAsync(run, two, receipt, returned, "SENTETIK-options-two"));
        Assert.Empty(await OfferedAsync(two)); // Closed: nothing more to choose.
        Assert.Equal([(returned, receipt.AcceptanceId, "1", null)], await OfferedAsync(one));
        Assert.Null(await TryCloseAsync(run, one, receipt, returned, "SENTETIK-options-one"));
        Assert.Empty(await OfferedAsync(await StoreRateInvoiceAsync(run, receipt, 1m, 35m, finalize: false, recordedOnly: true))); // Used up.

        // A return whose record does not say which goods went back is shown with that reason, and the command refuses it for the same one.
        var unknown = await HundredReceivedEightyInvoicedAsync(run);
        var unclear = await ReturnBeforeInvoiceAsync(run, unknown, "20");
        var rest = await StoreRateInvoiceAsync(run, unknown, 20m, 35m, finalize: false, recordedOnly: true);
        Assert.Equal([(unclear, unknown.AcceptanceId, "20", PurchaseIncomingInvoice.ReturnedGoodsSourceUnknown)], await OfferedAsync(rest));
        Assert.Equal(PurchaseIncomingInvoice.ReturnedGoodsSourceUnknown, await TryCloseAsync(run, rest, unknown, unclear, "SENTETIK-options-unknown"));

        async Task<IEnumerable<(Guid Return, Guid Receipt, string Open, string? Blocked)>> OfferedAsync(PurchaseIncomingInvoice invoice)
        {
            await using var scope = run.Store(CompanyA);
            var company = new CompanyContext(); company.Set(CompanyA);
            var workspace = new PurchaseIncomingInvoiceWorkspace(scope.Context, company, new NumberTestUser { UserId = run.Actor },
                new NumberTestAuthority(run.Actor, CompanyA), InvoiceWorkflow(run, scope, new(_ => Task.CompletedTask), InvoiceMatchSource(scope, new())));
            var page = await workspace.ClosureOptionsAsync(invoice.Id, 0);
            Assert.False(page.HasNext);
            return page.Items.Select(item => (item.SupplierReturnId, item.GoodsAcceptanceId, item.OpenQuantity, item.BlockedCode));
        }
    }

    /// <summary>Null when the invoice was closed, otherwise the refusal's code.</summary>
    private static async Task<string?> TryCloseAsync(Run run, PurchaseIncomingInvoice invoice, PurchaseInvoiceReceiptMatch receipt, Guid returned, string key,
        Guid? previous = null)
    {
        await using var scope = run.Store(CompanyA);
        try
        {
            await ClosingWorkflow(run, scope).CloseAsync(invoice.Id, new("1", "SENTETIK mal geri gitti", [new(receipt.OrderId, receipt.AcceptanceId, returned)], previous),
                new(key + invoice.Id.ToString("N"), run.Correlation, null, AcceptanceTime));
            return null;
        }
        catch (PurchasingServiceException refused) { return refused.Code; }
    }

    private static PurchaseIncomingInvoiceWorkflow ClosingWorkflow(Run run, StoreScope scope, string manager = "SENTETIK-invoice-closer")
    {
        var company = new CompanyContext(); company.Set(CompanyA);
        var correlation = new CorrelationContext(); correlation.Set(run.Correlation, null, SourceChannels.Web, null, null);
        return new(company, new NumberTestUser { UserId = manager }, new NumberTestAuthority(manager, CompanyA), correlation,
            (IPurchasingIncomingInvoiceStoreV1)scope.Store, TimeProvider.System, matching: InvoiceMatchSource(scope, new()));
    }

    /// <summary>The two records the return command leaves for goods no invoice billed: the receipt step and the return, one id.</summary>
    private static async Task<Guid> ReturnBeforeInvoiceAsync(Run run, PurchaseInvoiceReceiptMatch receipt, string quantity,
        PurchaseSupplierReturnCostAllocationV1? split = null, bool onOrder = true)
    {
        var id = Guid.NewGuid(); var key = "returned-before-" + id.ToString("N");
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        if (onOrder) await using (var connection = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await connection.OpenAsync();
            await using var transaction = (DbTransaction)await connection.BeginTransactionAsync();
            await using var owner = await PurchaseReceiptAdjustmentParticipant.EnlistAsync(connection, transaction, CompanyA,
                scope.ServiceProvider.GetRequiredService<IAuditEventCollector>(), scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>());
            var version = await run.ScalarAsync<long>("SELECT Version FROM purchasing.PurchaseOrders WHERE Id=@id", ("@id", receipt.OrderId));
            await owner.StageAsync(new(CompanyA, id, receipt.OrderId, receipt.AcceptanceId, version.ToString(System.Globalization.CultureInfo.InvariantCulture),
                quantity, false, true, "SENTETIK iade", AcceptanceTime.AddMinutes(10), PurchaseReceiptAdjustmentCodesV1.CommandName, AcceptanceHash(key)),
                Envelope(key, "returned-before"));
            await transaction.CommitAsync();
        }

        var undo = decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture);
        await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnStore>().SaveNewAsync(new(id, Guid.NewGuid(), receipt.OrderId, receipt.OrderLineId,
            receipt.AcceptanceId, Guid.NewGuid(), PurchaseSupplierReturnStatus.Recorded, "Free", undo, PurchaseSupplierReturnCostBasis.InvoiceUnitCost,
            10m, false, "SENTETIK iade", AcceptanceTime, onOrder ? 1 : null, onOrder ? undo : null, split,
            split?.InvoicedSources.Select(source => new PurchaseSupplierReturnInvoiceSourceLabelV1(source.SourceEventId, Guid.NewGuid(), Guid.NewGuid(), "SENTETIK", 1)).ToArray()), run.Envelope(key), Hash(key), PurchaseSupplierReturnCommandsV1.CreateV1);
        return id;
    }

    private static async Task<(string, Guid, string?)?> AwaitedAsync(Run run)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var rows = await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().AwaitingAsync(GoymenERP.BuildingBlocks.Security.RecordVisibilityV1.All, 0, 26);
        return rows.Count == 0 ? null : (Assert.Single(rows).Awaits, rows[0].SupplierReturnId, rows[0].Quantity);
    }
}
