using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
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

/// <summary>
/// ALS-D170 on real SQL: ten received, eight invoiced and two sent back by a return that does not say which. The two parts are written by one
/// person, approved by another, and only then read by the advance, the later invoice and the return invoice. SENTETIK.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    private const string ShareWriter = "SENTETIK-pay-yazan";
    private const string ShareApprover = "SENTETIK-pay-onaylayan";

    [SqlServerFact]
    public async Task Both_parts_of_a_return_written_by_one_and_approved_by_another_free_only_their_own_part_of_the_advance()
    {
        await using var run = await Run.StartAsync();
        var untouched = await TenReceivedTwoReturnedAsync(run);
        // 2+0: two of the goods that stayed still wait for an invoice. 1+1: one does. 0+2: none.
        await PartsAsync("2", "0", (PurchaseOrderAdvanceStateV1.Open, 24m), "2");
        await PartsAsync("1", "1", (PurchaseOrderAdvanceStateV1.Open, 12m), "1");
        await PartsAsync("0", "2", (PurchaseOrderAdvanceStateV1.FullyInvoiced, null), null);

        // Without an approval the order next to them waits as before, and says for how much.
        var facts = await FactsAsync(run, untouched.Receipt.OrderId);
        Assert.Equal((24m, 24m), (facts.UninvoicedAmount, facts.HeldAmount));
        var hold = Assert.Single(facts.Holds!);
        Assert.Equal((untouched.ReturnId, 2m, PurchaseOrderAdvanceHoldReasonsV1.ReturnSourceUnknown), (hold.SupplierReturnId, hold.Quantity!.Value, hold.ReasonCode));

        async Task PartsAsync(string invoiced, string uninvoiced, (PurchaseOrderAdvanceStateV1, decimal?) after, string? toBill)
        {
            var (receipt, invoiceId, returnId) = await TenReceivedTwoReturnedAsync(run);
            var key = $"parts-{invoiced}-{uninvoiced}"; var before = await StockAndOrderAsync(run, receipt);
            var asked = await WritePartsAsync(run, receipt, returnId, invoiced, uninvoiced, invoiced == "0" ? [] : [invoiceId], key);
            var item = Assert.Single(asked.Order.Returns);
            Assert.Equal((PurchaseReturnShareStatesV1.Waiting, "2", "2"), (item.State, item.MaximumInvoiced, item.MaximumUninvoiced));
            // The writer sees that somebody else approves; the approver sees the button.
            Assert.Equal((false, true), (Assert.Single(item.Claims).CanApprove, Assert.Single(item.Claims).CanRefuse));
            Assert.True(Assert.Single(Assert.Single((await ShareCallAsync(run, ShareApprover, service => service.GetReturnSharesAsync(receipt.OrderId))).Returns).Claims).CanApprove);
            // A written part changes nothing before the approval.
            Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 24m), await StateAsync(run, receipt.OrderId));
            Assert.NotNull((await FactsAsync(run, receipt.OrderId)).Holds);

            var decided = await DecidePartsAsync(run, ShareApprover, receipt.OrderId, asked.ClaimId, key + "-ok");
            Assert.Equal(PurchaseReturnShareStatesV1.Approved, Assert.Single(decided.Order.Returns).State);
            Assert.Equal(after, await StateAsync(run, receipt.OrderId));
            Assert.Null((await FactsAsync(run, receipt.OrderId)).Holds);
            Assert.Equal(toBill, await ToBillAsync(run, returnId));

            // The same keys again write nothing: neither a movement nor a second freeing of the advance.
            Assert.True((await WritePartsAsync(run, receipt, returnId, invoiced, uninvoiced, invoiced == "0" ? [] : [invoiceId], key)).IsReplay);
            Assert.True((await DecidePartsAsync(run, ShareApprover, receipt.OrderId, asked.ClaimId, key + "-ok")).IsReplay);
            Assert.Equal(before, await StockAndOrderAsync(run, receipt));
            Assert.Equal((2, after), (await ShareStepsAsync(run, receipt.OrderId), await StateAsync(run, receipt.OrderId)));

            // An invoice may come for the goods that stayed, and for no more.
            var left = after.Item2 is { } amount ? amount / 12m : 0m;
            var more = await StoreRateInvoiceAsync(run, receipt, left + 1m, 35m, finalize: false, recordedOnly: true);
            Assert.Equal(PurchaseIncomingInvoice.SourceMismatch, await TryMatchAsync(run, more, receipt, (left + 1m).ToString("0", System.Globalization.CultureInfo.InvariantCulture)));
            if (left == 0m) return;
            var rest = await StoreRateInvoiceAsync(run, receipt, left, 35m, finalize: false, recordedOnly: true);
            Assert.Null(await TryMatchAsync(run, rest, receipt, left.ToString("0", System.Globalization.CultureInfo.InvariantCulture), finalize: true));
            Assert.Equal((PurchaseOrderAdvanceStateV1.FullyInvoiced, null), await StateAsync(run, receipt.OrderId));
            Assert.Equal(toBill, await ToBillAsync(run, returnId));
        }
    }

    [SqlServerFact]
    public async Task Parts_of_a_return_beyond_its_documents_by_the_same_person_or_after_a_change_are_not_approved()
    {
        await using var run = await Run.StartAsync();
        var (receipt, invoiceId, returnId) = await TenReceivedTwoReturnedAsync(run, invoiced: 5m);
        Assert.Equal((422, PurchaseReturnShares.Exceeds), await RefusedAsync(() => WritePartsAsync(run, receipt, returnId, "2", "1", [invoiceId], "too-much")));
        Assert.Equal((422, PurchaseReturnShares.Exceeds), await RefusedAsync(() => WritePartsAsync(run, receipt, returnId, "1", "0", [invoiceId], "too-little")));
        Assert.Equal((422, PurchaseReturnShares.EvidenceMissing), await RefusedAsync(() => WritePartsAsync(run, receipt, returnId, "1", "1", [], "no-invoice")));
        Assert.Equal(0, await ShareStepsAsync(run, receipt.OrderId));

        var asked = await WritePartsAsync(run, receipt, returnId, "0", "2", [], "asked");
        Assert.Equal((409, PurchaseReturnShares.Pending), await RefusedAsync(() => WritePartsAsync(run, receipt, returnId, "1", "1", [invoiceId], "second")));
        Assert.Equal((409, PurchaseReturnShares.SamePerson), await RefusedAsync(() => DecidePartsAsync(run, ShareWriter, receipt.OrderId, asked.ClaimId, "self")));
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 60m), await StateAsync(run, receipt.OrderId));

        // Another invoice is finalised between the two: the written parts are of another day.
        _ = await StoreRateInvoiceAsync(run, receipt with { ReceiptAdjustments = [new(returnId, 2m, true)], OrderVersion = receipt.OrderVersion + 1 }, 1m, 35m, finalize: true);
        Assert.Equal((409, PurchaseReturnShares.Changed), await RefusedAsync(() => DecidePartsAsync(run, ShareApprover, receipt.OrderId, asked.ClaimId, "late")));
        var refused = await DecidePartsAsync(run, ShareApprover, receipt.OrderId, asked.ClaimId, "refuse", approved: false);
        Assert.Equal("Refused", Assert.Single(Assert.Single(refused.Order.Returns).Claims).State);
        var again = await WritePartsAsync(run, receipt, returnId, "2", "0", [invoiceId], "again");
        _ = await DecidePartsAsync(run, ShareApprover, receipt.OrderId, again.ClaimId, "again-approved");
        Assert.Equal((409, PurchaseReturnShares.AlreadyKnown), await RefusedAsync(() => WritePartsAsync(run, receipt, returnId, "0", "2", [], "known")));
        Assert.Equal(4, await ShareStepsAsync(run, receipt.OrderId));
    }

    [SqlServerFact]
    public async Task Two_approvals_of_one_written_share_leave_one_step_and_the_foreign_company_sees_nothing()
    {
        await using var run = await Run.StartAsync();
        var (receipt, invoiceId, returnId) = await TenReceivedTwoReturnedAsync(run);
        var asked = await WritePartsAsync(run, receipt, returnId, "1", "1", [invoiceId], "race");
        var answers = await Task.WhenAll(Enumerable.Range(0, 2).Select(async index =>
        {
            try { return (await DecidePartsAsync(run, ShareApprover, receipt.OrderId, asked.ClaimId, "race-" + index)).IsReplay ? "replay" : "approved"; }
            catch (PurchasingServiceException refused) { return refused.Status + " " + refused.Code; }
        }));
        Assert.Single(answers, answer => answer == "approved");
        Assert.All(answers.Where(answer => answer != "approved"), answer => Assert.StartsWith("409 ", answer, StringComparison.Ordinal));
        Assert.Equal((2, (PurchaseOrderAdvanceStateV1.Open, (decimal?)12m)), (await ShareStepsAsync(run, receipt.OrderId), await StateAsync(run, receipt.OrderId)));
        Assert.Equal(404, (await Assert.ThrowsAsync<PurchasingServiceException>(() => ShareCallAsync(run, ShareApprover,
            service => service.GetReturnSharesAsync(receipt.OrderId), CompanyB))).Status);
    }

    [SqlServerFact]
    public async Task The_AddSupplierReturnShares_migrations_Down_passes_with_an_ordinary_return_and_refuses_while_a_written_share_exists()
    {
        await using var run = await Run.StartAsync(); var guard = Assert.IsType<SqlOperation>(new AddSupplierReturnShares().DownOperations[0]).Sql;
        var (receipt, _, returnId) = await TenReceivedTwoReturnedAsync(run);
        await run.ExecuteAsync(guard);
        _ = await WritePartsAsync(run, receipt, returnId, "0", "2", [], "down");
        Assert.Equal(52762, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await ShareStepsAsync(run, receipt.OrderId));
    }

    private static async Task<(PurchaseInvoiceReceiptMatch Receipt, Guid InvoiceId, Guid ReturnId)> TenReceivedTwoReturnedAsync(Run run, decimal invoiced = 8m)
    {
        var receipt = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit), 10m, "10") with { AcceptedQuantity = 10m, ReceiptAdjustments = [] };
        var invoice = await StoreRateInvoiceAsync(run, receipt, invoiced, 35m, finalize: true);
        return (receipt, invoice.Id, await ReturnBeforeInvoiceAsync(run, receipt, "2"));
    }

    private static async Task<PurchaseReturnShareResponseV1> WritePartsAsync(Run run, PurchaseInvoiceReceiptMatch receipt, Guid returnId, string invoiced, string uninvoiced,
        Guid[] invoices, string key)
    {
        var version = await run.ScalarAsync<long>("SELECT Version FROM purchasing.PurchaseOrders WHERE Id=@id", ("@id", receipt.OrderId));
        return await ShareCallAsync(run, ShareWriter, service => service.RequestReturnShareAsync(receipt.OrderId, new(version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            returnId, receipt.AcceptanceId, invoiced, uninvoiced, "SENTETIK-IRS-1", invoices, "SENTETIK irsaliye ve fatura okundu"), Meta(run, key)));
    }

    private static Task<PurchaseReturnShareResponseV1> DecidePartsAsync(Run run, string actor, Guid order, Guid claim, string key, bool approved = true) =>
        ShareCallAsync(run, actor, service => service.DecideReturnShareAsync(order, claim, new(approved, approved ? null : "SENTETIK ret"), Meta(run, key)));

    private static Task<int> ShareStepsAsync(Run run, Guid order) =>
        run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.SupplierReturnShareSteps WHERE OrderId = @id", ("@id", order));

    private static async Task<(int Movements, long Version)> StockAndOrderAsync(Run run, PurchaseInvoiceReceiptMatch receipt) =>
        (await run.ScalarAsync<int>("SELECT (SELECT COUNT(*) FROM inventory.Movements) + (SELECT COUNT(*) FROM purchasing.PurchaseReceiptAdjustments) + (SELECT COUNT(*) FROM purchasing.PurchaseSupplierReturns)"),
            await run.ScalarAsync<long>("SELECT Version FROM purchasing.PurchaseOrders WHERE Id=@id", ("@id", receipt.OrderId)));

    /// <summary>What still waits for a return invoice of this return; null when nothing does.</summary>
    private static async Task<string?> ToBillAsync(Run run, Guid returnId)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        return (await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().AwaitingAsync(GoymenERP.BuildingBlocks.Security.RecordVisibilityV1.All, 0, 26))
            .SingleOrDefault(row => row.SupplierReturnId == returnId)?.Quantity;
    }

    private static async Task<(int, string)> RefusedAsync(Func<Task> call)
    {
        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(call);
        return (refused.Status, refused.Code);
    }

    private static async Task<T> ShareCallAsync<T>(Run run, string actor, Func<IPurchaseReturnShareServiceV1, Task<T>> call, Guid? company = null)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        var context = services.GetRequiredService<ICompanyContext>(); context.Set(company ?? CompanyA);
        var correlation = services.GetRequiredService<ICorrelationContext>(); correlation.Set(run.Correlation, null, SourceChannels.Web, "127.0.0.1", "SENTETIK-agent");
        return await call(new PurchasingService(context, new NumberTestUser { UserId = actor }, new RevisionAuthority(blind: false), correlation,
            services.GetRequiredService<IPurchasingPartyAccountPortV1>(), null, services.GetRequiredService<PurchaseUnitVerifier>(),
            services.GetRequiredService<IPurchasingStore>(), new PurchasingServiceBindings(), TimeProvider.System));
    }
}
