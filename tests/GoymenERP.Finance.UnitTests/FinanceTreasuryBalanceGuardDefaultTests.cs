using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D214 (with FNS-D11): a balance guard that cannot read a dated balance answers the dated check fail-closed — the
/// interface default is Unavailable with the stable unavailable code, never the undated answer. SENTETIK / NOT_ENV.
/// </summary>
public sealed class FinanceTreasuryBalanceGuardDefaultTests
{
    [Fact]
    public async Task A_guard_without_a_dated_balance_answers_the_dated_check_unavailable()
    {
        IFinanceTreasuryBalanceGuard guard = new UndatedOnlyGuard();
        var money = new MoneyText("100.00", Guid.Parse("22222222-2222-4222-8222-222222222222"));
        var context = new FinanceContext(Guid.Parse("11111111-1111-4111-8111-111111111111"), "SENTETIK-kasiyer",
            "SENTETIK-default-guard", null);

        var dated = await guard.CheckOutgoingOnAsync(context, ExpensePaymentSourceKind.Cash, Guid.NewGuid(), money,
            new DateOnly(2026, 12, 15), CancellationToken.None);

        Assert.Equal((TreasuryBalanceOutcome.Unavailable, TreasuryBalanceAnswer.UnavailableCode), (dated.Outcome, dated.Code));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => guard.CheckOutgoingOnAsync(context,
            ExpensePaymentSourceKind.Cash, Guid.NewGuid(), money, new DateOnly(2026, 12, 15), cancelled.Token));
    }

    private sealed class UndatedOnlyGuard : IFinanceTreasuryBalanceGuard
    {
        public Task<TreasuryBalanceAnswer> CheckOutgoingAsync(FinanceContext context, ExpensePaymentSourceKind sourceKind,
            Guid treasuryAccountId, MoneyText money, CancellationToken cancellationToken) =>
            Task.FromResult(new TreasuryBalanceAnswer(TreasuryBalanceOutcome.Sufficient, null));
    }
}
