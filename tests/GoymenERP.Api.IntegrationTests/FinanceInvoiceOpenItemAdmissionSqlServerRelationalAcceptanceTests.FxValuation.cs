using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceInvoiceOpenItemAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly DateOnly FxValuationDay = new(2000, 1, 1);

    [SqlServerFact]
    public async Task Fx_valuation_values_a_past_day_from_dated_sql_facts_and_today_from_current_open_amounts()
    {
        // FX-B (FNS-D158, FNS-D161, YOL-D105; SINAN-CEVAP 2026-12-09): actual Finance admission and dated customer-return
        // credit in SQL Server, then the actual valuation service over the actual dated owner read. Rates are a synthetic
        // TCMB source: 35 on the valuation day, 36 on any other day. Nothing is written by the report.
        await using var run = await Run.StartAsync();
        var first = Invoice(FinanceInvoiceProducerV1.Sales, Dollar, "34.25", Installment(1, "1000.00", "34250.00"))
            with { EconomicDate = FxValuationDay };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "fx-first", first)).Outcome);
        // A later partial reduction (a 400 USD return ten days after the day) does not reduce the day's open amount.
        // 400 × 34.25 = 13700.00 at the invoice's own rate.
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.ForeignReturnWithEconomicDateAsync(first, "400.00", "13700.00", FxValuationDay.AddDays(10))).Outcome);
        // An invoice dated after the day stays out of it; one entered now with the day's date is in it (late entry).
        var after = Invoice(FinanceInvoiceProducerV1.Sales, Dollar, "35.5", Installment(1, "500.00", "17750.00"))
            with { EconomicDate = FxValuationDay.AddDays(5) };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "fx-after", after)).Outcome);
        var late = Invoice(FinanceInvoiceProducerV1.Sales, Dollar, "34.1", Installment(1, "10.00", "341.00"))
            with { EconomicDate = FxValuationDay };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "fx-late", late)).Outcome);

        var past = await Value(FxValuationDay);
        Assert.Equal(FxValuationOutcome.Found, past.Outcome);
        Assert.Equal((FxValuationDay, FxValuationBasis.Historical), (past.Report!.RateDay, past.Report.Basis));
        Assert.Equal(new[] { first.Installments[0].OpenItemId, late.Installments[0].OpenItemId }.Order(),
            past.Report.Lines.Select(line => line.OpenItemId).Order());
        var firstThen = Assert.Single(past.Report.Lines, line => line.OpenItemId == first.Installments[0].OpenItemId);
        // 1000 × 34.25 = 34250.00 base; 1000 × 35 = 35000.00 value; gain 750.00.
        Assert.Equal((new MoneyText("1000.00", Dollar), "34.25"), (firstThen.Outstanding, firstThen.InvoiceRate));
        Assert.Equal(new FxDifferenceV1(FxDifferenceEffect.Gain, new MoneyText("750.00", Lira)), firstThen.Difference);
        // 10 × 34.1 = 341.00; 10 × 35 = 350.00; gain 9.00. Total 759.00.
        Assert.Equal(new FxDifferenceV1(FxDifferenceEffect.Gain, new MoneyText("759.00", Lira)), past.Report.Net);

        var today = await Value(null);
        Assert.Equal(FxValuationOutcome.Found, today.Outcome);
        Assert.Equal(FxValuationBasis.Current, today.Report!.Basis);
        Assert.Equal(3, today.Report.Lines.Count);
        Assert.Equal(new MoneyText("600.00", Dollar),
            Assert.Single(today.Report.Lines, line => line.OpenItemId == first.Installments[0].OpenItemId).Outstanding);
        // 600: 20550.00 → 21600.00 (+1050.00); 500: 17750.00 → 18000.00 (+250.00); 10: 341.00 → 360.00 (+19.00).
        Assert.Equal(new FxDifferenceV1(FxDifferenceEffect.Gain, new MoneyText("1319.00", Lira)), today.Report.Net);
        Assert.Equal("600.00", await run.ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id=@id",
            ("@id", first.Installments[0].OpenItemId)));

        async Task<FxValuationResultV1> Value(DateOnly? day)
        {
            await using var db = run.EconomicDateContext();
            var company = new CompanyContext(); company.Set(CompanyA);
            var user = new FixedCurrentUser(Actor, CompanyA);
            var permissions = new HistoricalReadPermission();
            var service = new FinanceFxValuationService(db, company, user, permissions, new SyntheticFxRates(),
                TimeProvider.System, new FinanceOpenItemReadService(db, company, user, permissions));
            var result = await service.ValueAuthorizedAsync(new FinanceContext(CompanyA, Actor, "SENTETIK-fx-valuation", null),
                day, CancellationToken.None);
            Assert.False(db.ChangeTracker.HasChanges());
            return result;
        }
    }

    private sealed partial class Run
    {
        /// <summary>The same actual customer-return acceptance as <c>ReturnWithEconomicDateAsync</c>, for a foreign invoice.</summary>
        public async Task<FinanceInvoiceAcceptanceResultV2> ForeignReturnWithEconomicDateAsync(
            FinanceInvoiceOpenItemAdmissionV1 invoice, string amount, string functionalAmount, DateOnly businessDate)
        {
            var company = new CompanyContext(); company.Set(CompanyA);
            var audit = new AuditEventCollector();
            await using var db = new FinanceDbContext(Options(company, audit), company);
            var owner = new FinanceInvoiceAcceptanceService(db, company, new FixedCurrentUser(Actor, CompanyA),
                new EconomicReturnAuthority(), audit, new FinanceAuditEnvelope("synthetic.finance.invoice-acceptances.accept",
                    ["SENTETIK-FINANCE"], "Web"), TimeProvider.System);
            return await owner.AcceptAsync(new(CompanyA, Actor, "SENTETIK-fx-return-date", null),
                new CommandMetadata($"fx-economic-date-credit-{Guid.NewGuid():N}"),
                new FinanceInvoiceAcceptanceV2(Guid.NewGuid(), FinanceInvoiceProducerV1.Sales, FinanceInvoiceAcceptanceKindV2.CustomerReturn,
                    Guid.NewGuid(), "1", invoice.InvoiceId, invoice.InvoiceVersion, invoice.PartyId, invoice.CompanyAccountId,
                    invoice.CurrencyId, amount, functionalAmount, businessDate), CancellationToken.None);
        }
    }

    private sealed class SyntheticFxRates : IFinanceTryRateSourceV1
    {
        public Guid TryCurrencyId => Lira;

        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId, CancellationToken cancellationToken) =>
            Task.FromResult(currencyId == Dollar
                ? new FinanceTryRateAnswerV1(FinanceTryRateOutcomeV1.Resolved, rateDay == FxValuationDay ? 35m : 36m)
                : FinanceTryRateAnswerV1.None);
    }
}
