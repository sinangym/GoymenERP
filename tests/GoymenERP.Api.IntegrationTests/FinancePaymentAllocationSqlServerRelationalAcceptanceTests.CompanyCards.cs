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
    public async Task A_supplier_invoice_paid_by_company_card_closes_the_payable_on_its_day_in_the_dated_read_and_the_party_ledger()
    {
        // FNS-D201 KK-1b (E-42; SINAN-CEVAP Issue #1189 7872683579 item 2) on a REAL SQL Server: the actual Finance admission of a
        // TRY purchase invoice (payable); the company card pays it in two parts the day before (no money event), the second part
        // is cancelled today. The dated read and the party ledger / balance show each day's position; the invoice can no longer
        // be cancelled here; the Down refuses while such a card payment exists.
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddCompanyCardPayableSpends().DownOperations[0]).Sql;
        await run.ScalarAsync<int>(guard + "\nSELECT 1;");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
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

    private sealed partial class Run
    {
        public async Task<Guid> OpenCompanyCardAsync()
        {
            var account = Guid.NewGuid();
            await ScalarAsync<int>(
                "INSERT INTO finance.BankAccounts (Id, CompanyId, CurrencyId, DisplayName, MoneyMovementEligible, Iban, Status, Version, "
                + "ProposedBy, ProposedAtUtc, ApprovedBy, ApprovedAtUtc, UpdatedAtUtc) VALUES (@id, @c, @cur, N'SENTETIK kart hesabı', 1, "
                + "N'TR330006100519786457841326', 2, 2, N'SENTETIK-p', SYSDATETIMEOFFSET(), N'SENTETIK-a', SYSDATETIMEOFFSET(), "
                + "SYSDATETIMEOFFSET()); SELECT 1;", ("@id", account), ("@c", CompanyA), ("@cur", Lira));
            var open = new ProposeFinanceCompanyCardV1(Guid.NewGuid(), FinanceCompanyCardProposalKindV1.Open, Guid.NewGuid(), null,
                Guid.NewGuid(), Guid.NewGuid(), account, "SENTETIK şirket kartı", "4321", Lira, "1000.00", "SENTETIK kart açılışı");
            Assert.Equal(CommandOutcome.Succeeded, (await CardAsync(Actor, (cards, context) => cards.ProposeAsync(context,
                new CommandMetadata("kk1b-card-open"), open, CancellationToken.None))).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await CardAsync(DbsApprover, (cards, context) => cards.ApproveAsync(context,
                new CommandMetadata("kk1b-card-ok"), open.ProposalId, new("1", null), CancellationToken.None))).Outcome);
            return open.CardId;
        }

        public async Task<T> CardAsync<T>(string actor, Func<FinanceCompanyCardServiceV1, FinanceContext, Task<T>> call)
        {
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var envelopes = new FinanceCompanyCardEnvelopes(
                new(FinanceCompanyCardPermissionsV1.Propose, ["SENTETIK-FINANCE"], "Web"),
                new(FinanceCompanyCardPermissionsV1.Approve, ["SENTETIK-FINANCE"], "Web"),
                new(FinanceCompanyCardPermissionsV1.Record, ["SENTETIK-FINANCE"], "Web"));
            var service = new FinanceCompanyCardServiceV1(dbContext, companyContext, new FixedCurrentUser(actor, CompanyA),
                new OffsetPermissions(), new DbsCurrencies(), new DbsParties(), new SingleExpenseItemCatalog(), collector, envelopes,
                TimeProvider.System, null, new OffsetOpenPeriod());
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
