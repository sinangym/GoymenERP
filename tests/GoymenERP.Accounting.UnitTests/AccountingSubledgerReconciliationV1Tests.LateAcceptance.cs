using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// İP-08 / M1c (SINAN-CEVAP #1189 7884027915 item 5, option (a)): the late-acceptance note explains a party difference and
/// never changes it (tolerance 0). Every figure is SENTETIK.
/// </summary>
public sealed partial class AccountingSubledgerReconciliationV1Tests
{
    [Fact]
    public async Task A_late_acceptance_note_rides_on_its_party_currency_line_and_leaves_the_difference_and_status_unchanged()
    {
        var store = new FakeStore(Row(Receivable, "120.SENTETIK", AccountingSubledgerKindsV1.Party));
        var ledger = new FakeLedger(new TrialBalanceReadRowV1(Receivable, Lira, 1440m, 0m),
            new TrialBalanceReadRowV1(Receivable, Dollar, 5m, 0m));
        var noted = AccountingSubledgerReadAnswerV1.Found([new(Dollar, 5m)],
            lateAcceptances: [new AccountingSubledgerLateAcceptanceV1(Lira, 1, 1440m)]);
        var withNote = await Reconciliation(store, ledger, new FakePort(new() { [AccountingSubledgerKindsV1.Party] = noted }))
            .ReadAsync(AsOf);
        var without = await Reconciliation(store, ledger, new FakePort(new()
        {
            [AccountingSubledgerKindsV1.Party] = AccountingSubledgerReadAnswerV1.Found([new(Dollar, 5m)]),
        })).ReadAsync(AsOf);

        var lira = withNote.Resource!.Lines.Single(line => line.CurrencyId == Lira);
        Assert.Equal(("1440", "0", "1440", AccountingSubledgerReconciliationStatusesV1.Difference),
            (lira.TrialBalance, lira.Subledger, lira.Difference, lira.Status));
        Assert.Equal(new AccountingSubledgerLateAcceptanceNoteV1(AccountingSubledgerNoteCodesV1.PartyLateAcceptance, 1, "1440"),
            lira.LateAcceptance);
        Assert.Null(withNote.Resource.Lines.Single(line => line.CurrencyId == Dollar).LateAcceptance);
        Assert.Equal(new AccountingSubledgerReconciliationSummaryV1(1, 1, 0), withNote.Resource.Summary);
        // The comparison is the same with or without the note; only the evidence moves with it.
        Assert.Equal(
            without.Resource!.Lines.Select(line => (line.CurrencyId, line.TrialBalance, line.Subledger, line.Difference, line.Status)),
            withNote.Resource.Lines.Select(line => (line.CurrencyId, line.TrialBalance, line.Subledger, line.Difference, line.Status)));
        Assert.All(without.Resource.Lines, line => Assert.Null(line.LateAcceptance));
        Assert.NotEqual(without.Resource.Receipt.SourceVersion, withNote.Resource.Receipt.SourceVersion);
    }

    [Fact]
    public async Task A_late_acceptance_note_outside_a_found_party_answer_or_malformed_makes_the_line_unavailable()
    {
        var store = new FakeStore(Row(Receivable, "120.SENTETIK", AccountingSubledgerKindsV1.Party),
            Row(Bank, "102.SENTETIK", AccountingSubledgerKindsV1.Bank, BankAccount));
        var ledger = new FakeLedger(new TrialBalanceReadRowV1(Receivable, Lira, 10m, 0m), new TrialBalanceReadRowV1(Bank, Lira, 3m, 0m));
        foreach (var (party, bank) in new[]
                 {
                     (AccountingSubledgerReadAnswerV1.Found([new(Lira, 10m)], lateAcceptances: [new(Lira, 0, 1m)]),
                         AccountingSubledgerReadAnswerV1.Found([new(Lira, 3m)])),
                     (AccountingSubledgerReadAnswerV1.Found([new(Lira, 10m)], lateAcceptances: [new(Lira, 1, 1m), new(Lira, 1, 2m)]),
                         AccountingSubledgerReadAnswerV1.Found([new(Lira, 3m)])),
                     (AccountingSubledgerReadAnswerV1.Found([new(Lira, 10m)]),
                         AccountingSubledgerReadAnswerV1.Found([new(Lira, 3m)], lateAcceptances: [new(Lira, 1, 1m)])),
                 })
        {
            var report = (await Reconciliation(store, ledger, new FakePort(new()
            {
                [AccountingSubledgerKindsV1.Party] = party,
                [AccountingSubledgerKindsV1.Bank] = bank,
            })).ReadAsync(AsOf)).Resource!;
            var broken = report.Lines.Single(line => line.Status == AccountingSubledgerReconciliationStatusesV1.Unavailable);
            Assert.Equal(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable, broken.UnavailableReason);
            Assert.All(report.Lines, line => Assert.Null(line.LateAcceptance));
        }
    }

    [Fact]
    public async Task The_finance_port_takes_the_late_acceptance_note_as_stated_and_withholds_it_with_the_amount_grant()
    {
        var company = new CompanyContext();
        company.Set(Company);
        var parties = new FakeParties
        {
            Currencies = [new(Lira, Balance(PartyLedgerBalanceSide.Zero, "0", Lira))],
            LateAcceptances =
            [
                new(Lira, 2, Balance(PartyLedgerBalanceSide.Debit, "1440.5", Lira)),
                new(Dollar, 1, Balance(PartyLedgerBalanceSide.Credit, "7", Dollar)),
            ],
        };
        var port = new FinanceAccountingSubledgerBalanceReadPortV1(company, new User(company), Correlation("SENTETIK-late"), parties);

        var answer = await port.ReadAsync(Company, AccountingSubledgerKindsV1.Party, null, AsOf);
        Assert.Equal(AccountingSubledgerReadOutcomeV1.Found, answer.Outcome);
        Assert.Equal([new AccountingSubledgerBalanceV1(Lira, 0m)], answer.Balances);
        // A receivable (debit) is the trial balance's +, a payable (credit) its -.
        Assert.Equal([new AccountingSubledgerLateAcceptanceV1(Lira, 2, 1440.5m), new AccountingSubledgerLateAcceptanceV1(Dollar, 1, -7m)],
            answer.LateAcceptances);

        parties.LateAcceptances = [];
        Assert.Null((await port.ReadAsync(Company, AccountingSubledgerKindsV1.Party, null, AsOf)).LateAcceptances);

        parties.LateAcceptances = [new(Lira, 1, new PartyLedgerBalanceView(null, new AmountView(AmountDisclosure.Redacted, null)))];
        Assert.Equal(AccountingSubledgerReadOutcomeV1.Denied, (await port.ReadAsync(Company, AccountingSubledgerKindsV1.Party, null, AsOf)).Outcome);

        foreach (var broken in new FinancePartyLateAcceptanceV1[]
                 {
                     new(Lira, 0, Balance(PartyLedgerBalanceSide.Debit, "1", Lira)),
                     new(Lira, 1, Balance(PartyLedgerBalanceSide.Zero, "1", Lira)),
                     new(Lira, 1, Balance(PartyLedgerBalanceSide.Debit, "1", Dollar)),
                     new(Guid.Empty, 1, Balance(PartyLedgerBalanceSide.Debit, "1", Guid.Empty)),
                 })
        {
            parties.LateAcceptances = [broken];
            var refused = await port.ReadAsync(Company, AccountingSubledgerKindsV1.Party, null, AsOf);
            Assert.Equal((AccountingSubledgerReadOutcomeV1.Unavailable, AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable),
                (refused.Outcome, refused.Reason));
        }
    }
}
