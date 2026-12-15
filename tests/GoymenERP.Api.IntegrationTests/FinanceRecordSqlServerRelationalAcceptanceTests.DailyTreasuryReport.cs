using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// H-3 (FNS-D204: "günlük kasa raporu") over real SQL: the daily cash and bank report reads the same internal treasury ledger
/// as the H-2 balance. A funded cash account pays a recorded cash payment on the business day: the report shows the opening
/// (the ledger through the previous day), the payment as the day's one outgoing movement with its stored document number
/// and party, and a closing equal to the H-2 balance through the day. Another company's cash account never appears. The
/// read writes nothing. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceRecordSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_daily_treasury_report_reads_the_same_ledger_as_the_balance_and_shows_the_days_recorded_cash_payment()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var cash = await SeedFundedCashAccountAsync(run, CompanyA, "500.00");
        var foreignCash = await SeedFundedCashAccountAsync(run, CompanyB, "70.00");

        ManualBankPaymentCommandResult draft;
        await using (var maker = run.PaymentService(CompanyA, owners, "SENTETIK-report-payment-maker"))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("report-cash-draft"), new ManualBankPaymentDraftSaveRequest(
                null, null, new ManualBankPaymentPreparation(owners.Party, owners.Account, cash, new MoneyText("200.00", Currency),
                    new ProfileReference(ProfileId.ToString("D"), "1"), OccurredOn, null, null, "SENTETIK gunluk rapor odemesi",
                    ManualBankPaymentPurpose.SupplierPayment, FinanceTreasuryAccountKindV1.Cash), null), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);
        }
        await using (var checker = run.PaymentService(CompanyA, owners, "SENTETIK-report-payment-checker", realLedger: true))
        {
            var approved = await checker.Service.ApproveAsync(checker.Context, Key("report-cash-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
            var recorded = await checker.Service.RecordAsync(checker.Context, Key("report-cash-record"),
                new RecordManualBankPaymentRequest(approved.Resource!.Id, approved.Resource.Version, true), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, recorded.Outcome);
        }

        const string Actor = "SENTETIK-report-reader";
        var company = new CompanyContext();
        company.Set(CompanyA);
        var context = new FinanceContext(CompanyA, Actor, "SENTETIK-report-correlation", null);
        var user = new FixedCurrentUser(Actor, CompanyA);
        var events = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents");
        FinanceDailyTreasuryAccountV1 account;
        await using (var db = run.Context(CompanyA))
        {
            var result = await new FinanceDailyTreasuryReportService(db, company, user, new SyntheticPermissions(), TimeProvider.System)
                .ReadAuthorizedAsync(context, OccurredOn, CancellationToken.None);
            Assert.Equal(FinanceDailyTreasuryReportOutcomeV1.Found, result.Outcome);
            Assert.DoesNotContain(result.Report!.Accounts, item => item.AccountId == foreignCash);
            account = Assert.Single(result.Report.Accounts, item => item.AccountId == cash);

            // The closing balance is the H-2 balance through the same day, over the same SQL rows.
            var balance = await new FinanceTreasuryBalanceReadService(db, company, user, new SyntheticPermissions())
                .ReadAuthorizedAsync(context, FinanceTreasuryAccountKindV1.Cash, cash, OccurredOn, CancellationToken.None);
            Assert.Equal(balance.Resource!.Balance, account.ClosingBalance);
            var total = Assert.Single(result.Report.KindTotals,
                item => item.Kind == FinanceTreasuryAccountKindV1.Cash && item.CurrencyId == Currency);
            Assert.Equal((1, "500.00", "0", "200.00", "300.00"),
                (total.AccountCount, total.OpeningBalance, total.IncomingTotal, total.OutgoingTotal, total.ClosingBalance));
        }

        Assert.Equal((FinanceTreasuryAccountKindV1.Cash, "500.00", "0", "200.00", "300.00"),
            (account.Kind, account.OpeningBalance, account.IncomingTotal, account.OutgoingTotal, account.ClosingBalance));
        var payment = Assert.Single(account.Movements);
        Assert.Equal((FinanceDailyTreasuryMovementSourceV1.Payment, FinanceDailyTreasuryMovementDirectionV1.Outgoing, "200.00",
                (Guid?)owners.Party, "SENTETIK gunluk rapor odemesi"),
            (payment.Source, payment.Direction, payment.Amount, payment.PartyId, payment.Description));
        Assert.Equal(await run.ScalarAsync<string>(
                "SELECT DocumentNumber FROM finance.ManualBankPayments WHERE Id = @p", ("@p", draft.Resource!.Id)),
            payment.DocumentNumber);

        // The day before has no movement and the payment's day is not in its closing; the read wrote nothing.
        await using (var db = run.Context(CompanyA))
        {
            var before = await new FinanceDailyTreasuryReportService(db, company, user, new SyntheticPermissions(), TimeProvider.System)
                .ReadAuthorizedAsync(context, OccurredOn.AddDays(-1), CancellationToken.None);
            var previous = Assert.Single(before.Report!.Accounts, item => item.AccountId == cash);
            Assert.Equal(("500.00", "500.00"), (previous.OpeningBalance, previous.ClosingBalance));
            Assert.Empty(previous.Movements);
        }
        Assert.Equal(events, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
    }
}
