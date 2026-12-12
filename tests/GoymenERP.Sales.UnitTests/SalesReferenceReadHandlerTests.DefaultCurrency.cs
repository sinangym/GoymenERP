using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// #1189 7657376509 item 7: the currency a new order or quote of a customer account starts in — the customer's single
/// credit-limit currency, otherwise the company's functional currency; 503 while the customer-finance owner cannot answer;
/// fenced on the accounts binding before and after the owner read, and never an amount.
/// </summary>
public sealed partial class SalesReferenceReadHandlerTests
{
    private const string LimitSource = "finance.party-credit-limit";

    [Fact]
    public async Task Default_currency_is_the_customers_single_credit_limit_currency()
    {
        var f = new Fixture();
        var risk = new PartyRisk { Answer = RiskAnswer(f, Limit(SalesPartyRiskFigureStateV1.Available, (f.SecondCurrency, 250_000m))) };

        var result = await DefaultCurrencyHandler(f, risk).GetAccountDefaultCurrencyAsync(new(f.Party, f.Account));

        Assert.Equal(200, result.StatusCode);
        Assert.Equal(new SalesAccountDefaultCurrencyV1(f.Company, f.Party, f.Account, f.SecondCurrency,
            SalesAccountDefaultCurrencySourcesV1.CustomerCreditLimit), result.Value);
        Assert.Equal((f.Party, f.Account), risk.Asked);
    }

    [Fact]
    public async Task Default_currency_keeps_one_limit_currency_recorded_in_several_amounts()
    {
        var f = new Fixture();
        var risk = new PartyRisk
        {
            Answer = RiskAnswer(f, Limit(SalesPartyRiskFigureStateV1.Available, (f.SecondCurrency, 1m), (f.SecondCurrency, 2m))),
        };

        var result = await DefaultCurrencyHandler(f, risk).GetAccountDefaultCurrencyAsync(new(f.Party, f.Account));

        Assert.Equal((200, f.SecondCurrency, SalesAccountDefaultCurrencySourcesV1.CustomerCreditLimit),
            (result.StatusCode, result.Value!.CurrencyId, result.Value.Source));
    }

    public static TheoryData<string> FunctionalCurrencyCases => new() { "no-limit", "empty", "several" };

    [Theory]
    [MemberData(nameof(FunctionalCurrencyCases))]
    public async Task Default_currency_without_a_single_limit_currency_is_the_company_functional_currency(string limitCase)
    {
        var f = new Fixture();
        var limit = limitCase switch
        {
            "no-limit" => Limit(SalesPartyRiskFigureStateV1.NoSource),
            "empty" => Limit(SalesPartyRiskFigureStateV1.Available),
            _ => Limit(SalesPartyRiskFigureStateV1.Available, (f.Currency, 1m), (f.SecondCurrency, 2m)),
        };
        var risk = new PartyRisk { Answer = RiskAnswer(f, limit) };

        var result = await DefaultCurrencyHandler(f, risk).GetAccountDefaultCurrencyAsync(new(f.Party, f.Account));

        Assert.Equal(200, result.StatusCode);
        Assert.Equal(new SalesAccountDefaultCurrencyV1(f.Company, f.Party, f.Account, SettingsCurrencyIdentitiesV1.TurkishLira,
            SalesAccountDefaultCurrencySourcesV1.CompanyFunctionalCurrency), result.Value);
    }

    [Fact]
    public async Task Default_currency_is_unavailable_when_the_finance_owner_cannot_answer_never_a_guessed_currency()
    {
        var f = new Fixture();
        var unavailable = new PartyRisk { Answer = RiskAnswer(f, Limit(SalesPartyRiskFigureStateV1.Unavailable)) };
        var failing = new PartyRisk { Error = new InvalidOperationException("owner down") };

        Assert.Equal((503, "finance_provider_unavailable"), Outcome(
            await DefaultCurrencyHandler(f, unavailable).GetAccountDefaultCurrencyAsync(new(f.Party, f.Account))));
        Assert.Equal((503, "finance_provider_unavailable"), Outcome(
            await DefaultCurrencyHandler(f, failing).GetAccountDefaultCurrencyAsync(new(f.Party, f.Account))));
        Assert.Equal((503, "finance_provider_unavailable"), Outcome(
            await DefaultCurrencyHandler(f, null).GetAccountDefaultCurrencyAsync(new(f.Party, f.Account))));
    }

    [Fact]
    public async Task Default_currency_refuses_a_malformed_owner_answer()
    {
        var f = new Fixture();
        PartyRisk[] malformed =
        [
            new() { Answer = null },
            new() { Answer = RiskAnswer(f, Limit(SalesPartyRiskFigureStateV1.Available, (Guid.Empty, 1m))) },
            new() { Answer = RiskAnswer(f, Limit(SalesPartyRiskFigureStateV1.Available) with { Source = " " }) },
            new() { Answer = RiskAnswer(f, Limit(SalesPartyRiskFigureStateV1.NoSource) with { Amounts = null! }) },
            new() { Answer = RiskAnswer(f, Limit(SalesPartyRiskFigureStateV1.NoSource)) with { PartyId = Guid.NewGuid() } },
            new() { Answer = RiskAnswer(f, Limit(SalesPartyRiskFigureStateV1.NoSource)) with { CompanyAccountId = Guid.NewGuid() } },
        ];
        foreach (var risk in malformed)
        {
            Assert.Equal((503, "reference_provider_invalid"), Outcome(
                await DefaultCurrencyHandler(f, risk).GetAccountDefaultCurrencyAsync(new(f.Party, f.Account))));
        }
    }

    [Fact]
    public async Task Default_currency_of_another_company_is_forbidden()
    {
        var f = new Fixture();
        var risk = new PartyRisk
        {
            Answer = RiskAnswer(f, Limit(SalesPartyRiskFigureStateV1.Available, (f.SecondCurrency, 1m))) with { CompanyId = Guid.NewGuid() },
        };

        var result = await DefaultCurrencyHandler(f, risk).GetAccountDefaultCurrencyAsync(new(f.Party, f.Account));

        Assert.Equal((403, null), (result.StatusCode, result.Value));
    }

    [Fact]
    public async Task Default_currency_is_denied_before_the_owner_read_without_the_accounts_binding()
    {
        var f = new Fixture();
        f.Auth.Allowed = false;
        var risk = new PartyRisk { Answer = RiskAnswer(f, Limit(SalesPartyRiskFigureStateV1.NoSource)) };

        Assert.Equal(403, (await DefaultCurrencyHandler(f, risk).GetAccountDefaultCurrencyAsync(new(f.Party, f.Account))).StatusCode);
        Assert.Equal(403, (await DefaultCurrencyHandler(new Fixture(), risk, new()).GetAccountDefaultCurrencyAsync(
            new(f.Party, f.Account))).StatusCode);
        f.Auth.Allowed = true;
        f.User.IsAuthenticated = false;
        Assert.Equal(401, (await DefaultCurrencyHandler(f, risk).GetAccountDefaultCurrencyAsync(new(f.Party, f.Account))).StatusCode);
        Assert.Equal(0, risk.Calls);
    }

    [Fact]
    public async Task Default_currency_answer_is_discarded_when_the_authority_is_lost_or_the_company_moves_during_the_owner_read()
    {
        var f = new Fixture();
        var revoked = new PartyRisk
        {
            Answer = RiskAnswer(f, Limit(SalesPartyRiskFigureStateV1.Available, (f.SecondCurrency, 1m))),
            OnRead = () => f.Auth.Allowed = false,
        };
        Assert.Equal((403, null), Value(await DefaultCurrencyHandler(f, revoked).GetAccountDefaultCurrencyAsync(new(f.Party, f.Account))));

        var g = new Fixture();
        var moved = new PartyRisk
        {
            Answer = RiskAnswer(g, Limit(SalesPartyRiskFigureStateV1.Available, (g.SecondCurrency, 1m))),
            OnRead = () => g.Context.Set(Guid.NewGuid()),
        };
        Assert.Equal((403, null), Value(await DefaultCurrencyHandler(g, moved).GetAccountDefaultCurrencyAsync(new(g.Party, g.Account))));

        var h = new Fixture();
        var denied = new PartyRisk { Error = new UnauthorizedAccessException() };
        Assert.Equal(403, (await DefaultCurrencyHandler(h, denied).GetAccountDefaultCurrencyAsync(new(h.Party, h.Account))).StatusCode);
    }

    [Fact]
    public async Task Default_currency_rejects_empty_identities_before_the_owner_read()
    {
        var f = new Fixture();
        var risk = new PartyRisk { Answer = RiskAnswer(f, Limit(SalesPartyRiskFigureStateV1.NoSource)) };

        Assert.Equal((400, "validation_failed"), Outcome(
            await DefaultCurrencyHandler(f, risk).GetAccountDefaultCurrencyAsync(new(Guid.Empty, f.Account))));
        Assert.Equal((400, "validation_failed"), Outcome(
            await DefaultCurrencyHandler(f, risk).GetAccountDefaultCurrencyAsync(new(f.Party, Guid.Empty))));
        Assert.Equal(0, risk.Calls);
    }

    [Theory]
    [MemberData(nameof(PoolWriteNames))]
    public async Task Default_currency_answers_the_holder_of_one_order_request_or_quote_write_name(string held)
    {
        var f = new Fixture();
        f.Auth.Granted = [(held, f.Company)];
        var risk = new PartyRisk { Answer = RiskAnswer(f, Limit(SalesPartyRiskFigureStateV1.NoSource)) };

        var result = await DefaultCurrencyHandler(f, risk, PoolBindings).GetAccountDefaultCurrencyAsync(new(f.Party, f.Account));

        Assert.Equal(200, result.StatusCode);
    }

    private static (int, string?) Outcome<T>(SalesReferenceReadResult<T> result) where T : class => (result.StatusCode, result.Code);
    private static (int, T?) Value<T>(SalesReferenceReadResult<T> result) where T : class => (result.StatusCode, result.Value);

    private static SalesReferenceReadHandler DefaultCurrencyHandler(Fixture f, PartyRisk? risk, SalesReferenceReadBindings? bindings = null) =>
        new(f.Context, f.User, f.Auth, f.Accounts, f.Settings, f.Products, bindings ?? Fixture.Bindings,
            f.Candidates, f.ContactInformation, null, null, risk);

    private static SalesPartyRiskFigureV1 Limit(SalesPartyRiskFigureStateV1 state, params (Guid Currency, decimal Amount)[] amounts) =>
        new(state, LimitSource, [.. amounts.Select(amount => new SalesPartyRiskAmountV1(amount.Currency, amount.Amount))], null,
            state == SalesPartyRiskFigureStateV1.Available ? null : "finance_credit_limit_not_set");

    private static SalesPartyRiskReadAnswerV1 RiskAnswer(Fixture f, SalesPartyRiskFigureV1 limit)
    {
        var none = new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Available, "finance.open-items", [], true, null);
        return new(f.Company, f.Party, f.Account, none, limit, none with { Source = "finance.collateral" });
    }

    private sealed class PartyRisk : ISalesPartyRiskReadPortV1
    {
        public int Calls { get; private set; }
        public Action? OnRead { get; init; }
        public Exception? Error { get; init; }
        public (Guid PartyId, Guid CompanyAccountId)? Asked { get; private set; }
        public SalesPartyRiskReadAnswerV1? Answer { get; init; }
        public Task<SalesPartyRiskReadAnswerV1> ReadPartyRiskAsync(Guid partyId, Guid companyAccountId,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            Asked = (partyId, companyAccountId);
            OnRead?.Invoke();
            return Error is null ? Task.FromResult(Answer!) : Task.FromException<SalesPartyRiskReadAnswerV1>(Error);
        }
    }
}
