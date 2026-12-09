using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FX-B golden and report (FNS-D158, FNS-D160, FNS-D161, FNS-D164, YOL-D105): an open foreign item's TL base is its
/// outstanding amount at its own invoice rate, its value the outstanding amount at the day's TCMB forex selling rate,
/// each rounded to kuruş half away from zero; a receivable worth more is a gain, a payable worth more a loss. Lines
/// without a base or a rate are listed and counted, never folded into a total. Only the context company's open non-TRY
/// items are read; both authorities are required. SENTETIK / NOT_ENV (in-memory).
/// </summary>
public sealed class FinanceFxValuationTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherCompany = Guid.Parse("99999999-9999-4999-8999-999999999999");
    private static readonly Guid Try = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Usd = Guid.Parse("23232323-2323-4232-8232-232323232323");
    private static readonly Guid Eur = Guid.Parse("24242424-2424-4242-8242-242424242424");
    private static readonly Guid Party = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid Account = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly DateOnly Today = new(2026, 12, 9);
    private const string Actor = "SENTETIK-muhasebe";

    public static TheoryData<string, string, string, string, string, string, string> Golden => new()
    {
        // direction, outstanding, invoice rate, day rate → base TL, value TL, signed effect (gain positive)
        { "Receivable", "1000", "34.2500", "35.1234", "34250.00", "35123.40", "873.40" },
        { "Payable", "1000", "34.2500", "35.1234", "34250.00", "35123.40", "-873.40" },
        { "Receivable", "100", "36", "35.5", "3600.00", "3550.00", "-50.00" },
        { "Payable", "100", "36", "35.5", "3600.00", "3550.00", "50.00" },
        // ,005 goes up on each figure separately: 1 × 2.345 = 2.35 and 1 × 2.355 = 2.36.
        { "Receivable", "1", "2.345", "2.355", "2.35", "2.36", "0.01" },
        // Partially paid: only the outstanding is valued (YOL-D105).
        { "Receivable", "250.50", "34.1", "34.1", "8542.05", "8542.05", "0.00" },
    };

    [Theory]
    [MemberData(nameof(Golden))]
    public void The_calculator_values_each_figure_at_kurus_and_signs_the_effect_by_direction(string direction,
        string outstanding, string invoiceRate, string dayRate, string expectedBase, string expectedValue, string expectedEffect)
    {
        var figures = FxValuationCalculatorV1.Calculate(new FxValuationInputV1(
            Enum.Parse<FinanceOpenItemDirectionV1>(direction), D(outstanding), D(invoiceRate), D(dayRate)));

        Assert.Equal(FxValuationLineState.Calculated, figures.State);
        Assert.Equal(D(expectedBase), figures.BaseTry);
        Assert.Equal(D(expectedValue), figures.ValuedTry);
        Assert.Equal(D(expectedEffect), figures.SignedEffect);
    }

    [Fact]
    public void A_missing_invoice_rate_is_base_unknown_and_a_missing_day_rate_is_rate_unavailable()
    {
        Assert.Equal(new FxValuationFiguresV1(FxValuationLineState.BaseUnknown, null, null, null),
            FxValuationCalculatorV1.Calculate(new FxValuationInputV1(FinanceOpenItemDirectionV1.Receivable, 10m, null, 35m)));
        Assert.Equal(new FxValuationFiguresV1(FxValuationLineState.BaseUnknown, null, null, null),
            FxValuationCalculatorV1.Calculate(new FxValuationInputV1(FinanceOpenItemDirectionV1.Receivable, 10m, 0m, 35m)));
        Assert.Equal(new FxValuationFiguresV1(FxValuationLineState.RateUnavailable, 340m, null, null),
            FxValuationCalculatorV1.Calculate(new FxValuationInputV1(FinanceOpenItemDirectionV1.Payable, 10m, 34m, null)));
        Assert.Equal(new FxDifferenceV1(FxDifferenceEffect.Loss, new MoneyText("873.40", Try)),
            FxValuationCalculatorV1.Difference(-873.4m, Try));
    }

    [Fact]
    public async Task The_report_values_only_the_companys_open_foreign_items_and_totals_only_calculated_lines()
    {
        await using var run = new Run();
        var gain = await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Receivable, "1000", "34.2500");
        var loss = await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Payable, "100", "34");
        var noBase = await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Receivable, "5", null);
        var noRate = await run.SeedAsync(Company, Eur, FinanceOpenItemDirectionCodes.Receivable, "10", "37");
        await run.SeedAsync(Company, Try, FinanceOpenItemDirectionCodes.Receivable, "999", null);
        await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Receivable, "777", "30",
            FinanceOpenItemStatuses.Closed);
        await run.SeedAsync(OtherCompany, Usd, FinanceOpenItemDirectionCodes.Receivable, "5000", "30");

        var rates = new Rates((Usd, 35.1234m));
        await using var scope = run.Read(Company, rates: rates);
        var result = await scope.Service.ValueAuthorizedAsync(scope.Context, CancellationToken.None);

        Assert.Equal(FxValuationOutcome.Found, result.Outcome);
        var report = result.Report!;
        Assert.Equal((Company, Today), (report.CompanyId, report.RateDay));
        Assert.Equal(new[] { gain, loss, noBase, noRate }.Order(), report.Lines.Select(line => line.OpenItemId).Order());

        var gainLine = Assert.Single(report.Lines, line => line.OpenItemId == gain);
        Assert.Equal(FxValuationLineState.Calculated, gainLine.State);
        Assert.Equal("34.2500", gainLine.InvoiceRate);
        Assert.Equal(new MoneyText("34250.00", Try), gainLine.BaseTry);
        Assert.Equal(new MoneyText("35123.40", Try), gainLine.ValuedTry);
        Assert.Equal(new FxDifferenceV1(FxDifferenceEffect.Gain, new MoneyText("873.40", Try)), gainLine.Difference);
        // Payable 100 USD: base 3400.00, value 3512.34 → loss 112.34.
        Assert.Equal(new FxDifferenceV1(FxDifferenceEffect.Loss, new MoneyText("112.34", Try)),
            Assert.Single(report.Lines, line => line.OpenItemId == loss).Difference);
        var unknown = Assert.Single(report.Lines, line => line.OpenItemId == noBase);
        Assert.Equal((FxValuationLineState.BaseUnknown, (string?)null, (MoneyText?)null, (FxDifferenceV1?)null),
            (unknown.State, unknown.InvoiceRate, unknown.BaseTry, unknown.Difference));
        var rateless = Assert.Single(report.Lines, line => line.OpenItemId == noRate);
        Assert.Equal(FxValuationLineState.RateUnavailable, rateless.State);
        Assert.Equal(new MoneyText("370.00", Try), rateless.BaseTry);
        Assert.Null(rateless.ValuedTry);

        Assert.Equal(new MoneyText("873.40", Try), report.TotalGain);
        Assert.Equal(new MoneyText("112.34", Try), report.TotalLoss);
        Assert.Equal(new FxDifferenceV1(FxDifferenceEffect.Gain, new MoneyText("761.06", Try)), report.Net);
        Assert.Equal((1, 1), (report.RateUnavailableCount, report.BaseUnknownCount));
        Assert.DoesNotContain(rates.Asked, asked => asked.Currency == Try);
        Assert.All(rates.Asked, asked => Assert.Equal(Today, asked.Day));
    }

    [Fact]
    public async Task The_report_is_refused_without_either_authority_or_a_rate_source_and_never_reads_rates_then()
    {
        await using var run = new Run();
        await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Receivable, "10", "34");

        var rates = new Rates((Usd, 35m));
        await using (var scope = run.Read(Company, new DenyAmount(), rates))
        {
            Assert.Equal(new FxValuationResultV1(FxValuationOutcome.Denied, null),
                await scope.Service.ValueAuthorizedAsync(scope.Context, CancellationToken.None));
        }

        await using (var scope = run.Read(Company, new UnavailableAll(), rates))
        {
            Assert.Equal(FxValuationOutcome.Unavailable,
                (await scope.Service.ValueAuthorizedAsync(scope.Context, CancellationToken.None)).Outcome);
        }

        Assert.Empty(rates.Asked);

        await using (var scope = run.Read(Company))
        {
            Assert.Equal(FxValuationOutcome.Unavailable,
                (await scope.Service.ValueAuthorizedAsync(scope.Context, CancellationToken.None)).Outcome);
        }

        await using (var scope = run.Read(Company, rates: rates))
        {
            var foreign = scope.Context with { CompanyId = OtherCompany };
            Assert.Equal(FxValuationOutcome.Denied,
                (await scope.Service.ValueAuthorizedAsync(foreign, CancellationToken.None)).Outcome);
        }
    }

    [Fact]
    public async Task A_failing_rate_read_is_only_a_missing_rate_and_a_broken_stored_rate_withholds_the_report()
    {
        await using var run = new Run();
        await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Receivable, "10", "34");

        await using (var scope = run.Read(Company, rates: new FailingRates()))
        {
            var report = (await scope.Service.ValueAuthorizedAsync(scope.Context, CancellationToken.None)).Report!;
            Assert.Equal(FxValuationLineState.RateUnavailable, Assert.Single(report.Lines).State);
            Assert.Equal(new FxDifferenceV1(FxDifferenceEffect.Zero, new MoneyText("0.00", Try)), report.Net);
        }

        await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Receivable, "10", "34,5");
        await using (var scope = run.Read(Company, rates: new Rates((Usd, 35m))))
        {
            Assert.Equal(new FxValuationResultV1(FxValuationOutcome.Unavailable, null),
                await scope.Service.ValueAuthorizedAsync(scope.Context, CancellationToken.None));
        }
    }

    private static decimal D(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);

    private sealed class Run : IAsyncDisposable
    {
        private readonly string databaseName = $"finance-fx-valuation-{Guid.NewGuid():N}";

        private FinanceDbContext Context(Guid company, out CompanyContext companyContext)
        {
            companyContext = new CompanyContext();
            companyContext.Set(company);
            return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(databaseName).Options, companyContext);
        }

        public Scope Read(Guid company, IFinancePermissionPort? permissions = null, IFinanceTryRateSourceV1? rates = null)
        {
            var context = Context(company, out var companyContext);
            var service = new FinanceFxValuationService(context, companyContext, new User(Actor, company),
                permissions ?? new AllowAll(), rates, new FixedClock());
            return new Scope(context, service, new FinanceContext(company, Actor, $"fx-{Guid.NewGuid():N}", null));
        }

        public async Task<Guid> SeedAsync(Guid company, Guid currency, int direction, string outstanding, string? rate,
            int status = FinanceOpenItemStatuses.Open)
        {
            await using var context = Context(company, out _);
            var admitted = new DateTimeOffset(2026, 9, 10, 10, 0, 0, TimeSpan.Zero);
            var row = new FinanceOpenItemRow
            {
                Direction = direction,
                Id = Guid.NewGuid(), CompanyId = company,
                SourceKind = direction == FinanceOpenItemDirectionCodes.Payable
                    ? FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment
                    : FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
                SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1",
                SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "synthetic-v1", SourceBatchChecksum = new string('f', 64),
                PartyId = Party, CompanyAccountId = Account, CurrencyId = currency,
                OriginalAmountText = outstanding, OutstandingAmountText = outstanding,
                ExchangeRateText = rate, FunctionalAmountText = rate is null ? null : "0",
                DueOn = new DateOnly(2026, 10, 10), Status = status, Version = 1,
                CreatedBy = "synthetic", CreatedAtUtc = admitted, UpdatedBy = "synthetic", UpdatedAtUtc = admitted,
            };
            context.OpenItems.Add(row);
            await context.SaveChangesAsync();
            return row.Id;
        }

        public async ValueTask DisposeAsync()
        {
            await using var context = Context(Company, out _);
            await context.Database.EnsureDeletedAsync();
        }
    }

    private sealed class Scope(FinanceDbContext db, IFinanceFxValuationServiceV1 service, FinanceContext context)
        : IAsyncDisposable
    {
        public IFinanceFxValuationServiceV1 Service => service;
        public FinanceContext Context => context;
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    /// <summary>09:00 UTC on 9 December 2026 is noon of the same Europe/Istanbul business day.</summary>
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 9, 9, 0, 0, TimeSpan.Zero);
    }

    private sealed class Rates(params (Guid Currency, decimal Rate)[] rates) : IFinanceTryRateSourceV1
    {
        public List<(DateOnly Day, Guid Currency)> Asked { get; } = [];

        public Guid TryCurrencyId => Try;

        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId, CancellationToken cancellationToken)
        {
            Asked.Add((rateDay, currencyId));
            var found = rates.Where(rate => rate.Currency == currencyId).Select(rate => (decimal?)rate.Rate).FirstOrDefault();
            return Task.FromResult(found is { } value
                ? new FinanceTryRateAnswerV1(FinanceTryRateOutcomeV1.Resolved, value)
                : FinanceTryRateAnswerV1.None);
        }
    }

    private sealed class FailingRates : IFinanceTryRateSourceV1
    {
        public Guid TryCurrencyId => Try;

        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("SENTETIK rate store down");
    }

    private sealed class AllowAll : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    private sealed class UnavailableAll : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Unavailable);
    }

    private sealed class DenyAmount : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(action == FinanceAction.ReadPartyLedgerAmount
            ? PermissionDecision.Denied
            : PermissionDecision.Allowed);
    }

    private sealed class User(string actor, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
