using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S10 offset fix on REAL SQL with the REAL host (Sales ledger, Finance cash cover, the
/// refund check): 100 000 paid, a 60 000 shipment and its 60 000 invoice. Paid by the same receipt → 40 000 refundable; closed
/// by an approved party offset → 100 000 (the cash was never used); 20 000 of it by offset → 60 000; and an offset approval and a
/// refund on the same customer are measured under the same customer-account lock (both orders deterministic, and at once).
/// SYNTHETIC: the offset rows are written as the offset approval writes them (under the lock it now takes). SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Cash_refund_after_a_party_offset_frees_the_offset_part_of_the_shipment_use_and_a_receipt_payment_does_not_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);

        // (a) The invoice is paid by allocating 60 000 of the 100 000 receipt: 40 000 refundable.
        var (byReceipt, receiptItem, receipt) = await OffsetCustomerAsync(run, "offset-a");
        await CashAllocate(run, receipt, "100000.00", (receiptItem, "60000"));
        Assert.Equal("40000", await RefundableAsync(run, byReceipt));

        // (b) The invoice is closed by a 60 000 party offset: the whole 100 000 is refundable.
        var (byOffset, offsetItem, _) = await OffsetCustomerAsync(run, "offset-b");
        Assert.Equal("40000", await RefundableAsync(run, byOffset));
        await ApplyOffsetAsync(run, byOffset, offsetItem, "60000");
        Assert.Equal("100000", await RefundableAsync(run, byOffset));

        // Partial: 20 000 of the invoice by offset → 60 000.
        var (partial, partialItem, _) = await OffsetCustomerAsync(run, "offset-p");
        await ApplyOffsetAsync(run, partial, partialItem, "20000");
        Assert.Equal("60000", await RefundableAsync(run, partial));
        Assert.Null(await RefundAsync(run, partial, "60000.00"));
        Assert.NotNull(await RefundAsync(run, partial, "0.01"));
    }

    [SqlServerFact]
    public async Task Cash_refund_and_a_party_offset_on_the_same_customer_are_measured_under_one_lock_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);

        // Offset first: it holds the account lock; the refund waits, then sees the freed 60 000 (100 000 passes).
        var (first, firstItem, _) = await OffsetCustomerAsync(run, "offset-race-1");
        await using (var offset = await OpenOffsetAsync(run, first, firstItem, "60000"))
        {
            var refund = RefundAsync(run, first, "100000.00");
            await WaitBlockedByAsync(run, offset.SessionId, refund);
            await offset.CommitAsync();
            Assert.Null(await refund);
        }

        // Refund first: it holds the lock and takes the 40 000 refundable; the offset waits, then commits; 60 000 more is then
        // refundable — never more than was paid in total.
        var (second, secondItem, _) = await OffsetCustomerAsync(run, "offset-race-2");
        await using (var refund = await OpenRefundAsync(run, second, "40000.00"))
        {
            Assert.Null(refund.Refusal);
            var offset = ApplyOffsetAsync(run, second, secondItem, "60000");
            await WaitBlockedByAsync(run, refund.SessionId, offset);
            await refund.CommitAsync();
            await offset;
        }

        Assert.Equal("60000", await RefundableAsync(run, second));
        Assert.NotNull(await RefundAsync(run, second, "60000.01"));

        // Both at once: whatever the order, the sum refunded never exceeds what was paid.
        var (third, thirdItem, _) = await OffsetCustomerAsync(run, "offset-race-3");
        await Task.WhenAll(RefundAsync(run, third, "40000.00"), ApplyOffsetAsync(run, third, thirdItem, "60000"));
        Assert.Equal("60000", await RefundableAsync(run, third));
        Assert.Equal(40000m, await RefundedAsync(run, third.Header.CompanyAccountId));
    }

    /// <summary>A cash customer who paid 100 000, a 60 000 shipment (covered) and its 60 000 invoice's open item.</summary>
    private static async Task<(SalesOrderDraft Order, Guid Item, Guid Receipt)> OffsetCustomerAsync(Run run, string key)
    {
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "1", "50000", key);
        var receipt = await CashReceipt(run, order, "100000.00");
        var vehicle = Vehicle(order, "1");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, vehicle)).Result);
        var invoice = await CashInvoice(run, order, order.Lines[0].Id, vehicle.ShipmentId, key + "-inv");
        var today = GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow);
        var item = await CashOpenItem(run, order, "60000", today.AddDays(30), invoice);
        return (order, item, receipt);
    }

    private static async Task<string> RefundableAsync(Run run, SalesOrderDraft order)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        await using var db = CashFinance(run);
        var company = new CompanyContext(); company.Set(CompanyA);
        var measure = await FinanceCustomerRefundCashUseGuard.MeasureAsync(db, company,
            scope.ServiceProvider.GetRequiredService<IFinanceCustomerCashUsePortV1>(), CompanyA, order.Header.PartyId,
            order.Header.CompanyAccountId, CashCurrency, GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow),
            CancellationToken.None);
        Assert.Equal(FinanceCustomerRefundCashUseGuard.MeasureStatus.Known, measure.Status);
        return FinancePartyCashCoverReadV1.Canonical(measure.Refundable!.Value);
    }

    private static async Task ApplyOffsetAsync(Run run, SalesOrderDraft order, Guid item, string amount)
    {
        await using var offset = await OpenOffsetAsync(run, order, item, amount);
        await offset.CommitAsync();
    }

    /// <summary>
    /// An offset approval as FinancePartyOffsetServiceV1 runs it now: serializable; the customer-account lock (the refund's
    /// and the payment gate's) first; then the approved offset and both items lowered, in the same transaction.
    /// </summary>
    private static async Task<OpenRefund> OpenOffsetAsync(Run run, SalesOrderDraft order, Guid item, string amount)
    {
        var payable = await CashOpenItem(run, order, amount, GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow)
            .AddDays(30), payable: true);
        var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var port = scope.ServiceProvider.GetRequiredService<IFinanceCustomerCashUsePortV1>();
        var db = CashFinance(run);
        var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.True(await FinanceCustomerRefundCashUseGuard.LockAsync(db, port, CompanyA, order.Header.CompanyAccountId, null,
            CancellationToken.None));
        var now = DateTimeOffset.UtcNow;
        db.PartyOffsets.Add(new FinancePartyOffsetRow
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, PartyId = order.Header.PartyId, CompanyAccountId = order.Header.CompanyAccountId,
            CurrencyId = CashCurrency, ReceivableOpenItemId = item, PayableOpenItemId = payable, AmountText = amount, OccurredOn = Day,
            Reason = "SENTETIK mahsup", Status = FinancePartyOffsetStatuses.Approved, ProposedBy = "SENTETIK-offset-maker",
            ProposedAtUtc = now, DecidedBy = "SENTETIK-offset-checker", DecidedAtUtc = now, Version = 2,
        });
        await db.SaveChangesAsync();
        foreach (var id in new[] { item, payable })
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE finance.OpenItems SET OutstandingAmountText = CAST(CAST(CAST(OutstandingAmountText "
                + "AS decimal(19, 4)) - CAST({0} AS decimal(19, 4)) AS decimal(19, 2)) AS varchar(64)), Version = Version + 1 WHERE Id = {1}",
                amount, id);
        }

        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "SELECT @@SPID";
        var session = Convert.ToInt16(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
        return new OpenRefund(scope, db, transaction, null, session);
    }
}
