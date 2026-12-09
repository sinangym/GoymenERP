using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_try_payment_settles_a_usd_payable_at_the_payment_days_rate_and_the_Down_refuses_while_it_exists()
    {
        // FX-D (FNS-D159, FNS-D164): actual Finance admission of a USD purchase invoice at 34.25, a recorded TRY payment and
        // the actual allocation service in SQL Server with a synthetic TCMB rate of 35 on the payment day. The caller names
        // 400.00 USD; the payment spends 400.00 × 35 = 14000 TRY. No exchange record and no second money event.
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddCrossCurrencyAllocations().DownOperations[0]).Sql;
        await run.ScalarAsync<int>(guard + "\nSELECT 1;");

        var invoice = await run.AdmitForeignPayableAsync("1000.00", "34.25", "34250.00");
        var payment = await run.RecordPaymentAsync("20000.00");
        var request = Allocate(payment, invoice.Installments[0].OpenItemId, "400.00") with { AmountCurrencyId = FxDollar };
        var created = await run.CreateWithRatesAsync("fx-cross", request);
        Assert.Equal(CommandOutcome.Succeeded, created.Outcome);
        Assert.Equal(("14000", FxDollar, "400.00", "35"),
            (created.Resource!.Amount, created.Resource.ItemCurrencyId!.Value, created.Resource.ItemAmount!,
                created.Resource.ExchangeRate!));

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.PaymentAllocations WHERE Id = @id AND CurrencyId = @try AND AmountText = '14000' "
            + "AND ItemCurrencyId = @usd AND ItemAmountText = '400.00' AND ExchangeRateText = '35' AND RateDay IS NOT NULL",
            ("@id", request.AllocationId), ("@try", Lira), ("@usd", FxDollar)));
        Assert.Equal("6000.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.PaymentAllocationStates WHERE PaymentId = @id", ("@id", payment)));
        Assert.Equal("600.00", await run.ScalarAsync<string>(
            "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @id", ("@id", request.OpenItemId)));
        // The realized difference of the USD item is its own row: 400 × 34.25 = 13700.00 against 14000.00, a loss of 300.00.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences WHERE AllocationId = @id AND AmountText = '400.00' "
            + "AND SettledTryText = '14000.00' AND BaseTryText = '13700.00' AND Effect = 2 AND DifferenceText = '300.00'",
            ("@id", request.AllocationId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId = @id", ("@id", payment)));

        // The item side is set as one unit, and the Down refuses while such an allocation exists.
        var partial = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.PaymentAllocations SET ExchangeRateText = NULL WHERE Id = @id; SELECT 1;",
            ("@id", request.AllocationId)));
        Assert.Equal(547, partial.Number);
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "\nSELECT 1;"));
        Assert.Equal(52583, refused.Number);

        var released = await run.ReleaseWithRatesAsync("fx-cross-release",
            new ReleaseFinanceAllocationRequest(request.AllocationId, "1", "2", "SENTETIK release", null));
        Assert.Equal(CommandOutcome.Succeeded, released.Outcome);
        Assert.Equal("20000.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.PaymentAllocationStates WHERE PaymentId = @id", ("@id", payment)));
        Assert.Equal("1000.00", await run.ScalarAsync<string>(
            "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @id", ("@id", request.OpenItemId)));
    }
}
