using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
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

        var invoice = await run.AdmitForeignPayableAsync("1000.00", "34.25", "34250.00", new DateOnly(2026, 11, 1));
        var payment = await run.RecordPaymentAsync("20000.00");
        var request = Allocate(payment, invoice.Installments[0].OpenItemId, "400.00")
            with { AmountCurrencyId = FxDollar, EconomicDate = new DateOnly(2026, 11, 30) };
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

        // The dated owner read (YOL-D45; FX-B reads it) and the detail read take the item side: 1000.00 - 400.00 USD.
        var dated = await run.AsOfAsync(new DateOnly(2026, 11, 30));
        Assert.Equal(ReadOutcome.Found, dated.Outcome);
        Assert.Equal("600.00", Assert.Single(dated.Resource!.Items).OutstandingAmount.Money!.Amount);
        Assert.Equal("1000.00",
            Assert.Single((await run.AsOfAsync(new DateOnly(2026, 11, 29))).Resource!.Items).OutstandingAmount.Money!.Amount);
        var detail = await run.DetailAsync(CompanyA, request.AllocationId);
        Assert.Equal(ReadOutcome.Found, detail.Outcome);
        Assert.Equal(("14000", "400.00"), (detail.Resource!.Allocation.Amount, detail.Resource.Allocation.ItemAmount!));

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

        // SAT-D96 confirmed cancellation of the invoice releases a cross-currency allocation: the payment gets its TRY back,
        // the item its USD (then the whole item is reversed), and the realized difference is reversed in the same save.
        var second = Allocate(payment, invoice.Installments[0].OpenItemId, "250.00")
            with { AmountCurrencyId = FxDollar, ExpectedOpenItemVersion = "3" };
        Assert.Equal(CommandOutcome.Succeeded, (await run.CreateWithRatesAsync("fx-cross-2", second)).Outcome);
        Assert.Equal("11250.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.PaymentAllocationStates WHERE PaymentId = @id", ("@id", payment)));
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.CancelAsync("fx-cross-cancel", invoice, releaseActiveAllocations: true)).Outcome);
        Assert.Equal("20000.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.PaymentAllocationStates WHERE PaymentId = @id", ("@id", payment)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.PaymentAllocations WHERE Id = @id AND Status = 2 AND ItemAmountText = '250.00' "
            + "AND AmountText = '8750'", ("@id", second.AllocationId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences WHERE AllocationId = @id AND EventKind = 2 "
            + "AND DifferenceText = '187.50' AND Effect = 2", ("@id", second.AllocationId)));

        // SINAN-CEVAP Issue #1189: a USD payment closes a TRY payable whose remainder after it is below 0.01 USD at the
        // rate (0.35 TRY at 35): 2.85 USD = 99.75 TRY closes 100.00 TRY; 0.25 is a rounding gain in its own row (State 4).
        var tryPayable = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "100.00");
        var usdPayment = await run.RecordPaymentAsync("10.00", currency: FxDollar);
        var closing = Allocate(usdPayment, tryPayable.Installments[0].OpenItemId, "2.85") with { AmountCurrencyId = FxDollar };
        Assert.Equal(CommandOutcome.Succeeded, (await run.CreateWithRatesAsync("fx-cross-close", closing)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE Id = @id AND OutstandingAmountText = '0.00' AND Status = 2",
            ("@id", closing.OpenItemId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences WHERE AllocationId = @id AND State = 4 AND EventKind = 1 "
            + "AND InvoiceRateText IS NULL AND BaseTryText = '100.00' AND SettledTryText = '99.75' AND DifferenceText = '0.25' "
            + "AND Effect = 1", ("@id", closing.AllocationId)));
    }

    [SqlServerFact]
    public async Task A_try_receipt_settles_a_usd_receivable_and_the_ledger_balances_each_currency_against_its_open_items()
    {
        // FX-D (FNS-D159, FNS-D6) on the receipt side: actual admission of a USD sales invoice at 34.25 and a recorded TRY
        // receipt; 400.00 USD at 35 spends 14000 TRY of it. The ledger adds the derived conversion pair, so the TRY balance
        // is the unallocated 6000 and the USD balance the open 600.00, never a TRY credit beside an untouched USD debit.
        await using var run = await Run.StartAsync();
        var invoice = await run.AdmitForeignReceivableAsync("1000.00", "34.25", "34250.00");
        var receipt = await run.RecordReceiptAsync("20000.00");
        var item = invoice.Installments[0].OpenItemId;
        var request = new CreateFinanceAllocationRequest(Guid.NewGuid(), receipt, "1", item, "1", "400.00",
            "SENTETIK tahsilat dagitimi", AmountCurrencyId: FxDollar);
        Assert.Equal(CommandOutcome.Succeeded, (await run.ReceiptWithRatesAsync(
            (service, context) => service.CreateAsync(context, new CommandMetadata("fx-r-cross"), request, CancellationToken.None))).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.Allocations WHERE Id = @id AND CurrencyId = @try AND AmountText = '14000' "
            + "AND ItemCurrencyId = @usd AND ItemAmountText = '400.00' AND ExchangeRateText = '35'",
            ("@id", request.AllocationId), ("@try", Lira), ("@usd", FxDollar)));
        Assert.Equal("6000.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.SourceAllocationStates WHERE SourceId = @id", ("@id", receipt)));
        // A receivable collected with more TRY than it was invoiced at is a gain: 14000.00 against 13700.00.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences WHERE AllocationId = @id AND SourceKind = 1 "
            + "AND Effect = 1 AND DifferenceText = '300.00'", ("@id", request.AllocationId)));

        var balance = await run.BalanceAsync();
        Assert.Equal(PartyBalanceOutcome.Found, balance.Outcome);
        var byCurrency = balance.Balance!.Currencies.ToDictionary(x => x.CurrencyId);
        Assert.Equal((PartyLedgerBalanceSide.Credit, "6000.00"),
            (byCurrency[Lira].Balance.Side!.Value, byCurrency[Lira].Balance.Amount.Money!.Amount));
        Assert.Equal((PartyLedgerBalanceSide.Debit, "600.00"),
            (byCurrency[FxDollar].Balance.Side!.Value, byCurrency[FxDollar].Balance.Amount.Money!.Amount));
        Assert.Equal("600.00", byCurrency[FxDollar].OpenReceivable.Money!.Amount);

        var partial = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.Allocations SET ItemAmountText = NULL WHERE Id = @id; SELECT 1;", ("@id", request.AllocationId)));
        Assert.Equal(547, partial.Number);

        var release = new ReleaseFinanceAllocationRequest(request.AllocationId, "1", "2", "SENTETIK release", null);
        Assert.Equal(CommandOutcome.Succeeded, (await run.ReceiptWithRatesAsync(
            (service, context) => service.ReleaseAsync(context, new CommandMetadata("fx-r-release"), release, CancellationToken.None))).Outcome);
        Assert.Equal("20000.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.SourceAllocationStates WHERE SourceId = @id", ("@id", receipt)));
        Assert.Equal("1000.00", await run.ScalarAsync<string>(
            "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @id", ("@id", item)));
        // The released pair is reversed in the ledger: TRY back to the whole receipt, USD back to the whole invoice.
        byCurrency = (await run.BalanceAsync()).Balance!.Currencies.ToDictionary(x => x.CurrencyId);
        Assert.Equal(("20000.00", "1000.00"),
            (byCurrency[Lira].Balance.Amount.Money!.Amount, byCurrency[FxDollar].Balance.Amount.Money!.Amount));

        // SAT-D96 confirmed cancellation releases a second cross-currency allocation on the receipt side.
        var second = new CreateFinanceAllocationRequest(Guid.NewGuid(), receipt, "1", item, "3", "250.00",
            "SENTETIK tahsilat dagitimi", AmountCurrencyId: FxDollar);
        Assert.Equal(CommandOutcome.Succeeded, (await run.ReceiptWithRatesAsync(
            (service, context) => service.CreateAsync(context, new CommandMetadata("fx-r-cross-2"), second, CancellationToken.None))).Outcome);
        var sales = invoice with { Producer = FinanceInvoiceProducerV1.Sales };
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.CancelAsync("fx-r-cancel", sales, releaseActiveAllocations: true)).Outcome);
        Assert.Equal("20000.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.SourceAllocationStates WHERE SourceId = @id", ("@id", receipt)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences WHERE AllocationId = @id AND EventKind = 2 "
            + "AND DifferenceText = '187.50' AND Effect = 1", ("@id", second.AllocationId)));
    }

    private sealed partial class Run
    {
        public async Task<FinanceInvoiceOpenItemAdmissionV1> AdmitForeignReceivableAsync(string amount, string rate,
            string functional)
        {
            var invoice = new FinanceInvoiceOpenItemAdmissionV1(Guid.NewGuid(), FinanceInvoiceProducerV1.Sales,
                Guid.NewGuid(), "invoice-v1", Party, Account, FxDollar, rate,
                [new FinanceInvoiceInstallmentV1(Guid.NewGuid(), Guid.NewGuid(), 1, new DateOnly(2026, 12, 1), amount, functional)]);
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var service = SyntheticFinanceOpeningCutoffDate.Dated(new FinanceInvoiceOpenItemAdmissionService(dbContext, companyContext,
                new FixedCurrentUser(Actor, CompanyA), new SyntheticParty(), new SyntheticAdmissionAuthority(), collector,
                new FinanceAuditEnvelope("synthetic.finance.invoice-open-items.admit", ["SENTETIK-FINANCE"], "Web"),
                TimeProvider.System, SyntheticFinanceOpeningCutoffDate.Default));
            var result = await service.AdmitAsync(new FinanceContext(CompanyA, Actor, $"fx-{Guid.NewGuid():N}", null),
                new CommandMetadata($"fx-admit-{invoice.InvoiceId:N}"), invoice, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
            return invoice;
        }

        /// <summary>SENTETIK: a recorded TRY receipt at version 1 and its one money event.</summary>
        public async Task<Guid> RecordReceiptAsync(string amount)
        {
            await using var db = Context(CompanyA, null);
            var now = DateTimeOffset.UtcNow;
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            var id = Guid.NewGuid();
            var treasury = Guid.NewGuid();
            db.ReceiptDrafts.Add(new ReceiptDraftRow
            {
                Id = id, CompanyId = CompanyA, Version = 1, PartyId = Party, CompanyAccountId = Account, CurrencyId = Lira,
                TreasuryAccountId = treasury, AmountText = amount, ProfileId = "SENTETIK", ProfileVersion = "v1",
                OccurredOn = today, Stage = ReceiptStages.Recorded, CreatedAtUtc = now, UpdatedAtUtc = now,
                RecordedAtUtc = now, CreatedBy = Actor, UpdatedBy = Actor, RecordedBy = Actor,
            });
            db.MoneyEvents.Add(new MoneyEventRow
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA, SourceId = id, Kind = MoneyEventKinds.ManualBankReceiptRecorded,
                PartyId = Party, CompanyAccountId = Account, CurrencyId = Lira, TreasuryAccountId = treasury,
                AmountText = amount, ProfileId = "SENTETIK", ProfileVersion = "v1", OccurredOn = today,
                RecordedAtUtc = now, RecordedBy = Actor, CorrelationId = "SENTETIK-seed",
            });
            await db.SaveChangesAsync();
            return id;
        }

        public async Task<FinanceAllocationCommandResult> ReceiptWithRatesAsync(
            Func<FinanceAllocationService, FinanceContext, Task<FinanceAllocationCommandResult>> call)
        {
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var service = new FinanceAllocationService(dbContext, companyContext,
                new FixedCurrentUser(Actor, CompanyA), new SyntheticPermissions([PermissionDecision.Allowed]), collector,
                new FinanceAuditEnvelope("synthetic.finance.allocations.write", ["SENTETIK-FINANCE"], "Web"),
                TimeProvider.System, new FxSqlRates());
            return await call(service, new FinanceContext(CompanyA, Actor, $"fx-{Guid.NewGuid():N}", null));
        }
    }
}
