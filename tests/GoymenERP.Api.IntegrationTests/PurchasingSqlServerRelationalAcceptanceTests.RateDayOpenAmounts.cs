using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Xunit;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// FNS-D283: the receipts of the day in a foreign currency wait for its control rate until an invoice is matched to them; an
    /// unpriced receipt makes the whole answer unknown, never smaller.
    /// </summary>
    [SqlServerFact]
    public async Task A_rate_days_open_purchase_amount_is_its_unmatched_foreign_receipts_and_unknown_when_one_has_no_price()
    {
        await using var run = await Run.StartAsync();
        var receipt = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit));
        // The receipt's day is the business day it was recorded on; the service below was accepted on another day.
        var received = PurchaseIncomingInvoiceMatchSource.BusinessDay(await run.ScalarAsync<DateTimeOffset>(
            "SELECT RecordedAtUtc FROM purchasing.PurchaseAcceptanceShares WHERE AcceptanceId=@id", ("@id", receipt.AcceptanceId)));
        Assert.NotEqual(Day, received);
        Assert.Equal(new ExchangeRateOpenAmountV1(InvoiceCostRateCurrency, 40m), Assert.Single((await ReadAsync(CompanyA, received))!));
        Assert.Empty((await ReadAsync(CompanyA, received.AddDays(1)))!);
        Assert.Empty((await ReadAsync(CompanyA, received.AddDays(-1)))!);
        Assert.Empty((await ReadAsync(CompanyB, received))!);

        // A recorded invoice still waits for the rate; the matched share took it and leaves the amount.
        await StoreRateInvoiceAsync(run, receipt, 1m, 35m, finalize: false, recordedOnly: true);
        Assert.Equal(40m, Assert.Single((await ReadAsync(CompanyA, received))!).Amount);
        await StoreRateInvoiceAsync(run, receipt, 3m, 35m, finalize: false);
        Assert.Equal(10m, Assert.Single((await ReadAsync(CompanyA, received))!).Amount);

        // A service acceptance waits the same way, on its own acceptance day, until its invoice is matched.
        var (order, acceptance) = await ServiceInvoiceAcceptanceAsync(run);
        Assert.Equal(new ExchangeRateOpenAmountV1(order.Money.CurrencyId, 8m), Assert.Single((await ReadAsync(CompanyA, Day))!));
        Assert.Empty((await ReadAsync(CompanyA, Day.AddDays(1)))!);
        var invoice = ServiceInvoice(run, order);
        await using (var scope = run.Store(CompanyA))
        {
            await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).RecordIncomingInvoiceAsync(invoice, run.Envelope("rate-day-service"),
                Hash("rate-day-service"), _ => Task.CompletedTask);
            await InvoiceWorkflow(run, scope, new(_ => Task.CompletedTask), InvoiceMatchSource(scope, new())).MatchAsync(invoice.Id,
                new("1", [new(invoice.Lines[0].Id, order.OrderId, acceptance, "4")]),
                new("SENTETIK-rate-day-service", run.Correlation, null, AcceptanceTime));
        }

        Assert.Empty((await ReadAsync(CompanyA, Day))!);

        await InvoiceRateReceiptAsync(run);
        Assert.Null(await ReadAsync(CompanyA, received));
        await using var foreign = run.Store(CompanyA);
        var other = new CompanyContext(); other.Set(CompanyB);
        Assert.Null(await new PurchaseRateDayOpenAmountSource(foreign.Context, other, new PurchaseOrderLineCostReadPort(foreign.Context, other))
            .ReadAsync(CompanyA, received, default));

        async Task<IReadOnlyList<ExchangeRateOpenAmountV1>?> ReadAsync(Guid companyId, DateOnly day)
        {
            await using var scope = run.Store(companyId);
            var company = new CompanyContext(); company.Set(companyId);
            return await new PurchaseRateDayOpenAmountSource(scope.Context, company, new PurchaseOrderLineCostReadPort(scope.Context, company))
                .ReadAsync(companyId, day, default);
        }
    }
}
