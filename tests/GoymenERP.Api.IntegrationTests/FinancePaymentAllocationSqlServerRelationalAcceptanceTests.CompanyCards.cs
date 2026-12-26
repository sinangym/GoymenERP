using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_supplier_invoice_paid_by_company_card_closes_the_payable_on_its_day_in_the_dated_read_and_the_party_ledger()
    {
        // FNS-D201 KK-1b on a REAL SQL Server: the actual Finance admission of a
        // TRY purchase invoice (payable); the company card pays it in two parts the day before (no money event), the second part
        // is cancelled today. The dated read and the party ledger / balance show each day's position; the invoice can no longer
        // be cancelled here; the Down refuses while such a card payment exists.
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddCompanyCardPayableSpends().DownOperations[0]).Sql;
        await run.ScalarAsync<int>(guard + "\nSELECT 1;");
        var today = FinanceBusinessDay.DateOf(DateTimeOffset.UtcNow);
        var invoice = await run.AdmitDatedAsync(FinanceInvoiceProducerV1.Purchasing, today.AddDays(-3), "600.00");
        var item = invoice.Installments[0].OpenItemId;
        var card = await run.OpenCompanyCardAsync();

        // KK-2: the card read offers the payable (its outstanding text and version) to a recorder who may read party ledger
        // amounts, and the workspace names the card's payment account and the candidate currency; EF Core on SQL Server.
        var offered = Assert.Single((await run.CardAsync(Actor, (cards, context) => cards.CardAsync(context, card,
            CancellationToken.None))).Resource!.PayableItems, x => x.OpenItemId == item);
        Assert.Equal(("600.00", "1", today.AddDays(-3)), (offered.OutstandingAmount, offered.Version, offered.EconomicDate));
        var workspace = (await run.CardAsync(Actor, (cards, context) => cards.WorkspaceAsync(context, CancellationToken.None))).Resource!;
        Assert.Contains(workspace.Currencies, x => x.CurrencyId == Lira);
        Assert.Contains(workspace.PaymentAccounts, x => x.DisplayName == "SENTETIK kart hesabı");

        RecordFinanceCompanyCardPayableSpendV1 Pay(string amount, string version) => new(Guid.NewGuid(), card, today.AddDays(-1), amount,
            "SENTETIK-FATURA", "SENTETIK-harcayan", item, version, null);
        var first = await run.CardAsync(Actor, (cards, context) => cards.RecordPayableSpendAsync(context, new CommandMetadata("kk1b-1"),
            Pay("200.00", "1"), CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, first.Outcome);
        var second = await run.CardAsync(Actor, (cards, context) => cards.RecordPayableSpendAsync(context, new CommandMetadata("kk1b-2"),
            Pay("400.00", "2"), CancellationToken.None));
        Assert.Equal(("600.00", CommandOutcome.Succeeded), (second.Card!.UsedAmount, second.Outcome));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE Id = @id AND Version = 3 AND Status = 2 AND OutstandingAmountText = '0.00'",
            ("@id", item)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT (SELECT COUNT(*) FROM finance.MoneyEvents) + (SELECT COUNT(*) FROM finance.OutgoingMoneyEvents)"));
        Assert.DoesNotContain((await run.CardAsync(Actor, (cards, context) => cards.CardAsync(context, card,
            CancellationToken.None))).Resource!.PayableItems, x => x.OpenItemId == item);

        var undone = await run.CardAsync(Actor, (cards, context) => cards.CancelSpendAsync(context, new CommandMetadata("kk1b-undo"),
            second.Spend!.Id, new("1", "SENTETIK yanlış kart"), CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, undone.Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE Id = @id AND Version = 4 AND Status = 1 AND OutstandingAmountText = '400.00'",
            ("@id", item)));

        // The dated read replays each day: before the card payment, after both parts, after the cancellation.
        string? Outstanding(ReadResult<FinanceOpenItemPageV1> page) =>
            Assert.Single(page.Resource!.Items, x => x.Id == item).OutstandingAmount.Money?.Amount;
        Assert.Equal("600.00", Outstanding(await run.AsOfAsync(today.AddDays(-2))));
        Assert.Equal("0.00", Outstanding(await run.AsOfAsync(today.AddDays(-1))));
        Assert.Equal("400.00", Outstanding(await run.AsOfAsync(today)));

        // The party ledger names the card payment and its cancellation; the balance is the supplier's remaining credit.
        var ledger = await run.LedgerWindowAsync(today.AddDays(-3), today);
        Assert.Equal(PartyLedgerOutcome.Found, ledger.Outcome);
        var entries = Assert.Single(ledger.Ledger!.Currencies).Entries;
        Assert.Equal(2, entries.Count(x => x.Kind == PartyLedgerEntryKind.CompanyCardPayment && x.Side == PartyLedgerSide.Debit));
        Assert.Single(entries, x => x.Kind == PartyLedgerEntryKind.CompanyCardPaymentCancellation && x.Side == PartyLedgerSide.Credit
            && x.OccurredOn == today && x.ReversesSourceId == second.Spend!.Id);
        var balance = Assert.Single(ledger.Ledger.Currencies).ClosingBalance;
        Assert.Equal((PartyLedgerBalanceSide.Credit, "400.00"), (balance.Side, balance.Amount.Money?.Amount));
        var summary = await run.BalanceAsync();
        Assert.Equal(PartyBalanceOutcome.Found, summary.Outcome);

        // An invoice a card payment touched is not cancelled here; the Down refuses while the card payment exists.
        var cancel = await run.CancelAsync("kk1b-cancel", invoice);
        Assert.Contains(cancel.Issues, issue => issue.Code == FinanceCompanyCardCodesV1.OpenItemHasCardPayment);
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "\nSELECT 1;"));
        Assert.Equal(52594, refused.Number);
    }

    [SqlServerFact]
    public async Task A_foreign_supplier_invoice_paid_by_a_card_in_its_currency_records_its_realized_difference_and_the_cancellation_reverses_it()
    {
        // KK-1c (FNS-D201): actual admission of a USD purchase invoice at 36.00; a USD
        // company card pays 100.00 of it on a day the synthetic TCMB rate is 35. The payable closes, the realized difference
        // (gain 100.00 TL, the offset rule) is recorded in the same save, no money event is written and the card debt stays in
        // USD. Cancelling the card payment restores the payable and reverses the difference; the widened check's Down refuses.
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddCompanyCardPayableExchangeDifferences().DownOperations[0]).Sql;
        await run.ScalarAsync<int>(guard + "\nSELECT 1;");
        var item = (await run.AdmitForeignAsync(FinanceInvoiceProducerV1.Purchasing, "100.00", "36.00", "3600.00",
            new DateOnly(2026, 11, 1))).Installments[0].OpenItemId;
        var card = await run.OpenCompanyCardAsync(FxDollar);
        var offered = Assert.Single((await run.CardAsync(Actor, (cards, context) => cards.CardAsync(context, card,
            CancellationToken.None))).Resource!.PayableItems, x => x.OpenItemId == item);
        Assert.Equal("100.00", offered.OutstandingAmount);

        var spend = new RecordFinanceCompanyCardPayableSpendV1(Guid.NewGuid(), card, new DateOnly(2026, 11, 20), "100.00",
            "SENTETIK-USD-FATURA", "SENTETIK-harcayan", item, "1", null);
        var paid = await run.CardAsync(Actor, (cards, context) => cards.RecordPayableSpendAsync(context, new CommandMetadata("kk1c-pay"),
            spend, CancellationToken.None));
        Assert.Equal((CommandOutcome.Succeeded, "100.00"), (paid.Outcome, paid.Card!.UsedAmount));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences WHERE AllocationId = @id AND SourceKind = 6 AND EventKind = 1 "
            + "AND OpenItemId = @item AND SettlementDay = '2026-11-20' AND BaseTryText = '3600.00' AND SettledTryText = '3500.00' "
            + "AND Effect = 1 AND DifferenceText = '100.00' AND State = 1", ("@id", spend.SpendId), ("@item", item)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE Id = @id AND Status = 2 AND OutstandingAmountText = '0.00'",
            ("@id", item)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT (SELECT COUNT(*) FROM finance.MoneyEvents) + (SELECT COUNT(*) FROM finance.OutgoingMoneyEvents)"));
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "\nSELECT 1;"));
        Assert.Equal(52595, refused.Number);

        var undone = await run.CardAsync(Actor, (cards, context) => cards.CancelSpendAsync(context, new CommandMetadata("kk1c-undo"),
            spend.SpendId, new("1", "SENTETIK iptal"), CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, undone.Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences r JOIN finance.RealizedExchangeDifferences o ON r.ReversesId = o.Id "
            + "WHERE r.AllocationId = @id AND r.SourceKind = 6 AND r.EventKind = 2 AND o.EventKind = 1 AND r.DifferenceText = '100.00'",
            ("@id", spend.SpendId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE Id = @id AND Status = 1 AND OutstandingAmountText = '100.00'", ("@id", item)));
    }

    /// <summary>
    /// FNS-D283: what the exchange-rate screen shows as waiting for a day's rate is exactly what Finance's completing command would complete,
    /// a card-closed foreign payable included; another day, a cancelled spend and another company count nothing.
    /// </summary>
    [SqlServerFact]
    public async Task A_foreign_payable_closed_by_a_card_on_a_day_without_a_rate_is_told_as_waiting_for_that_days_rate_until_it_is_cancelled()
    {
        await using var run = await Run.StartAsync();
        var item = (await run.AdmitForeignAsync(FinanceInvoiceProducerV1.Purchasing, "100.00", "36.00", "3600.00",
            new DateOnly(2026, 11, 1))).Installments[0].OpenItemId;
        var card = await run.OpenCompanyCardAsync(FxDollar);
        var day = new DateOnly(2026, 11, 20);
        var spend = new RecordFinanceCompanyCardPayableSpendV1(Guid.NewGuid(), card, day, "100.00", "SENTETIK-USD-FATURA", "SENTETIK-harcayan", item, "1", null);
        var paid = await run.CardAsync(Actor, (cards, context) => cards.RecordPayableSpendAsync(context, new CommandMetadata("kur-bekleyen"),
            spend, CancellationToken.None), rates: new NoSqlRates());
        Assert.Equal(CommandOutcome.Succeeded, paid.Outcome);

        Assert.Equal([new ExchangeRateOpenAmountV1(FxDollar, 100m)], await run.WaitingForRateAsync(CompanyA, day));
        Assert.Empty((await run.WaitingForRateAsync(CompanyA, day.AddDays(1)))!);
        Assert.Null(await run.WaitingForRateAsync(CompanyB, day));

        Assert.Equal(CommandOutcome.Succeeded, (await run.CardAsync(Actor, (cards, context) => cards.CancelSpendAsync(context,
            new CommandMetadata("kur-bekleyen-iptal"), spend.SpendId, new("1", "SENTETIK iptal"), CancellationToken.None))).Outcome);
        Assert.Empty((await run.WaitingForRateAsync(CompanyA, day))!);
    }

    /// <summary>SENTETIK: the day's rate is not published yet.</summary>
    private sealed class NoSqlRates : IFinanceTryRateSourceV1
    {
        public Guid TryCurrencyId => Lira;

        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId, CancellationToken cancellationToken) =>
            Task.FromResult(FinanceTryRateAnswerV1.None);
    }

    private sealed class CardFxCurrencies : ISettingsMoneyCandidateReaderV2
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(string operation,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>([new(Lira, "TRY", "Türk lirası"), new(FxDollar, "USD", "ABD doları")]);
    }

    private sealed partial class Run
    {
        public async Task<IReadOnlyList<ExchangeRateOpenAmountV1>?> WaitingForRateAsync(Guid company, DateOnly rateDay)
        {
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            return await new FinanceRateDayOpenAmountSource(dbContext, companyContext).ReadAsync(company, rateDay, CancellationToken.None);
        }

        public async Task<Guid> OpenCompanyCardAsync(Guid? currency = null)
        {
            var cardCurrency = currency ?? Lira;
            var account = Guid.NewGuid();
            await ScalarAsync<int>(
                "INSERT INTO finance.BankAccounts (Id, CompanyId, CurrencyId, DisplayName, MoneyMovementEligible, Iban, Status, Version, "
                + "ProposedBy, ProposedAtUtc, ApprovedBy, ApprovedAtUtc, UpdatedAtUtc) VALUES (@id, @c, @cur, N'SENTETIK kart hesabı', 1, "
                + "N'TR330006100519786457841326', 2, 2, N'SENTETIK-p', SYSDATETIMEOFFSET(), N'SENTETIK-a', SYSDATETIMEOFFSET(), "
                + "SYSDATETIMEOFFSET()); SELECT 1;", ("@id", account), ("@c", CompanyA), ("@cur", cardCurrency));
            var open = new ProposeFinanceCompanyCardV1(Guid.NewGuid(), FinanceCompanyCardProposalKindV1.Open, Guid.NewGuid(), null,
                Guid.NewGuid(), Guid.NewGuid(), account, "SENTETIK şirket kartı", "4321", cardCurrency, "1000.00", "SENTETIK kart açılışı");
            Assert.Equal(CommandOutcome.Succeeded, (await CardAsync(Actor, (cards, context) => cards.ProposeAsync(context,
                new CommandMetadata("kk1b-card-open"), open, CancellationToken.None))).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await CardAsync(DbsApprover, (cards, context) => cards.ApproveAsync(context,
                new CommandMetadata("kk1b-card-ok"), open.ProposalId, new("1", null), CancellationToken.None))).Outcome);
            return open.CardId;
        }

        public async Task<T> CardAsync<T>(string actor, Func<FinanceCompanyCardServiceV1, FinanceContext, Task<T>> call,
            IFinanceSupplierReturnPendingPortV1? supplierReturns = null, IFinanceTryRateSourceV1? rates = null)
        {
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var envelopes = new FinanceCompanyCardEnvelopes(
                new(FinanceCompanyCardPermissionsV1.Propose, ["SENTETIK-FINANCE"], "Web"),
                new(FinanceCompanyCardPermissionsV1.Approve, ["SENTETIK-FINANCE"], "Web"),
                new(FinanceCompanyCardPermissionsV1.Record, ["SENTETIK-FINANCE"], "Web"));
            var service = new FinanceCompanyCardServiceV1(dbContext, companyContext, new FixedCurrentUser(actor, CompanyA),
                new OffsetPermissions(), new CardFxCurrencies(), new DbsParties(), new SingleExpenseItemCatalog(), collector, envelopes,
                TimeProvider.System, null, new OffsetOpenPeriod(), rates ?? new FxSqlRates(), supplierReturns);
            return await call(service, new FinanceContext(CompanyA, actor, $"kk1b-{Guid.NewGuid():N}", null));
        }

        public async Task<PartyLedgerResult> LedgerWindowAsync(DateOnly from, DateOnly to)
        {
            await using var dbContext = Context(CompanyA, null);
            return await Ledger(dbContext).ReadAuthorizedAsync(new FinanceContext(CompanyA, Actor, "kk1b-ledger", null),
                new PartyLedgerRequest(Party, Account, from, to), CancellationToken.None);
        }
    }
}
