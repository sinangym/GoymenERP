using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    private const string CardProposer = "SENTETIK-card-proposer";
    private const string CardApprover = "SENTETIK-card-approver";

    [SqlServerFact]
    public async Task A_company_card_statement_is_paid_only_by_a_later_recorded_bank_expense_payment_and_no_second_movement_is_written()
    {
        // FNS-D201 (E-42; FNS-D9, DEC-FIN-015) on a REAL SQL Server: a company card is proposed and approved by another actor;
        // two slips are recorded (the second above the limit, with the warning) and join the bank's statement; an expense payment
        // approved before the statement is refused until it is recorded after it, then the real recorded bank expense payment
        // from the card's approved payment account pays the statement. The card commands write no money event; the database refuses a second link of the same payment,
        // a self-approval and a five-digit card tail; the Down refuses while rows exist.
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddCompanyCards().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK kart bankası");
        var open = new ProposeFinanceCompanyCardV1(Guid.NewGuid(), FinanceCompanyCardProposalKindV1.Open, Guid.NewGuid(), null,
            Guid.NewGuid(), Guid.NewGuid(), bank, "SENTETIK şirket kartı", "4321", Currency, "1000.00", "SENTETIK kart açılışı");

        var proposed = await run.CardAsync(CardProposer, (cards, context) => cards.ProposeAsync(context, Key("card-open"), open,
            CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
        var self = await run.CardAsync(CardProposer, (cards, context) => cards.ApproveAsync(context, Key("card-self"),
            open.ProposalId, new("1", null), CancellationToken.None));
        Assert.Equal((CommandOutcome.Denied, FinanceCompanyCardCodesV1.ApproverIsProposer), (self.Outcome, self.Code));
        var approved = await run.CardAsync(CardApprover, (cards, context) => cards.ApproveAsync(context, Key("card-ok"),
            open.ProposalId, new("1", null), CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);

        RecordFinanceCompanyCardSpendV1 Slip(string amount) => new(Guid.NewGuid(), open.CardId, new DateOnly(2026, 11, 3), amount,
            "SENTETIK-FIS", "SENTETIK-harcayan", StatementPaymentCatalog.SlipExpenseId, null);
        Assert.Equal(CommandOutcome.Succeeded, (await run.CardAsync(Recorder, (cards, context) => cards.RecordSpendAsync(context,
            Key("slip-1"), Slip("400.00"), CancellationToken.None))).Outcome);
        var over = await run.CardAsync(Recorder, (cards, context) => cards.RecordSpendAsync(context, Key("slip-2"), Slip("850.50"),
            CancellationToken.None));
        Assert.Equal(("1250.50", "-250.50", true), (over.Card!.UsedAmount, over.Card.RemainingAmount, over.Card.ExceedsLimit));

        // The payment is approved before the statement exists; it is the bank outflow only once recorded after the statement.
        var draft = await run.DraftAsync(CompanyA, bank, "card-pay-draft");
        ExpensePaymentView approvedPayment;
        await using (var a = run.Open(CompanyA, Approver))
        {
            approvedPayment = (await a.Payments.ApproveAsync(a.Context, Key("card-pay-approve"),
                new ApproveExpensePaymentRequest(draft.Id, draft.Version), CancellationToken.None)).Resource!;
        }

        var statement = await run.CardAsync(Recorder, (cards, context) => cards.CreateStatementAsync(context, Key("statement"),
            new(Guid.NewGuid(), open.CardId, "1", new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 20), "SENTETIK-EKSTRE"),
            CancellationToken.None));
        Assert.Equal(("1250.50", "1250.50"), (statement.Statement!.TotalAmount, statement.Statement.OpenAmount));
        var notRecorded = await run.CardAsync(Recorder, (cards, context) => cards.PayStatementAsync(context, Key("pay-early"),
            new(statement.Statement.Id, "1", draft.Id), CancellationToken.None));
        Assert.Equal(FinanceCompanyCardCodesV1.PaymentNotBankRecorded, notRecorded.Code);
        // KK-2: an approved but unrecorded payment is not offered; once recorded it is the one statement payment candidate.
        async Task<IReadOnlyList<FinanceCompanyCardStatementPaymentCandidateV1>> Offered() => (await run.CardAsync(Recorder,
            (cards, context) => cards.CardAsync(context, open.CardId, CancellationToken.None))).Resource!.StatementPayments;
        Assert.Empty(await Offered());
        await using (var r = run.Open(CompanyA, Recorder))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await r.Payments.RecordAsync(r.Context, Key("card-pay-record"),
                new RecordExpensePaymentRequest(approvedPayment.Id, approvedPayment.Version, true), CancellationToken.None)).Outcome);
        }

        Assert.Equal(draft.Id, Assert.Single(await Offered()).ExpensePaymentId);
        var paid = await run.CardAsync(Recorder, (cards, context) => cards.PayStatementAsync(context, Key("pay"),
            new(statement.Statement.Id, "1", draft.Id), CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, paid.Outcome);
        Assert.Equal(("0.00", true, "0.00"), (paid.Statement!.OpenAmount, paid.Statement.IsPaid, paid.Card!.UsedAmount));
        Assert.Empty(await Offered());
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CompanyCardStatements WHERE Version = 2 AND LastPaymentBy = @a", ("@a", Recorder)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT (SELECT COUNT(*) FROM finance.MoneyEvents) + (SELECT COUNT(*) FROM finance.OutgoingMoneyEvents)"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePayments"));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CompanyCardSpends WHERE StatementId = @s AND Version = 2", ("@s", statement.Statement.Id)));
        Assert.Equal(6, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType LIKE 'finance.company-card.%'"));

        // The database admits no second link of a payment, no second statement of a card date, no link to a missing payment, no
        // self-approval and no card tail that is not four digits.
        var second = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "INSERT INTO finance.CompanyCardStatementPayments (CompanyId, StatementId, ExpensePaymentId, AmountText, CreatedBy, CreatedAtUtc) "
            + "SELECT CompanyId, StatementId, ExpensePaymentId, AmountText, CreatedBy, CreatedAtUtc FROM finance.CompanyCardStatementPayments"));
        Assert.Equal(2627, second.Number);
        var selfApproved = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.CompanyCardProposals SET DecidedBy = ProposedBy"));
        Assert.Equal(547, selfApproved.Number);
        var sameDate = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "INSERT INTO finance.CompanyCardStatements (Id, CompanyId, CardId, StatementDate, DueDate, Reference, TotalAmountText, CreatedBy, CreatedAtUtc, Version) "
            + "SELECT NEWID(), CompanyId, CardId, StatementDate, DueDate, Reference, TotalAmountText, CreatedBy, CreatedAtUtc, 1 FROM finance.CompanyCardStatements"));
        Assert.Equal(2601, sameDate.Number);
        var orphan = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.CompanyCardStatementPayments SET ExpensePaymentId = NEWID()"));
        Assert.Equal(547, orphan.Number);
        var pan = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync("UPDATE finance.CompanyCards SET LastFour = '54321'"));
        Assert.Contains(pan.Number, new[] { 547, 2628 });

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52592, refused.Number);
    }

    private sealed class CardParties : IFinanceCreditLenderPortV1
    {
        public Task<FinanceCreditLenderAnswerV1> ReadAsync(Guid companyId, Guid partyId, Guid companyPartyAccountId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new FinanceCreditLenderAnswerV1(companyId, partyId, companyPartyAccountId,
                FinanceCreditLenderStatusV1.Available, "SENTETIK Banka", 1, 1));
    }

    /// <summary>SENTETIK: the one expense type is the Settings-marked card statement payment (SINAN-CEVAP #1189 7874145060).</summary>
    private sealed class StatementPaymentCatalog : IFinanceExpenseItemCatalog
    {
        /// <summary>#1495 review B P2-1: slips use an ordinary expense type; the marked type only pays the statement.</summary>
        public static readonly Guid SlipExpenseId = Guid.Parse("5e1c0de5-0000-4000-8000-00000000c4d2");

        public IReadOnlyList<ExpenseItemView> Items { get; } =
        [
            new ExpenseItemView(SlipExpenseId, "SENTETIK-GIDER"),
            new ExpenseItemView(SingleExpenseItemCatalog.GeneralExpenseId, SingleExpenseItemCatalog.GeneralExpenseCode)
            {
                IsCardStatementPayment = true,
            },
        ];
    }

    private sealed class CardCurrencies : ISettingsMoneyCandidateReaderV2
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(string operation,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>([new(Currency, "TRY", "Türk lirası")]);
    }

    private sealed partial class Run
    {
        public async Task<T> CardAsync<T>(string actor, Func<FinanceCompanyCardServiceV1, FinanceContext, Task<T>> call)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(CompanyA);
            var collector = new AuditEventCollector();
            var options = new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext))
                .Options;
            await using var dbContext = new FinanceDbContext(options, companyContext);
            var envelopes = new FinanceCompanyCardEnvelopes(Envelope(FinanceCompanyCardPermissionsV1.Propose),
                Envelope(FinanceCompanyCardPermissionsV1.Approve), Envelope(FinanceCompanyCardPermissionsV1.Record));
            var cards = new FinanceCompanyCardServiceV1(dbContext, companyContext, new FixedCurrentUser(actor, CompanyA),
                new SyntheticPermissions(), new CardCurrencies(), new CardParties(), new StatementPaymentCatalog(), collector,
                envelopes, TimeProvider.System);
            return await call(cards, new FinanceContext(CompanyA, actor, $"card-{Guid.NewGuid():N}", null));
        }
    }
}
