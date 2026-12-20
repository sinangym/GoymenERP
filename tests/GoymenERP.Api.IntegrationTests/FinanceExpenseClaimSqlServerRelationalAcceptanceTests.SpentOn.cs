using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-15 S19 (Sinan kararı, 20 Aralık 2026, KARARLAR.md eki ~17.47 UTC) on real SQL: a spending date is today or earlier,
/// today being the Istanbul business day of the server clock. SENTETIK data only.
/// </summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_spending_date_after_the_istanbul_business_day_is_refused_and_stores_nothing()
    {
        await using var run = await Run.StartAsync();
        SaveFinanceExpenseClaimDraftV1 On(DateOnly day)
        {
            var draft = Draft(Guid.NewGuid(), null);
            return draft with { Lines = [draft.Lines[0] with { SpentOn = day }] };
        }

        // 31 December 2026 21:15 UTC is 1 January 2027 00:15 in Istanbul: 1 January is today, 2 January is the future.
        run.Now = new DateTimeOffset(2026, 12, 31, 21, 15, 0, TimeSpan.Zero);
        await using (var clerk = run.Open(ClerkUser, Own))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-so-1"),
                On(new DateOnly(2027, 1, 1)), default)).Outcome);
            var future = await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-so-2"), On(new DateOnly(2027, 1, 2)), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.SpentOnFuture), (future.Outcome, future.Code));
        }

        // 31 December 2026 20:45 UTC is 23:45 on 31 December in Istanbul: 1 January is still the future.
        run.Now = new DateTimeOffset(2026, 12, 31, 20, 45, 0, TimeSpan.Zero);
        await using (var clerk = run.Open(ClerkUser, Own))
        {
            var early = await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-so-3"), On(new DateOnly(2027, 1, 1)), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.SpentOnFuture), (early.Outcome, early.Code));
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-so-4"),
                On(new DateOnly(2026, 12, 31)), default)).Outcome);
        }

        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaims"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands"));
    }
}
