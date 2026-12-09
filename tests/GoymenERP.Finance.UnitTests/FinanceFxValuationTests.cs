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
        var result = await scope.Service.ValueAuthorizedAsync(scope.Context, null, CancellationToken.None);

        Assert.Equal(FxValuationOutcome.Found, result.Outcome);
        var report = result.Report!;
        Assert.Equal((Company, Today, FxValuationBasis.Current), (report.CompanyId, report.RateDay, report.Basis));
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
                await scope.Service.ValueAuthorizedAsync(scope.Context, null, CancellationToken.None));
        }

        await using (var scope = run.Read(Company, new UnavailableAll(), rates))
        {
            Assert.Equal(FxValuationOutcome.Unavailable,
                (await scope.Service.ValueAuthorizedAsync(scope.Context, null, CancellationToken.None)).Outcome);
        }

        Assert.Empty(rates.Asked);

        await using (var scope = run.Read(Company))
        {
            Assert.Equal(FxValuationOutcome.Unavailable,
                (await scope.Service.ValueAuthorizedAsync(scope.Context, null, CancellationToken.None)).Outcome);
        }

        await using (var scope = run.Read(Company, rates: rates))
        {
            var foreign = scope.Context with { CompanyId = OtherCompany };
            Assert.Equal(FxValuationOutcome.Denied,
                (await scope.Service.ValueAuthorizedAsync(foreign, null, CancellationToken.None)).Outcome);
        }
    }

    [Fact]
    public async Task A_failing_rate_read_is_only_a_missing_rate_and_a_broken_stored_rate_withholds_the_report()
    {
        await using var run = new Run();
        await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Receivable, "10", "34");

        await using (var scope = run.Read(Company, rates: new FailingRates()))
        {
            var report = (await scope.Service.ValueAuthorizedAsync(scope.Context, null, CancellationToken.None)).Report!;
            Assert.Equal(FxValuationLineState.RateUnavailable, Assert.Single(report.Lines).State);
            Assert.Equal(new FxDifferenceV1(FxDifferenceEffect.Zero, new MoneyText("0.00", Try)), report.Net);
        }

        await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Receivable, "10", "34,5");
        await using (var scope = run.Read(Company, rates: new Rates((Usd, 35m))))
        {
            Assert.Equal(new FxValuationResultV1(FxValuationOutcome.Unavailable, null),
                await scope.Service.ValueAuthorizedAsync(scope.Context, null, CancellationToken.None));
        }
    }

    private static readonly DateOnly MonthEnd = new(2026, 11, 30);

    [Fact]
    public async Task A_past_day_values_the_open_amount_of_that_day_so_a_later_partial_collection_does_not_reduce_it()
    {
        // SINAN-CEVAP 2026-12-09: a 1000 USD invoice of 10 November, 400 collected on 3 December. On 30 November the
        // whole 1000 was open; today only 600 is.
        await using var run = new Run();
        var item = await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Receivable, "600", "34.25",
            original: "1000", economicDate: new DateOnly(2026, 11, 10), version: 2);
        await run.SeedCollectionAsync(item, Usd, "400", new DateOnly(2026, 12, 3));
        var rates = new Rates((Usd, 35.1234m)) { [MonthEnd] = 35m };

        await using (var scope = run.Read(Company, rates: rates))
        {
            var report = (await scope.Service.ValueAuthorizedAsync(scope.Context, MonthEnd, CancellationToken.None)).Report!;
            Assert.Equal((MonthEnd, FxValuationBasis.Historical), (report.RateDay, report.Basis));
            var line = Assert.Single(report.Lines);
            // 1000 × 34.25 = 34250.00 base; 1000 × 35 = 35000.00 value; gain 750.00.
            Assert.Equal(new MoneyText("1000", Usd), line.Outstanding);
            Assert.Equal(new MoneyText("34250.00", Try), line.BaseTry);
            Assert.Equal(new MoneyText("35000.00", Try), line.ValuedTry);
            Assert.Equal("35", line.ValuationRate);
            Assert.Equal(new FxDifferenceV1(FxDifferenceEffect.Gain, new MoneyText("750.00", Try)), line.Difference);
            Assert.Contains((MonthEnd, Usd), rates.Asked);
        }

        await using (var scope = run.Read(Company, rates: rates))
        {
            var report = (await scope.Service.ValueAuthorizedAsync(scope.Context, null, CancellationToken.None)).Report!;
            var line = Assert.Single(report.Lines);
            // Today: 600 × 34.25 = 20550.00; 600 × 35.1234 = 21074.04; gain 524.04.
            Assert.Equal(new MoneyText("600", Usd), line.Outstanding);
            Assert.Equal(new FxDifferenceV1(FxDifferenceEffect.Gain, new MoneyText("524.04", Try)), line.Difference);
        }
    }

    [Fact]
    public async Task A_past_day_leaves_out_an_invoice_dated_after_it_and_takes_in_one_entered_late_with_an_earlier_date()
    {
        await using var run = new Run();
        var dated = await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Payable, "100", "34",
            economicDate: new DateOnly(2026, 11, 20));
        await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Payable, "500", "35.5",
            economicDate: new DateOnly(2026, 12, 5));
        // Entered on 8 December with a 25 November invoice date: it changes the 30 November report (late entry).
        var late = await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Receivable, "10", "34.1",
            economicDate: new DateOnly(2026, 11, 25), createdAtUtc: new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
        await run.SeedAsync(Company, Try, FinanceOpenItemDirectionCodes.Receivable, "999", null,
            economicDate: new DateOnly(2026, 11, 1));

        await using var scope = run.Read(Company, rates: new Rates { [MonthEnd] = 35m });
        var result = await scope.Service.ValueAuthorizedAsync(scope.Context, MonthEnd, CancellationToken.None);
        Assert.Equal(FxValuationOutcome.Found, result.Outcome);
        var report = result.Report!;

        Assert.Equal(new[] { dated, late }.Order(), report.Lines.Select(line => line.OpenItemId).Order());
        // Payable 100: base 3400.00, value 3500.00 → loss 100.00. Receivable 10: base 341.00, value 350.00 → gain 9.00.
        Assert.Equal(new FxDifferenceV1(FxDifferenceEffect.Loss, new MoneyText("100.00", Try)),
            Assert.Single(report.Lines, line => line.OpenItemId == dated).Difference);
        Assert.Equal(new FxDifferenceV1(FxDifferenceEffect.Gain, new MoneyText("9.00", Try)),
            Assert.Single(report.Lines, line => line.OpenItemId == late).Difference);
        Assert.Equal(new FxDifferenceV1(FxDifferenceEffect.Loss, new MoneyText("91.00", Try)), report.Net);
    }

    [Fact]
    public async Task A_future_day_is_invalid_and_an_item_without_a_known_date_withholds_a_past_report()
    {
        await using var run = new Run();
        await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Receivable, "10", "34");

        await using var scope = run.Read(Company, rates: new Rates((Usd, 35m)));
        Assert.Equal(new FxValuationResultV1(FxValuationOutcome.Invalid, null),
            await scope.Service.ValueAuthorizedAsync(scope.Context, Today.AddDays(1), CancellationToken.None));
        // The seeded item has no economic date: its open amount on a past day is unknown, so nothing is guessed.
        Assert.Equal(new FxValuationResultV1(FxValuationOutcome.Unavailable, null),
            await scope.Service.ValueAuthorizedAsync(scope.Context, MonthEnd, CancellationToken.None));
        Assert.Equal(FxValuationOutcome.Found,
            (await scope.Service.ValueAuthorizedAsync(scope.Context, Today, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task A_past_day_walk_is_bounded_a_repeated_cursor_is_unavailable_and_too_many_items_are_refused_not_cut()
    {
        await using var run = new Run();
        await using (var scope = run.Read(Company, rates: new Rates { [MonthEnd] = 35m },
            owner: new PagedOwner(_ => (Array.Empty<FinanceOpenItemViewV1>(), "SENTETIK-same-cursor"))))
        {
            Assert.Equal(new FxValuationResultV1(FxValuationOutcome.Unavailable, null),
                await scope.Service.ValueAuthorizedAsync(scope.Context, MonthEnd, CancellationToken.None));
        }

        var item = View(Guid.NewGuid());
        var calls = 0;
        await using (var scope = run.Read(Company, rates: new Rates { [MonthEnd] = 35m },
            owner: new PagedOwner(_ => { calls++; return ([item], "SENTETIK-cursor-" + calls); })))
        {
            Assert.Equal(new FxValuationResultV1(FxValuationOutcome.TooManyOpenItems, null),
                await scope.Service.ValueAuthorizedAsync(scope.Context, MonthEnd, CancellationToken.None));
            Assert.Equal(FxValuationRules.MaximumHistoricalScannedItems + 1, calls);
        }
    }

    private static FinanceOpenItemViewV1 View(Guid id) => new(id, Company, FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
        Guid.NewGuid(), Guid.NewGuid(), "1", Party, Account, Try, "1", null, FinanceOpenItemStatusV1.Closed,
        new DateTimeOffset(2026, 9, 10, 10, 0, 0, TimeSpan.Zero), new AmountView(AmountDisclosure.Visible, new MoneyText("1", Try)),
        new AmountView(AmountDisclosure.Visible, new MoneyText("0", Try)), FinanceOpenItemDirectionV1.Receivable);

    /// <summary>A synthetic owner dated read that answers every page from <paramref name="page"/>.</summary>
    private sealed class PagedOwner(Func<string?, (FinanceOpenItemViewV1[] Items, string? Next)> page) : IFinanceOpenItemReadServiceV1
    {
        public Task<ReadResult<FinanceOpenItemPageV1>> ListPositionsAsOfAuthorizedAsync(FinanceContext context, DateOnly asOf,
            FinanceOpenItemDirectionV1 direction, SourceListRequest request, CancellationToken cancellationToken)
        {
            var (items, next) = page(request.Cursor);
            return Task.FromResult(new ReadResult<FinanceOpenItemPageV1>(ReadOutcome.Found,
                new FinanceOpenItemPageV1(context.CompanyId, items.Select(item => item with { Direction = direction }).ToList(), next)));
        }

        public Task<ReadResult<FinanceOpenItemPageV1>> ListAuthorizedAsync(FinanceContext context, SourceListRequest request,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ReadResult<FinanceOpenItemViewV1>> DetailAuthorizedAsync(FinanceContext context, Guid openItemId,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [Fact]
    public async Task An_authority_revoked_during_the_reads_withholds_the_whole_report_after_the_rates_were_read()
    {
        await using var run = new Run();
        await run.SeedAsync(Company, Usd, FinanceOpenItemDirectionCodes.Receivable, "10", "34");

        var rates = new Rates((Usd, 35m));
        await using var scope = run.Read(Company, new RevokedAfterFirstLedgerRead(), rates);
        Assert.Equal(new FxValuationResultV1(FxValuationOutcome.Denied, null),
            await scope.Service.ValueAuthorizedAsync(scope.Context, null, CancellationToken.None));
        // The rates were read before the second measurement; what was read is not disclosed.
        Assert.Single(rates.Asked);
    }

    /// <summary>Allows the first ledger measurement and denies every later one (a grant revoked mid-request).</summary>
    private sealed class RevokedAfterFirstLedgerRead : IFinancePermissionPort
    {
        private int reads;

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(action switch
        {
            FinanceAction.ReadPartyLedger => Interlocked.Increment(ref reads) == 1 ? PermissionDecision.Allowed : PermissionDecision.Denied,
            FinanceAction.ReadPartyLedgerAmount => PermissionDecision.Allowed,
            _ => PermissionDecision.Denied,
        });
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

        public Scope Read(Guid company, IFinancePermissionPort? permissions = null, IFinanceTryRateSourceV1? rates = null,
            IFinanceOpenItemReadServiceV1? owner = null)
        {
            var context = Context(company, out var companyContext);
            var user = new User(Actor, company);
            var port = permissions ?? new AllowAll();
            var service = new FinanceFxValuationService(context, companyContext, user, port, rates, new FixedClock(),
                owner ?? new FinanceOpenItemReadService(context, companyContext, user, port));
            return new Scope(context, service, new FinanceContext(company, Actor, $"fx-{Guid.NewGuid():N}", null));
        }

        public async Task<Guid> SeedAsync(Guid company, Guid currency, int direction, string outstanding, string? rate,
            int status = FinanceOpenItemStatuses.Open, string? original = null, DateOnly? economicDate = null,
            DateTimeOffset? createdAtUtc = null, long version = 1)
        {
            await using var context = Context(company, out _);
            var admitted = createdAtUtc ?? new DateTimeOffset(2026, 9, 10, 10, 0, 0, TimeSpan.Zero);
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
                OriginalAmountText = original ?? outstanding, OutstandingAmountText = outstanding, EconomicDate = economicDate,
                ExchangeRateText = rate, FunctionalAmountText = rate is null ? null : "0",
                DueOn = new DateOnly(2026, 10, 10), Status = status, Version = version,
                CreatedBy = "synthetic", CreatedAtUtc = admitted, UpdatedBy = "synthetic", UpdatedAtUtc = admitted,
            };
            context.OpenItems.Add(row);
            await context.SaveChangesAsync();
            return row.Id;
        }

        /// <summary>A recorded receipt allocated to the item on <paramref name="economicDate"/>.</summary>
        public async Task SeedCollectionAsync(Guid openItemId, Guid currency, string amount, DateOnly economicDate)
        {
            await using var context = Context(Company, out _);
            var receiptId = Guid.NewGuid();
            var at = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
            context.ReceiptDrafts.Add(new ReceiptDraftRow
            {
                Id = receiptId, CompanyId = Company, PartyId = Party, CompanyAccountId = Account,
                TreasuryAccountId = Guid.NewGuid(), CurrencyId = currency, AmountText = amount, Stage = ReceiptStages.Recorded,
                Version = 3, ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = economicDate, CreatedBy = "synthetic",
                UpdatedBy = "synthetic", CreatedAtUtc = at, UpdatedAtUtc = at,
            });
            context.Allocations.Add(new FinanceAllocationRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, SourceId = receiptId, OpenItemId = openItemId, CurrencyId = currency,
                AmountText = amount, Reason = "SENTETIK", Status = FinanceAllocationStatuses.Active, Version = 1,
                CreatedBy = "synthetic", CreatedAtUtc = at, EconomicDate = economicDate,
            });
            await context.SaveChangesAsync();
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

    /// <summary>Today's rates per currency, and (indexer) a USD rate for a named past day.</summary>
    private sealed class Rates(params (Guid Currency, decimal Rate)[] rates) : IFinanceTryRateSourceV1
    {
        private readonly Dictionary<DateOnly, decimal> pastUsd = [];

        public List<(DateOnly Day, Guid Currency)> Asked { get; } = [];

        public Guid TryCurrencyId => Try;

        public decimal this[DateOnly day] { set => pastUsd[day] = value; }

        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId, CancellationToken cancellationToken)
        {
            Asked.Add((rateDay, currencyId));
            var found = rateDay != Today
                ? currencyId == Usd && pastUsd.TryGetValue(rateDay, out var past) ? past : (decimal?)null
                : rates.Where(rate => rate.Currency == currencyId).Select(rate => (decimal?)rate.Rate).FirstOrDefault();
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
        public Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult<FinanceOpenItemReadAuthorityV1?>(
            new FinanceOpenItemReadAuthorityV1(context.CompanyId, context.ActorId, PermissionDecision.Allowed,
                PermissionDecision.Allowed));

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
