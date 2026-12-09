using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FX-A (FNS-D160, FNS-D163): the TL total's rate adapter over the Settings rate record uses only a resolved TCMB answer
/// for exactly the asked rate day and currency pair with a positive rate; anything else, or an owner failure, is no rate.
/// Caller cancellation is not swallowed. SENTETIK rates only.
/// </summary>
public sealed class SettingsFinanceTryRateSourceTests
{
    private static readonly Guid Try = SettingsCurrencyIdentitiesV1.TurkishLira;
    private static readonly Guid Usd = ExchangeRateCurrencyIdentitiesV1.ForIsoCode("USD");
    private static readonly Guid Eur = ExchangeRateCurrencyIdentitiesV1.ForIsoCode("EUR");
    private static readonly DateOnly Day = new(2026, 12, 9);

    private static ExchangeRateResolutionV1 Resolved(string? rate = "35.1234", DateOnly? day = null, Guid? source = null,
        Guid? target = null, string state = ExchangeRateResolutionStatesV1.Resolved,
        string provider = ExchangeRateSourcesV1.Tcmb) =>
        new(day ?? Day, source ?? Usd, target ?? Try, "USD", state, provider, false, null, new DateOnly(2026, 12, 8),
            rate, ExchangeRateProvenancesV1.Official, Guid.NewGuid(), "1", null, null);

    [Fact]
    public async Task A_resolved_tcmb_answer_for_the_asked_day_and_pair_is_the_rate()
    {
        var source = new SettingsFinanceTryRateSourceV1(new Owner(_ => Resolved()));

        Assert.Equal(Try, source.TryCurrencyId);
        Assert.Equal(new FinanceTryRateAnswerV1(FinanceTryRateOutcomeV1.Resolved, 35.1234m),
            await source.ReadAsync(Day, Usd, CancellationToken.None));
    }

    public static TheoryData<string> Refused => new()
    {
        "unavailable", "other-source", "other-day", "other-source-currency", "other-target", "zero-rate",
        "negative-rate", "unreadable-rate", "no-rate", "null-answer", "throws",
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task Any_other_answer_or_an_owner_failure_is_no_rate(string kind)
    {
        var source = new SettingsFinanceTryRateSourceV1(new Owner(_ => kind switch
        {
            "unavailable" => Resolved(state: ExchangeRateResolutionStatesV1.Unavailable),
            "other-source" => Resolved(provider: "Manual"),
            "other-day" => Resolved(day: Day.AddDays(-1)),
            "other-source-currency" => Resolved(source: Eur),
            "other-target" => Resolved(target: Eur),
            "zero-rate" => Resolved("0"),
            "negative-rate" => Resolved("-1"),
            "unreadable-rate" => Resolved("35,12"),
            "no-rate" => Resolved(null),
            "null-answer" => null!,
            _ => throw new InvalidOperationException("SENTETIK owner failure"),
        }));

        Assert.Equal(FinanceTryRateAnswerV1.None, await source.ReadAsync(Day, Usd, CancellationToken.None));
    }

    [Fact]
    public async Task Try_itself_is_never_asked_and_caller_cancellation_is_not_swallowed()
    {
        var asked = 0;
        var source = new SettingsFinanceTryRateSourceV1(new Owner(_ => { asked++; return Resolved(); }));
        Assert.Equal(FinanceTryRateAnswerV1.None, await source.ReadAsync(Day, Try, CancellationToken.None));
        Assert.Equal(0, asked);

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.ReadAsync(Day, Usd, cancelled.Token));
    }

    [Fact]
    public async Task An_inner_cancellation_without_caller_cancellation_is_only_no_rate()
    {
        var source = new SettingsFinanceTryRateSourceV1(new Owner(_ => throw new OperationCanceledException("SENTETIK timeout")));
        Assert.Equal(FinanceTryRateAnswerV1.None, await source.ReadAsync(Day, Usd, CancellationToken.None));
    }

    private sealed class Owner(Func<DateOnly, ExchangeRateResolutionV1> answer) : ISettingsExchangeRateResolverV1
    {
        public Task<ExchangeRateResolutionV1> ResolveAsync(DateOnly rateDay, Guid sourceCurrencyId, Guid targetCurrencyId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(answer(rateDay));
        }
    }
}
