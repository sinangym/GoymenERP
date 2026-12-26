using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// Decision 1A over a SYNTHETIC working-terms source: a cash customer's order without a credit limit is told "ödeme sevkte kontrol
/// edilir" — the risk check adds one information-only reason and changes nothing else. Credit, not selected, unreadable, a failing
/// source and an uncomposed source add nothing.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    [Fact]
    public async Task Only_a_cash_customer_gets_the_payment_checked_at_shipment_reason_and_the_result_never_changes()
    {
        var world = new World();
        var approved = await PricedApprovedAsync(world, "cash-notice");
        world.PartyRisk = new FakePartyRisk(FinanceLike([new(Lira, 100m)]));
        var baseline = await world.Service().GetDraftRiskCheckAsync(approved.Draft.Id);
        var notice = new SalesDraftRiskReasonV1("Check", SalesDraftRiskNoticeCodesV1.CashPaymentCheckedAtShipment);

        var cashSource = new FakeCashTerms(SalesPaymentTermsV1.Cash);
        var cash = await world.Service().WithCashTermsNotice(cashSource).GetDraftRiskCheckAsync(approved.Draft.Id);

        Assert.Equal("cash_payment_checked_at_shipment", notice.Code);
        Assert.Equal((baseline.Result, baseline.InLocalCurrency, baseline.InLimitCurrency), (cash.Result, cash.InLocalCurrency, cash.InLimitCurrency));
        Assert.Equal([.. baseline.Reasons, notice], cash.Reasons);
        Assert.Equal(baseline.CreditLimit, cash.CreditLimit);
        Assert.Equal([(Company, Party, Account, approved.Draft.Id)], cashSource.Asked);

        foreach (var terms in new[] { SalesPaymentTermsV1.Credit, SalesPaymentTermsV1.NotSelected, SalesPaymentTermsV1.Unavailable })
        {
            var other = await world.Service().WithCashTermsNotice(new FakeCashTerms(terms)).GetDraftRiskCheckAsync(approved.Draft.Id);
            Assert.Equal(baseline.Reasons, other.Reasons);
            Assert.Equal(baseline.Result, other.Result);
        }

        var failing = await world.Service().WithCashTermsNotice(new FakeCashTerms(null)).GetDraftRiskCheckAsync(approved.Draft.Id);
        Assert.Equal(baseline.Reasons, failing.Reasons);
        var uncomposed = await world.Service().WithCashTermsNotice(null).GetDraftRiskCheckAsync(approved.Draft.Id);
        Assert.Equal(baseline.Reasons, uncomposed.Reasons);
    }

    /// <summary>A SYNTHETIC working-terms source; null terms = the owner fails.</summary>
    private sealed class FakeCashTerms(SalesPaymentTermsV1? terms) : ISalesCashTermsSourceV1
    {
        public List<(Guid Company, Guid Party, Guid Account, Guid Order)> Asked { get; } = [];

        public Task<SalesPaymentTermsV1> ReadAsync(Guid companyId, Guid partyId, Guid companyAccountId, IReadOnlyList<Guid> orderIds,
            CancellationToken cancellationToken = default)
        {
            Asked.Add((companyId, partyId, companyAccountId, Assert.Single(orderIds)));
            return terms is { } answer ? Task.FromResult(answer) : throw new InvalidOperationException("synthetic terms failure");
        }
    }
}

public sealed partial class SalesDraftServiceTests
{
    [Fact]
    public async Task A_new_risk_exception_request_for_a_cash_customer_is_an_unrecorded_409_and_other_terms_keep_todays_behaviour()
    {
        var world = new World();
        var approved = await ApprovedAsync(world);
        var store = new FakeRiskExceptionStore();
        var risk = new FakeRiskOutcomes(SalesRiskOutcome.Unavailable);
        var cashSource = new FakeCashTerms(SalesPaymentTermsV1.Cash);

        var cash = await Assert.ThrowsAsync<SalesDraftServiceException>(() => RiskService(world, store, riskOutcomes: risk)
            .WithCashTermsRefusal(cashSource).RequestRiskExceptionAsync(approved.Draft.Id, RiskOf(), Metadata("cash-1")));

        Assert.Equal((409, "sales_risk_exception_cash_customer"), Status(cash));
        Assert.Equal(SalesRiskExceptionProblemCodesV1.CashCustomer, Assert.Single(cash.Errors).Code);
        Assert.Equal("risk", Assert.Single(cash.Errors).Field);
        Assert.Empty(store.Writes);
        Assert.Empty(store.Refusals);
        Assert.Empty(store.Items);
        Assert.Empty(risk.Asked);
        Assert.Equal([(Company, Party, Account, approved.Draft.Id)], cashSource.Asked);

        // Credit, not selected, unreadable, a failing and an uncomposed source keep today's behaviour: the request is recorded.
        foreach (var source in new ISalesCashTermsSourceV1?[]
                 {
                     new FakeCashTerms(SalesPaymentTermsV1.Credit), new FakeCashTerms(SalesPaymentTermsV1.NotSelected),
                     new FakeCashTerms(SalesPaymentTermsV1.Unavailable), new FakeCashTerms(null), null,
                 })
        {
            var fresh = new FakeRiskExceptionStore();
            var accepted = await RiskService(world, fresh, riskOutcomes: risk).WithCashTermsRefusal(source)
                .RequestRiskExceptionAsync(approved.Draft.Id, RiskOf(), Metadata("cash-1"));
            Assert.Equal((false, "Requested"), (accepted.IsReplay, accepted.Exception.State));
            Assert.Single(fresh.Writes);
        }
    }
}
