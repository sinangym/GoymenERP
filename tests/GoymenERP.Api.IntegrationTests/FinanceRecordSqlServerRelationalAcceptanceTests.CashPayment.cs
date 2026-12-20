using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// E-35 (FNS-D204, FNS-D206, FNS-D207; FNS-D11, FNS-D6): the cash payment (kasa tediye) over real SQL and the real internal
/// ledger guard: draft, a different person's approval, the record against the CASH book. A payment that would take the cash
/// account below zero is not saved; the stored kind is checked, a cash payment never carries a bank reference, and the
/// migration's Down refuses while a cash payment exists.
/// </summary>
public sealed partial class FinanceRecordSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_cash_payment_is_refused_below_zero_recorded_once_against_the_cash_book_and_its_checks_and_Down_guard_hold()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var cash = await SeedFundedCashAccountAsync(run, CompanyA, "500.00");

        async Task<ManualBankPaymentCommandResult> ApprovedAsync(string amount, string key)
        {
            ManualBankPaymentCommandResult draft;
            await using (var maker = run.PaymentService(CompanyA, owners, "SENTETIK-cash-payment-maker"))
            {
                draft = await maker.Service.DraftSaveAsync(maker.Context, Key(key + "-draft"), new ManualBankPaymentDraftSaveRequest(null, null,
                    new ManualBankPaymentPreparation(owners.Party, owners.Account, cash, new MoneyText(amount, Currency),
                        new ProfileReference(ProfileId.ToString("D"), "1"), OccurredOn, null, null, "SENTETIK kasa tediye",
                        ManualBankPaymentPurpose.SupplierPayment, FinanceTreasuryAccountKindV1.Cash), null), CancellationToken.None);
                Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);
                draft = await maker.Service.SubmitAsync(maker.Context, Key(key + "-submit"), new SubmitManualBankPaymentRequest(
                    draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
                Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);
            }
            await using var checker = run.PaymentService(CompanyA, owners, "SENTETIK-cash-payment-checker");
            var approved = await checker.Service.ApproveAsync(checker.Context, Key(key + "-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
            return approved;
        }

        // FNS-D11: 600.00 out of a 500.00 cash book is refused and writes nothing.
        var tooMuch = await ApprovedAsync("600.00", "cash-too-much");
        await using (var recorder = run.PaymentService(CompanyA, owners, "SENTETIK-cash-payment-checker", realLedger: true))
        {
            var refused = await recorder.Service.RecordAsync(recorder.Context, Key("cash-too-much-record"),
                new RecordManualBankPaymentRequest(tooMuch.Resource!.Id, tooMuch.Resource.Version, true), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            Assert.Equal(TreasuryBalanceAnswer.InsufficientCode, Assert.Single(refused.Issues).Code);
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));

        // 200.00 is covered: one cash event, in one save with the payment, its attempt and its audit.
        var covered = await ApprovedAsync("200.00", "cash-covered");
        await using (var recorder = run.PaymentService(CompanyA, owners, "SENTETIK-cash-payment-checker", realLedger: true))
        {
            var recorded = await recorder.Service.RecordAsync(recorder.Context, Key("cash-covered-record"),
                new RecordManualBankPaymentRequest(covered.Resource!.Id, covered.Resource.Version, true), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, FinanceTreasuryAccountKindV1.Cash),
                (recorded.Outcome, recorded.Resource!.Preparation.TreasuryKind));
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE TreasuryKind = 1 AND TreasuryAccountId = @c", ("@c", cash)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ManualBankPayments WHERE TreasuryKind = 1 AND Status = 2"));

        // The checks hold: no third kind, no bank reference on a cash payment.
        var kind = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.OutgoingMoneyEvents SET TreasuryKind = 2; SELECT 0"));
        Assert.Equal(547, kind.Number);
        var reference = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.ManualBankPayments SET BankReference = N'SENTETIK' WHERE TreasuryKind = 1; SELECT 0"));
        Assert.Equal(547, reference.Number);

        // The migration's Down refuses (52587) while a cash payment exists, and nothing is lost.
        var guard = Assert.IsType<SqlOperation>(new AddCashTreasuryMovements().DownOperations[0]).Sql;
        var refusedDown = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<object>(guard));
        Assert.Equal(52587, refusedDown.Number);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE TreasuryKind = 1"));
    }

    [SqlServerFact]
    public async Task The_cash_treasury_migrations_Down_passes_with_only_bank_movements()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddCashTreasuryMovements().DownOperations[0]).Sql;
        await run.ScalarAsync<object>(guard + " SELECT 1");
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ManualBankPayments WHERE TreasuryKind <> 0"));
    }

    private static async Task<Guid> SeedFundedCashAccountAsync(Run run, Guid company, string amount)
    {
        var cash = Guid.NewGuid();
        await using var db = run.Context(company);
        db.CashAccounts.Add(new CashAccountRow
        {
            Id = cash, CompanyId = company, CurrencyId = Currency, DisplayName = "SENTETIK kasa", Status = 2, Version = 2,
            ProposedBy = "SENTETIK-cash-maker", ProposedAtUtc = DateTimeOffset.UtcNow,
            DecidedBy = "SENTETIK-cash-checker", DecidedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
        });
        var opening = new OpeningBalanceRow
        {
            Id = Guid.NewGuid(), CompanyId = company, TargetKind = 1, TargetId = cash, CurrencyId = Currency,
            AmountText = amount, AsOfDate = new DateOnly(2026, 1, 1), Status = 2, OpeningPeriodVersion = "1",
            ProposedBy = "SENTETIK-opening-maker", ProposedAtUtc = DateTimeOffset.UtcNow,
            DecidedBy = "SENTETIK-opening-checker", DecidedAtUtc = DateTimeOffset.UtcNow, Version = 2,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
        db.OpeningBalances.Add(opening);
        db.OpeningBalanceMovements.Add(new OpeningBalanceMovementRow
        {
            Id = Guid.NewGuid(), CompanyId = company, OpeningBalanceId = opening.Id, Kind = 1, TargetKind = 1,
            TargetId = cash, CurrencyId = Currency, AmountText = amount, OccurredOn = new DateOnly(2026, 1, 1),
            RecordedBy = "SENTETIK-opening-checker", RecordedAtUtc = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        return cash;
    }
}
