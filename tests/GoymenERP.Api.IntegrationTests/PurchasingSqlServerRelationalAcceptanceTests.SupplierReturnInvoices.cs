using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-080 on real SQL: a genuine receipt and purchase invoice, a recorded physical return and the return invoice against them.
/// The amounts are the calculator's (80 net, 2 VAT, 1 withheld for 4 units).
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_supplier_return_invoice_bills_each_returned_share_once_and_its_pending_amount_ends_with_the_Finance_acceptance()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddSupplierReturnInvoices().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard); // Nothing recorded yet: the Down is free.

        // 4 units (5 kg) billed at 80 net; 3 units (3.75 kg) go back.
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 5m);
        var original = await StoreReturnCostInvoiceAsync(run, receipt, 4m, 80m);
        var returned = await StoreRecordedReturnAsync(run, receipt, 3m, 3.75m);
        var waiting = await PendingAsync(run, original.Id);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 60.75m), (waiting.State, waiting.PendingPayable)); // 60 + 1.50 - 0.75
        await ReturnedToTheOrderAsync();

        var line = new PurchaseSupplierReturnInvoiceLineRequestV1(Guid.NewGuid(), 1, original.Lines[0].Id,
            [new(returned.ReturnId, returned.ReturnLineId, 3m, 3.75m)]);
        var early = await Assert.ThrowsAsync<PurchasingRuleException>(() => CreateReturnInvoiceAsync(run, Guid.NewGuid(), original.Id, line, "too-early"));
        Assert.Equal(PurchaseSupplierReturnInvoice.OriginalNotAccepted, early.Code);
        await AcknowledgeOriginalAsync(run, original.Id);

        var tooMuch = line with { Shares = [new(returned.ReturnId, returned.ReturnLineId, 3.5m, 3.75m)] };
        Assert.Equal(PurchaseSupplierReturnInvoice.SourceMismatch, (await Assert.ThrowsAsync<PurchasingRuleException>(() =>
            CreateReturnInvoiceAsync(run, Guid.NewGuid(), original.Id, tooMuch, "too-much"))).Code);
        Assert.Equal((0, 0, 0), await ReturnInvoiceCountsAsync(run));

        var id = Guid.NewGuid();
        var created = await CreateReturnInvoiceAsync(run, id, original.Id, line, "create");
        var replay = await CreateReturnInvoiceAsync(run, id, original.Id, line, "create");
        Assert.True(replay is { IsReplay: true, Invoice.Version: 2 } && !created.IsReplay);
        Assert.Equal((1, 1, 1), await ReturnInvoiceCountsAsync(run));
        Assert.Equal(PurchaseSupplierReturnInvoice.SourceMismatch, (await Assert.ThrowsAsync<PurchasingRuleException>(() =>
            CreateReturnInvoiceAsync(run, Guid.NewGuid(), original.Id, line with { LineId = Guid.NewGuid() }, "second-document"))).Code);

        // The database itself refuses a second living document for the share, a self approval and an official number on a draft.
        Assert.Equal(2601, await SqlErrorAsync("""
            INSERT purchasing.SupplierReturnInvoices (CompanyId, ReturnInvoiceId, OriginalInvoiceId, SupplierPartyId, CurrencyId, Status, Version, PreparedBy, SnapshotJson, RecordedAtUtc)
            SELECT CompanyId, @other, OriginalInvoiceId, SupplierPartyId, CurrencyId, 1, 1, PreparedBy, '{}', RecordedAtUtc FROM purchasing.SupplierReturnInvoices WHERE ReturnInvoiceId = @id;
            INSERT purchasing.SupplierReturnInvoiceShares (CompanyId, ReturnInvoiceId, SupplierReturnLineId, OriginalInvoiceLineId, SupplierReturnId, OriginalInvoiceId, GoodsAcceptanceId, Quantity, QuantityKg, Released)
            SELECT CompanyId, @other, SupplierReturnLineId, OriginalInvoiceLineId, SupplierReturnId, OriginalInvoiceId, GoodsAcceptanceId, 1, 1, 0 FROM purchasing.SupplierReturnInvoiceShares WHERE ReturnInvoiceId = @id;
            """));
        Assert.Equal(547, await SqlErrorAsync("UPDATE purchasing.SupplierReturnInvoices SET Status = 2, PayableAmount = 1, ApprovedBy = PreparedBy WHERE ReturnInvoiceId = @id"));
        Assert.Equal(547, await SqlErrorAsync("UPDATE purchasing.SupplierReturnInvoices SET OfficialDocumentNo = N'X' WHERE ReturnInvoiceId = @id"));
        Assert.Equal(52624, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);

        // Another company sees neither the document nor the invoice.
        await using (var foreign = run.Factory.Services.CreateAsyncScope())
        {
            foreign.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyB);
            Assert.Null(await foreign.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().FindAsync(id));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                foreign.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnPendingReadPortV1>().ReadAsync(CompanyB, [original.Id]));
        }

        // A cancelled document gives its share back.
        await StepAsync(id, PurchaseSupplierReturnInvoiceCommandsV1.Cancel, "cancel", run.Actor,
            (invoice, now) => invoice.Cancel(2, run.Actor, "SENTETIK yanlış belge", now));
        // The goods are still gone: the amount keeps waiting, once, now without a document.
        var released = await PendingAsync(run, original.Id);
        Assert.Equal((60.75m, (Guid?)null), (released.PendingPayable, Assert.Single(released.Returns).ReturnInvoiceId));
        await ReturnedToTheOrderAsync();
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.SupplierReturnInvoiceShares WHERE ReturnInvoiceId = @id AND Released = 1", ("@id", id)));
        var second = Guid.NewGuid();
        await CreateReturnInvoiceAsync(run, second, original.Id, line with { LineId = Guid.NewGuid() }, "create-2");
        await ReturnedToTheOrderAsync(second);
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var repriced = await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().RepriceAsync(second, 2,
                run.Envelope("return-invoice-price"), Hash("return-invoice-price"), _ => Task.CompletedTask);
            Assert.Equal((3L, new PurchaseInvoiceAmounts(60m, 1.5m, 0.75m)), (repriced!.Invoice!.Version, Assert.Single(repriced.Invoice.LineAmounts!).Amounts));
        }

        var checker = Guid.NewGuid().ToString("D");
        PurchaseSupplierReturnInvoiceOfficialIdentity identity = new("SENTETIK-IADE-1", new(2026, 12, 22), Guid.NewGuid());
        PurchaseSupplierReturnInvoiceOfficialLine[] Official(PurchaseSupplierReturnInvoice invoice, decimal vat) => [new(invoice.Lines[0].Id, 3m, new(60m, vat, 0.75m))];
        await StepAsync(second, PurchaseSupplierReturnInvoiceCommandsV1.Approve, "approve", checker, (invoice, now) => invoice.Approve(3, checker, now));
        await StepAsync(second, PurchaseSupplierReturnInvoiceCommandsV1.RecordDifference, "difference", run.Actor, (invoice, now) =>
            invoice.RecordDifference(4, identity, Official(invoice, 1.51m), "SENTETIK tedarikçi farklı yuvarladı", run.Actor, now));
        await StepAsync(second, PurchaseSupplierReturnInvoiceCommandsV1.Finalize, "finalize", run.Actor, (invoice, now) =>
            invoice.Finalize(5, identity, Official(invoice, 1.5m), run.Actor, now));
        var pending = await PendingAsync(run, original.Id);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 60.75m), (pending.State, pending.PendingPayable));
        Assert.Equal((second, 3.75m), (Assert.Single(pending.Returns).ReturnInvoiceId, pending.Returns[0].QuantityKg));
        await ReturnedToTheOrderAsync(second);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OutboxMessages WHERE AggregateId = @id AND EventType = 'purchasing.supplier-return-invoice.finalized.v1'"
            + " AND CAST(JSON_VALUE(PayloadJson, '$.payable') AS decimal(18,2)) = 60.75", ("@id", second)));

        // Finance accepts the document on its own connection after the held amount was read and before the accepted documents are: it counts once.
        var acceptance = new BeforeAcceptedReturnsRead(() => StepAsync(second, PurchaseSupplierReturnInvoiceCommandsV1.AcknowledgeFinance, "finance", run.Actor,
            (invoice, now) => invoice.AcknowledgeFinance(6, second, now)));
        var between = await OrderSharesAsync(run, CompanyA, original.Id, acceptance);
        Assert.True(acceptance.Ran);
        Assert.Equal((60.75m, 0m), (between.Orders!.Sum(item => item.ReturnedAmount), between.UnprovenReturnedAmount));
        Assert.Equal([second], between.ReturnInvoiceIds);
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None, (await PendingAsync(run, original.Id)).State);
        await StepAsync(second, PurchaseSupplierReturnInvoiceCommandsV1.AcknowledgeFinance, "finance", run.Actor,
            (_, _) => throw new InvalidOperationException("A repeated acknowledgement is only read back."));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None, (await PendingAsync(run, original.Id)).State);
        // FNS-D277: nothing waits any more, but Finance must still know whose part the accepted return took.
        await ReturnedToTheOrderAsync(second);
        // Eight accepted commands, eight attempts, eight audit events.
        Assert.Equal((2, 2, 8), await ReturnInvoiceCountsAsync(run));
        Assert.Equal(8, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = 'Purchasing.SupplierReturnInvoice'"));

        async Task ReturnedToTheOrderAsync(params Guid[] documents)
        {
            var answer = await OrderSharesAsync(run, CompanyA, original.Id);
            Assert.Equal((60.75m, 0m), (answer.Orders!.Single(item => item.PurchaseOrderId == receipt.Match.OrderId).ReturnedAmount, answer.UnprovenReturnedAmount));
            Assert.Equal(documents, answer.ReturnInvoiceIds);
        }

        async Task<int> SqlErrorAsync(string sql) => (await Assert.ThrowsAsync<SqlException>(() =>
            run.ExecuteAsync("SET XACT_ABORT ON; BEGIN TRANSACTION; " + sql + " COMMIT;", ("@id", id), ("@other", Guid.NewGuid())))).Number;

        async Task StepAsync(Guid document, string command, string key, string actor, Action<PurchaseSupplierReturnInvoice, DateTimeOffset> step)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            Assert.NotNull(await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().MutateAsync(document, command,
                run.Envelope("return-invoice-" + key, actor: actor), Hash("return-invoice-" + key), step, _ => Task.CompletedTask));
        }
    }

    [SqlServerFact]
    public async Task Two_supplier_return_invoices_of_one_line_approved_at_once_never_consume_the_same_kurus()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 5m);
        var original = await StoreReturnCostInvoiceAsync(run, receipt, 4m, 10.01m);
        await AcknowledgeOriginalAsync(run, original.Id);
        var documents = new List<Guid>();
        foreach (var step in new[] { "a", "b" })
        {
            var returned = await StoreRecordedReturnAsync(run, receipt, 2m, 2.5m);
            documents.Add(Guid.NewGuid());
            var created = await CreateReturnInvoiceAsync(run, documents[^1], original.Id, new(Guid.NewGuid(), 1, original.Lines[0].Id,
                [new(returned.ReturnId, returned.ReturnLineId, 2m, 2.5m)]), "race-" + step);
            Assert.Equal(5.01m, created.Invoice!.LineAmounts![0].Amounts.Net); // Both halves round up while neither is approved.
        }

        var checker = Guid.NewGuid().ToString("D");
        var approved = await Task.WhenAll(documents.Select(ApproveAsync));
        var winner = Assert.Single(approved, item => item.Refusal is null).Id;
        var loser = documents.Single(id => id != winner);
        if (approved.Single(item => item.Id == loser).Refusal != PurchaseSupplierReturnInvoice.AmountsStale)
            Assert.Equal(PurchaseSupplierReturnInvoice.AmountsStale, (await ApproveAsync(loser)).Refusal); // It only lost the lock: now it is stale.

        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var repriced = await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().RepriceAsync(loser, 2,
            run.Envelope("race-reprice"), Hash("race-reprice"), _ => Task.CompletedTask);
        Assert.Equal(5.00m, repriced!.Invoice!.LineAmounts![0].Amounts.Net);
        Assert.Equal(10.01m + 2m - 1m, (await PendingAsync(run, original.Id)).PendingPayable);

        async Task<(Guid Id, string? Refusal)> ApproveAsync(Guid id)
        {
            await using var own = run.Factory.Services.CreateAsyncScope();
            own.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var key = "race-approve-" + Guid.NewGuid().ToString("N");
            try
            {
                await own.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().MutateAsync(id,
                    PurchaseSupplierReturnInvoiceCommandsV1.Approve, run.Envelope(key, actor: checker), Hash(key),
                    (invoice, now) => invoice.Approve(2, checker, now), _ => Task.CompletedTask);
                return (id, null);
            }
            catch (PurchasingRuleException exception) { return (id, exception.Code); }
            catch (PurchasingStoreException exception) { return (id, exception.Code); }
        }
    }

    [SqlServerFact]
    public async Task A_quantity_return_bills_the_invoice_price_and_waits_only_while_two_invoices_price_the_goods_differently()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
        // A label return records kilograms, so its purchase quantity is known on a kilogram line. The order's price is not the invoice's.
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET UnitIsKilogram = 1, UnitPrice = 109375, PriceUnitId = UnitId WHERE LineId = @line",
            ("@line", receipt.Match.OrderLineId));
        var original = await StoreReturnCostInvoiceAsync(run, receipt, 2m, 200_000m, vat: 40_000m, withholding: 0m); // 100.000 per kg
        await AcknowledgeOriginalAsync(run, original.Id);
        Assert.Null(await BilledPriceAsync()); // Half of the receipt is not invoiced: the physical return keeps the order's price.
        var returned = await StoreRecordedReturnAsync(run, receipt, 0.32m, 0.32m, quantityReturn: true);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 38_400m), await HeldAsync());

        var id = Guid.NewGuid();
        var created = (await CreateReturnInvoiceAsync(run, id, original.Id, new(Guid.NewGuid(), 1, original.Lines[0].Id,
            [new(returned.ReturnId, returned.ReturnLineId, 0.32m, 0.32m)]), "quantity-return")).Invoice!;
        Assert.Null(created.Review);
        Assert.Equal(new PurchaseInvoiceAmounts(32_000m, 6_400m, 0m), Assert.Single(created.LineAmounts!).Amounts);

        // The rest of the receipt arrives on a dearer invoice: which one billed these goods is not guessed.
        await StoreReturnCostInvoiceAsync(run, receipt, 2m, 218_750m, vat: 43_750m, withholding: 0m); // 109.375 per kg
        Assert.Null(await BilledPriceAsync());
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 42_000m), await HeldAsync());
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var repriced = (await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().RepriceAsync(id, created.Version,
            run.Envelope("quantity-return-reprice"), Hash("quantity-return-reprice"), _ => Task.CompletedTask))!.Invoice!;
        Assert.Null(repriced.LineAmounts);
        Assert.Equal([32_000m, 35_000m], repriced.Review!.Select(item => item.Calculated));
        Assert.All(repriced.Review!, item => Assert.Equal((PurchaseSupplierReturnInvoiceReviewReasons.QuantityReturnPriceUndecided, repriced.Lines[0].Id),
            (item.Reason, item.LineId)));

        async Task<(string, decimal?)> HeldAsync() => await PendingAsync(run, original.Id) is var pending ? (pending.State, pending.PendingPayable) : default;

        async Task<PurchaseSupplierReturnBilledPriceV1?> BilledPriceAsync()
        {
            await using var own = run.Factory.Services.CreateAsyncScope();
            own.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            return await own.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnStore>().FindBilledPriceAsync(receipt.Match.AcceptanceId);
        }
    }

    [SqlServerFact]
    public async Task A_return_before_the_invoice_takes_its_recorded_weight_off_the_billed_kilograms()
    {
        await using var run = await Run.StartAsync();
        // Four lengths, 400 kg weighed, 30 per kg; one of 120 kg goes back.
        // The other three were invoiced: 280 kg, 8,400. The next one back weighs 80 kg.
        var (receipt, before) = await ReceiptAsync(true);
        var rest = await StoreReturnCostInvoiceAsync(run, receipt, 3m, 8_400m, vat: 0m, withholding: 0m);
        await AcknowledgeOriginalAsync(run, rest.Id);
        var after = await StoreRecordedReturnAsync(run, receipt, 1m, 80m);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 2_400m), await HeldAsync(rest.Id));
        Assert.Equal(2_400m, Assert.Single((await BillAsync(rest, after, 80m)).LineAmounts!).Amounts.Net);

        // A bill of all four is not matched once the return is deducted; matched before it, all 400 kg are its weight.
        var refused = await Assert.ThrowsAsync<PurchasingRuleException>(() => StoreReturnCostInvoiceAsync(run, receipt, 4m, 12_000m, vat: 0m, withholding: 0m));
        Assert.Equal(PurchaseIncomingInvoice.SourceMismatch, refused.Code);
        (receipt, _) = await ReceiptAsync(false);
        var whole = await StoreReturnCostInvoiceAsync(run, receipt, 4m, 12_000m, vat: 0m, withholding: 0m);
        await AcknowledgeOriginalAsync(run, whole.Id);
        before = await StoreRecordedReturnAsync(run, receipt, 1m, 120m);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 3_600m), await HeldAsync(whole.Id));
        Assert.Equal(3_600m, Assert.Single((await BillAsync(whole, before, 120m)).LineAmounts!).Amounts.Net);

        // Two of the three that were left: 280 × 2 ÷ 3 = 186.667 kg (ALS-D122), so 80 kg of 5,600 are 2,400.00.
        (receipt, _) = await ReceiptAsync(true);
        var part = await StoreReturnCostInvoiceAsync(run, receipt, 2m, 5_600m, vat: 0m, withholding: 0m);
        await AcknowledgeOriginalAsync(run, part.Id);
        await DeclareEqualAsync(run, part);
        after = await StoreRecordedReturnAsync(run, receipt, 1m, 80m);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 2_400m), await HeldAsync(part.Id));
        Assert.Equal(2_400m, Assert.Single((await BillAsync(part, after, 80m)).LineAmounts!).Amounts.Net);

        async Task<(ReturnCostReceipt, PurchaseSupplierReturnDraft)> ReceiptAsync(bool returned)
        {
            var seeded = await SeedReturnInvoiceCostReceiptAsync(run, 400m);
            await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET UnitIsKilogram = 0, UnitPrice = 30, PriceUnitId = @kg WHERE LineId = @line",
                ("@kg", SettingsUnitIdentitiesV1.Kilogram), ("@line", seeded.Match.OrderLineId));
            var first = returned ? await StoreRecordedReturnAsync(run, seeded, 1m, 120m) : null!;
            return (seeded with { Match = seeded.Match with { AcceptedQuantity = 4m, Kilograms = new(false, 400m),
                ReceiptAdjustments = returned ? [new(first.ReturnId, 1m, true)] : [] } }, first);
        }

        async Task<(string, decimal?)> HeldAsync(Guid invoice) =>
            await PendingAsync(run, invoice) is var pending ? (pending.State, pending.PendingPayable) : default;

        async Task<PurchaseSupplierReturnInvoiceSnapshot> BillAsync(PurchaseIncomingInvoice invoice, PurchaseSupplierReturnDraft item, decimal kilograms) =>
            (await CreateReturnInvoiceAsync(run, Guid.NewGuid(), invoice.Id, new(Guid.NewGuid(), 1, invoice.Lines[0].Id,
                [new(item.ReturnId, item.ReturnLineId, 1m, kilograms)]), "by-weight-" + item.ReturnId.ToString("N"))).Invoice!;
    }

    [SqlServerFact]
    public async Task An_ordinary_return_of_a_line_priced_by_weight_is_held_and_billed_by_its_kilograms()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 400m);
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET UnitIsKilogram = 0, UnitPrice = 30, PriceUnitId = @kg WHERE LineId = @line",
            ("@kg", SettingsUnitIdentitiesV1.Kilogram), ("@line", receipt.Match.OrderLineId));
        // Four lengths, 400 kg weighed, 12,000: 30 per kg, and 3,000 per length if they were equally heavy.
        var original = await StoreReturnCostInvoiceAsync(run, receipt with { Match = receipt.Match with { AcceptedQuantity = 4m, Kilograms = new(false, 400m) } }, 4m, 12_000m,
            vat: 0m, withholding: 0m);
        await AcknowledgeOriginalAsync(run, original.Id);
        var heavy = await StoreRecordedReturnAsync(run, receipt, 1m, 120m);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 3_600m), await HeldAsync());
        var light = await StoreRecordedReturnAsync(run, receipt, 1m, 80m);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 6_000m), await HeldAsync());
        foreach (var (returned, kilograms, net) in new[] { (heavy, 120m, 3_600m), (light, 80m, 2_400m) })
        {
            var created = (await CreateReturnInvoiceAsync(run, Guid.NewGuid(), original.Id, new(Guid.NewGuid(), 1, original.Lines[0].Id,
                [new(returned.ReturnId, returned.ReturnLineId, 1m, kilograms)]), "by-kilogram-" + returned.ReturnId.ToString("N"))).Invoice!;
            Assert.Null(created.Review);
            Assert.Equal(new PurchaseInvoiceAmounts(net, 0m, 0m), Assert.Single(created.LineAmounts!).Amounts);
        }

        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 6_000m), await HeldAsync());

        async Task<(string, decimal?)> HeldAsync() => await PendingAsync(run, original.Id) is var pending ? (pending.State, pending.PendingPayable) : default;
    }

    [SqlServerFact]
    public async Task The_billed_price_of_a_receipt_is_the_finalised_invoices_own_net_price()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
        await StoreReturnCostInvoiceAsync(run, receipt, 4m, 160m);
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var store = scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnStore>();
        Assert.Equal(new PurchaseSupplierReturnBilledPriceV1(40m, false, 40m), await store.FindBilledPriceAsync(receipt.Match.AcceptanceId));
        Assert.Null(await store.FindBilledPriceAsync(Guid.NewGuid()));
    }

    [SqlServerFact]
    public async Task A_return_without_a_recorded_quantity_is_billed_with_an_entered_quantity_and_its_reason_and_no_second_movement()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 5m);
        var original = await StoreReturnCostInvoiceAsync(run, receipt, 4m, 80m);
        await AcknowledgeOriginalAsync(run, original.Id);
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET UnitIsKilogram = 0, UnitPrice = 20, PriceUnitId = UnitId WHERE LineId = @line", ("@line", receipt.Match.OrderLineId));
        var returned = await StoreRecordedReturnAsync(run, receipt, 3m, 3.75m, quantityReturn: true); // A label return: kilograms only.
        var movements = await MovementsAsync();
        Assert.Equal(81m, (await PendingAsync(run, original.Id)).PendingPayable); // The quantity is unknown: all four billed units wait.

        PurchaseSupplierReturnInvoiceLineRequestV1 Line(PurchaseSupplierReturnDraft source, decimal quantity, decimal kilograms, string? reason) =>
            new(Guid.NewGuid(), 1, original.Lines[0].Id, [new(source.ReturnId, source.ReturnLineId, quantity, kilograms, reason)]);
        const string why = "SENTETIK irsaliyede 3 adet";
        await RefusedAsync(Line(returned, 3m, 3.75m, null), "no-reason");
        await RefusedAsync(Line(returned, 5m, 3.75m, why), "more-than-billed");
        await RefusedAsync(Line(returned, 3m, 3.76m, why), "more-kilograms");
        // Priced by weight (SAT-D536): the kilograms count. This bill recorded none, so the document waits and the whole line stays held.
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET PriceUnitId = @kg WHERE LineId = @line", ("@kg", SettingsUnitIdentitiesV1.Kilogram), ("@line", receipt.Match.OrderLineId));
        var byWeight = (await PendingAsync(run, original.Id)).PendingPayable;
        var weighed = (await CreateReturnInvoiceAsync(run, Guid.NewGuid(), original.Id, Line(returned, 3m, 3.75m, "SENTETIK agirlik"), "by-weight")).Invoice!;
        Assert.Equal((null, PurchaseSupplierReturnInvoiceReviewReasons.BilledWeightUnknown), (weighed.LineAmounts, Assert.Single(weighed.Review!).Reason));
        Assert.Equal((81m, 81m), (byWeight, (await PendingAsync(run, original.Id)).PendingPayable));
        await CancelAsync(weighed);
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET PriceUnitId = UnitId WHERE LineId = @line", ("@line", receipt.Match.OrderLineId));

        // The order has no price: the invoice's own price decides, so what is held stays known.
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET UnitPrice = NULL, PriceUnitId = NULL WHERE LineId = @line", ("@line", receipt.Match.OrderLineId));
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 81m),
            await PendingAsync(run, original.Id) is var held ? (held.State, held.PendingPayable) : default);
        var unpriced = (await CreateReturnInvoiceAsync(run, Guid.NewGuid(), original.Id, Line(returned, 3m, 3.75m, "SENTETIK fiyatsiz"), "unpriced")).Invoice!;
        Assert.Equal(("SENTETIK fiyatsiz", 81m), (unpriced.Lines[0].Sources[0].QuantityReason, unpriced.Lines[0].Sources[0].PayableBeforeEntry));
        await CancelAsync(unpriced);

        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET UnitPrice = 20, PriceUnitId = UnitId WHERE LineId = @line", ("@line", receipt.Match.OrderLineId));

        var id = Guid.NewGuid();
        var line = Line(returned, 3m, 3.75m, why);
        var created = await CreateReturnInvoiceAsync(run, id, original.Id, line, "entered");
        Assert.True((await CreateReturnInvoiceAsync(run, id, original.Id, line, "entered")).IsReplay);
        Assert.Equal((3m, why), (created.Invoice!.Lines[0].Quantity, created.Invoice.Lines[0].Sources[0].QuantityReason));
        Assert.Null(created.Invoice.Review);
        Assert.Equal(81m, created.Invoice.Lines[0].Sources[0].PayableBeforeEntry); // The approver sees 81 before and 60.75 after the entry.
        Assert.Equal(new PurchaseInvoiceAmounts(60m, 1.5m, 0.75m), Assert.Single(created.Invoice.LineAmounts!).Amounts);
        Assert.Equal(60.75m, (await PendingAsync(run, original.Id)).PendingPayable);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = 'Purchasing.SupplierReturnInvoice' "
            + "AND CHARINDEX(@why, AfterJson) > 0", ("@why", why)));

        Assert.Equal(PurchaseSupplierReturnInvoice.MakerChecker, (await Assert.ThrowsAsync<PurchasingRuleException>(() => ApproveAsync(run.Actor, "own"))).Code);
        var checker = Guid.NewGuid().ToString("D");
        Assert.Equal(PurchaseSupplierReturnInvoiceStatus.Approved, (await ApproveAsync(checker, "checker"))!.Invoice!.Status);

        // One unit is left on the invoice; a recorded quantity is never replaced by an entered one.
        var second = await StoreRecordedReturnAsync(run, receipt, 1m, 1.25m, quantityReturn: true);
        await RefusedAsync(Line(second, 2m, 1.25m, why), "more-than-left");
        // Two documents at once for the one unit left: only one of them gets it.
        var third = await StoreRecordedReturnAsync(run, receipt, 1m, 1.25m, quantityReturn: true);
        var raced = await Task.WhenAll(new[] { second, third }.Select(async item =>
        {
            try { await CreateReturnInvoiceAsync(run, Guid.NewGuid(), original.Id, Line(item, 1m, 1.25m, why), "race-" + item.ReturnId.ToString("N")); return true; }
            catch (Exception exception) when (exception is PurchasingRuleException or PurchasingStoreException) { return false; }
        }));
        Assert.Single(raced, won => won);
        Assert.Equal(4m, await run.ScalarAsync<decimal>("SELECT SUM(Quantity) FROM purchasing.SupplierReturnInvoiceShares WHERE Released = 0"));

        // The return gets another recorded quantity afterwards: the approved document stops before finalisation and says why.
        await run.ExecuteAsync("UPDATE purchasing.PurchaseSupplierReturns SET LineagePartsJson = JSON_MODIFY(LineagePartsJson, '$[0].supplierPieceQuantity', 2) WHERE ReturnId = @id",
            ("@id", returned.ReturnId));
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var stopped = await Assert.ThrowsAsync<PurchasingRuleException>(() => scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>()
                .MutateAsync(id, PurchaseSupplierReturnInvoiceCommandsV1.Finalize, run.Envelope("entered-finalize"), Hash("entered-finalize"),
                    (invoice, now) => invoice.Finalize(3, new("SENTETIK-IADE-ADET", new(2026, 12, 22), null),
                        [new(invoice.Lines[0].Id, 3m, new(60m, 1.5m, 0.75m))], run.Actor, now), _ => Task.CompletedTask));
            Assert.Equal(PurchaseSupplierReturnInvoice.EnteredQuantityDiffers, stopped.Code);
        }

        var recorded = await StoreRecordedReturnAsync(run, receipt, 1m, 1.25m);
        await RefusedAsync(Line(recorded, 1m, 1.25m, why), "recorded-quantity");
        Assert.Equal(movements, await MovementsAsync());

        Task<int> MovementsAsync() => run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements");

        async Task CancelAsync(PurchaseSupplierReturnInvoiceSnapshot document)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var key = "cancel-" + document.Id.ToString("N");
            await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().MutateAsync(document.Id, PurchaseSupplierReturnInvoiceCommandsV1.Cancel,
                run.Envelope(key), Hash(key), (invoice, now) => invoice.Cancel(invoice.Version, run.Actor, "SENTETIK", now), _ => Task.CompletedTask);
        }

        async Task RefusedAsync(PurchaseSupplierReturnInvoiceLineRequestV1 asked, string key) => Assert.Equal(PurchaseSupplierReturnInvoice.SourceMismatch,
            (await Assert.ThrowsAsync<PurchasingRuleException>(() => CreateReturnInvoiceAsync(run, Guid.NewGuid(), original.Id, asked, key))).Code);

        async Task<PurchaseSupplierReturnInvoiceWriteResultV1?> ApproveAsync(string actor, string key)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            return await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().MutateAsync(id, PurchaseSupplierReturnInvoiceCommandsV1.Approve,
                run.Envelope("entered-approve-" + key, actor: actor), Hash("entered-approve-" + key), (invoice, now) => invoice.Approve(2, actor, now), _ => Task.CompletedTask);
        }
    }

    private static async Task<PurchaseSupplierReturnDraft> StoreRecordedReturnAsync(Run run, ReturnCostReceipt receipt, decimal quantity, decimal kilograms,
        bool quantityReturn = false)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var (line, movement) = (Guid.NewGuid(), Guid.NewGuid());
        // The shape the return command stores: a label return names its receipt part and no undo quantity.
        var draft = new PurchaseSupplierReturnDraft(Guid.NewGuid(), line, receipt.Match.OrderId, receipt.Match.OrderLineId,
            receipt.Match.AcceptanceId, movement, PurchaseSupplierReturnStatus.Recorded, "Free", kilograms,
            PurchaseSupplierReturnCostBasis.InvoiceUnitCost, 16m, false, "SENTETIK iade", AcceptanceTime,
            quantityReturn ? null : 1, quantityReturn ? null : quantity,
            SourceLabelId: quantityReturn ? Guid.NewGuid() : null, LineageMode: quantityReturn ? PurchaseSupplierReturnLineageModeV1.Quantity : null,
            LineageParts: quantityReturn ? [new(receipt.Match.AcceptanceId, receipt.Match.OrderId, receipt.Match.OrderLineId, line, movement, kilograms,
                PurchaseSupplierReturnCostBasis.InvoiceUnitCost, 16m)] : null);
        var key = "recorded-return-" + draft.ReturnId.ToString("N");
        await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnStore>().SaveNewAsync(draft, run.Envelope(key), Hash(key),
            PurchaseSupplierReturnCommandsV1.CreateV1);
        return draft;
    }

    private static async Task AcknowledgeOriginalAsync(Run run, Guid invoiceId)
    {
        await using var scope = run.Store(CompanyA);
        var key = "return-invoice-original-ack-" + invoiceId.ToString("N");
        await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).MutateIncomingInvoiceAsync(invoiceId, PurchaseIncomingInvoiceCommandsV1.AcknowledgeFinance,
            run.Envelope(key), Hash(key), [], (invoice, _) =>
            {
                invoice.AcknowledgeFinance(invoice.Version, invoice.AdmissionId!.Value, AcceptanceTime.AddMinutes(1));
                return Task.CompletedTask;
            }, _ => Task.CompletedTask);
    }

    private static async Task<PurchaseSupplierReturnInvoiceWriteResultV1> CreateReturnInvoiceAsync(Run run, Guid id, Guid original,
        PurchaseSupplierReturnInvoiceLineRequestV1 line, string key)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        return await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().CreateAsync(id, original, [line],
            run.Envelope("return-invoice-" + key), Hash("return-invoice-" + key), _ => Task.CompletedTask);
    }

    private static async Task<PurchaseSupplierReturnPendingV1> PendingAsync(Run run, Guid invoiceId)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        return Assert.Single(await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnPendingReadPortV1>().ReadAsync(CompanyA, [invoiceId]));
    }

    private static async Task<(int Documents, int Shares, int Attempts)> ReturnInvoiceCountsAsync(Run run) => (
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.SupplierReturnInvoices"),
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.SupplierReturnInvoiceShares"),
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.SupplierReturnInvoiceAttempts"));

    /// <summary>Runs one other person's step right before the statement that lists the accepted return invoices of an original.</summary>
    private sealed class BeforeAcceptedReturnsRead(Func<Task> step) : DbCommandInterceptor
    {
        public bool Ran { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            var text = command.CommandText;
            if (!Ran && text.Contains("FROM [purchasing].[SupplierReturnInvoices]", StringComparison.Ordinal) && text.Contains("[Status] = 4", StringComparison.Ordinal))
            {
                Ran = true;
                await step();
            }
            return result;
        }
    }
}
