using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// P2-f2 (SINAN-CEVAP 7555933914 item 4, 7561807776) in memory: an opening own given cheque as the opening batch records it
/// — the supplier's opening debt is written and closed by the cheque (the balance does not move), paying it is a bank
/// outflow only, a cancellation re-opens the debt like a return, and an opening reversal writes nothing. SENTETIK.
/// </summary>
public sealed partial class GivenInstrumentServiceTests
{
    private static readonly DateOnly GivenOpeningDay = new(2026, 10, 2);

    [Fact]
    public async Task An_opening_given_cheque_writes_and_closes_the_opening_debt_and_its_payment_is_a_bank_outflow_only()
    {
        await using var run = new Run();
        await run.SeedBankAsync(Company);
        var id = await SeedGivenOpeningAsync(run);

        var ledger = await run.LedgerAsync();
        Assert.Equal([(PartyLedgerEntryKind.GivenInstrumentIssue, PartyLedgerSide.Debit),
                (PartyLedgerEntryKind.OpeningGivenInstrumentDebt, PartyLedgerSide.Credit)],
            ledger.Entries.Select(entry => (entry.Kind, entry.Side)).OrderBy(entry => entry.Kind));
        Assert.Equal(PartyLedgerBalanceSide.Zero, ledger.ClosingBalance.Side);
        Assert.Equal(PartyLedgerBalanceSide.Zero, (await run.BalanceAsync()).Balance.Side);

        await using (var clerk = run.Instruments("clerk", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded,
                (await clerk.Service.PayAsync(clerk.Context, Key("opening-pay"), Pay(id, "1"), CancellationToken.None)).Outcome);
        }

        Assert.Equal(PartyLedgerBalanceSide.Zero, (await run.LedgerAsync()).ClosingBalance.Side);
        await using (var db = run.Context(Company))
        {
            var company = new CompanyContext();
            company.Set(Company);
            var treasury = await new FinanceTreasuryLedger(db, company)
                .ReadAsync(Company, ExpensePaymentSourceKind.Bank, Bank, Currency, CancellationToken.None);
            Assert.Equal("1500.00", treasury!.Outgoing.Text);
            // The supplier debt Mikro had already closed is not taken off the customer side's open supplier invoices again.
            var risk = await new FinanceSalesPartyRiskReadPortV1(db, company).ReadPartyRiskAsync(Party, Account);
            Assert.Empty(risk.BalanceDeductions!.Amounts);
        }
    }

    [Fact]
    public async Task An_opening_given_cheque_cancelled_reopens_the_debt_and_an_opening_reversal_writes_nothing()
    {
        await using var run = new Run();
        await run.SeedBankAsync(Company);
        var cancelled = await SeedGivenOpeningAsync(run);
        await using (var clerk = run.Instruments("clerk", Company))
        {
            var change = new GivenInstrumentStatusChangeRequest(cancelled, "1", GivenInstrumentTransition.Cancel,
                new DateOnly(2026, 10, 5), "SENTETIK iptal");
            Assert.Equal(CommandOutcome.Succeeded,
                (await clerk.Service.ChangeStatusAsync(clerk.Context, Key("opening-cancel"), change, CancellationToken.None)).Outcome);
        }

        var ledger = await run.LedgerAsync();
        Assert.Equal((PartyLedgerBalanceSide.Credit, "1500.00"), (ledger.ClosingBalance.Side, ledger.ClosingBalance.Amount.Money!.Amount));

        var reversed = await SeedGivenOpeningAsync(run, "SENTETIK-VCEK-ACILIS-2");
        await using (var db = run.Context(Company))
        {
            var row = await db.GivenInstruments.SingleAsync(item => item.Id == reversed);
            row.Status = (int)GivenInstrumentStatus.OpeningReversed;
            row.Version = 2;
            db.GivenInstrumentMovements.Add(new GivenInstrumentMovementRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = reversed, Version = 2,
                FromStatus = (int)GivenInstrumentStatus.Issued, ToStatus = (int)GivenInstrumentStatus.OpeningReversed, PartyId = Party,
                CompanyAccountId = Account, BankAccountId = Bank, CurrencyId = Currency, AmountText = "1500.00",
                OccurredOn = GivenOpeningDay, RecordedBy = "SENTETIK", RecordedAtUtc = DateTimeOffset.UtcNow, CorrelationId = "SENTETIK",
            });
            await db.SaveChangesAsync();
        }

        // The reversed instrument's issue and opening debt stay as recorded and cancel out; the balance is unchanged.
        var after = await run.LedgerAsync();
        Assert.Equal((PartyLedgerBalanceSide.Credit, "1500.00"), (after.ClosingBalance.Side, after.ClosingBalance.Amount.Money!.Amount));
        Assert.Equal(5, after.Entries.Count);

        // Only an opening instrument reaches the opening reversal.
        var plain = await run.IssueAsync(Issue());
        await using (var db = run.Context(Company))
        {
            var row = await db.GivenInstruments.SingleAsync(item => item.Id == plain.Id);
            row.Status = (int)GivenInstrumentStatus.OpeningReversed;
            row.Version = 2;
            Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        }
    }

    private static async Task<Guid> SeedGivenOpeningAsync(Run run, string serial = "SENTETIK-VCEK-ACILIS-1")
    {
        await using var db = run.Context(Company);
        var now = DateTimeOffset.UtcNow;
        var row = new GivenInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 1, Kind = (int)GivenInstrumentKind.Cheque,
            Status = (int)GivenInstrumentStatus.Issued, PartyId = Party, CompanyAccountId = Account, BankAccountId = Bank,
            SerialNumber = serial, DueOn = new DateOnly(2026, 11, 30), IssuedOn = new DateOnly(2026, 9, 15), CurrencyId = Currency,
            AmountText = "1500.00", ProfileId = Profile.ToString(), ProfileVersion = "1", StatusChangedOn = GivenOpeningDay,
            OpeningOn = GivenOpeningDay, IssuedBy = "SENTETIK-onaylayan", IssuedAtUtc = now, UpdatedBy = "SENTETIK-onaylayan",
            UpdatedAtUtc = now,
        };
        db.GivenInstruments.Add(row);
        db.GivenInstrumentMovements.Add(new GivenInstrumentMovementRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = row.Id, Version = 1, FromStatus = null,
            ToStatus = (int)GivenInstrumentStatus.Issued, PartyId = Party, CompanyAccountId = Account, BankAccountId = Bank,
            CurrencyId = Currency, AmountText = "1500.00", OccurredOn = GivenOpeningDay, RecordedBy = "SENTETIK-onaylayan",
            RecordedAtUtc = now, CorrelationId = "SENTETIK-acilis",
        });
        await db.SaveChangesAsync();
        return row.Id;
    }
}
