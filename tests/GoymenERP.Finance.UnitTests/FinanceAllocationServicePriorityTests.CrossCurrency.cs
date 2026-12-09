using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FX-D (FNS-D159, FNS-D160, FNS-D164): a TRY receipt settles a USD receivable and a USD payment a TRY payable without an
/// exchange record first. The caller names the foreign amount; the TRY side is that amount at the source day's TCMB
/// forex selling rate, rounded to kuruş half away from zero. The realized difference of a foreign item is its own row.
/// SENTETIK / NOT_ENV (in-memory); the SQL evidence is <c>FinancePaymentAllocationSqlServerRelationalAcceptanceTests</c>.
/// </summary>
public sealed partial class FinanceAllocationServicePriorityTests
{
    private static readonly Guid UsdId = Guid.Parse("24242424-2424-4242-8242-242424242424");
    private static readonly Guid EurId = Guid.Parse("25252525-2525-4252-8252-252525252525");

    public static TheoryData<string, string, string> CrossRoundingGolden => new()
    {
        // foreign amount, rate, TRY side: each TRY figure is rounded to kuruş half away from zero (FNS-D164).
        { "400.00", "35", "14000" },
        { "0.10", "34.25", "3.43" },   // 3.425 → 3.43 (banker's rounding would give 3.42)
        { "1.00", "34.5675", "34.57" },
        { "12.34", "35.1234", "433.42" }, // 433.422756 → 433.42
    };

    [Theory]
    [MemberData(nameof(CrossRoundingGolden))]
    public async Task A_try_receipt_settles_a_usd_receivable_at_the_receipt_days_rate_and_its_difference_is_its_own_row(
        string usd, string rate, string tryAmount)
    {
        await using var fixture = await CrossFixture.StartAsync(false, TryId, "100000.00", UsdId, "1000.00", "34.25",
            decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(CommandOutcome.Succeeded, await fixture.CreateAsync(usd, UsdId));

        var allocation = await fixture.Db.Allocations.AsNoTracking().SingleAsync();
        Assert.Equal((TryId, tryAmount, (Guid?)UsdId, usd, rate, (DateOnly?)SettlementDay),
            (allocation.CurrencyId, allocation.AmountText, allocation.ItemCurrencyId, allocation.ItemAmountText,
                allocation.ExchangeRateText, allocation.RateDay));
        var state = await fixture.Db.SourceAllocationStates.AsNoTracking().SingleAsync();
        Assert.True(FinanceExactDecimalText.Equal(state.UnallocatedAmountText,
            (100000m - decimal.Parse(tryAmount, System.Globalization.CultureInfo.InvariantCulture))
                .ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var item = await fixture.Db.OpenItems.AsNoTracking().SingleAsync();
        Assert.True(FinanceExactDecimalText.Equal(item.OutstandingAmountText,
            (1000m - decimal.Parse(usd, System.Globalization.CultureInfo.InvariantCulture))
                .ToString(System.Globalization.CultureInfo.InvariantCulture)));
        // The realized difference is measured on the USD side at the same rate: settled TRY equals the TRY consumed.
        var fact = Assert.Single(await fixture.Db.RealizedExchangeDifferences.AsNoTracking().ToListAsync());
        Assert.Equal((usd, rate), (fact.AmountText, fact.SettlementRateText));
        Assert.True(FinanceExactDecimalText.Equal(fact.SettledTryText!, tryAmount));
        Assert.Equal(fixture.MoneyEventsBefore, await fixture.MoneyEventCountAsync());
    }

    [Fact]
    public async Task A_usd_payment_settles_a_try_payable_and_a_release_restores_each_side_in_its_own_currency()
    {
        await using var fixture = await CrossFixture.StartAsync(true, UsdId, "1000.00", TryId, "50000.00", null, 35.125m);

        Assert.Equal(CommandOutcome.Succeeded, await fixture.CreateAsync("100.00", UsdId));
        var allocation = await fixture.Db.PaymentAllocations.AsNoTracking().SingleAsync();
        // 100.00 USD × 35.125 = 3512.50 TRY of the payable; the payment spends 100.00 USD.
        Assert.Equal((UsdId, "100.00", (Guid?)TryId, "3512.5"),
            (allocation.CurrencyId, allocation.AmountText, allocation.ItemCurrencyId, allocation.ItemAmountText));
        Assert.True(FinanceExactDecimalText.Equal("46487.50",
            (await fixture.Db.OpenItems.AsNoTracking().SingleAsync()).OutstandingAmountText));
        Assert.True(FinanceExactDecimalText.Equal("900.00",
            (await fixture.Db.PaymentAllocationStates.AsNoTracking().SingleAsync()).UnallocatedAmountText));
        // A TRY item has no exchange difference.
        Assert.Empty(await fixture.Db.RealizedExchangeDifferences.AsNoTracking().ToListAsync());

        Assert.Equal(CommandOutcome.Succeeded, await fixture.ReleaseAsync());
        Assert.True(FinanceExactDecimalText.Equal("50000.00",
            (await fixture.Db.OpenItems.AsNoTracking().SingleAsync()).OutstandingAmountText));
        Assert.True(FinanceExactDecimalText.Equal("1000.00",
            (await fixture.Db.PaymentAllocationStates.AsNoTracking().SingleAsync()).UnallocatedAmountText));
        Assert.Equal((UsdId, "100.00", (Guid?)TryId, "3512.5"),
            await fixture.Db.PaymentAllocations.AsNoTracking()
                .Select(x => new ValueTuple<Guid, string, Guid?, string?>(x.CurrencyId, x.AmountText, x.ItemCurrencyId,
                    x.ItemAmountText)).SingleAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_foreign_source_closes_a_try_item_within_one_foreign_hundredth_and_records_the_rounding_difference(bool payment)
    {
        // SINAN-CEVAP Issue #1189 golden: 100.00 TRY left, 2.89 USD at 34.5675 = 99.90 TRY; 0.10 is below
        // 0.01 USD × 34.5675 = 0.345675 TRY, so the item closes and 0.10 is a rounding difference.
        await using var fixture = await CrossFixture.StartAsync(payment, UsdId, "1000.00", TryId, "100.00", null, 34.5675m);

        Assert.Equal(CommandOutcome.Succeeded, await fixture.CreateAsync("2.89", UsdId));

        var item = await fixture.Db.OpenItems.AsNoTracking().SingleAsync();
        Assert.Equal((FinanceOpenItemStatuses.Closed, true),
            (item.Status, FinanceExactDecimalText.Equal(item.OutstandingAmountText, "0")));
        var (sourceAmount, itemAmount) = payment
            ? await fixture.Db.PaymentAllocations.AsNoTracking().Select(x => new ValueTuple<string, string?>(x.AmountText, x.ItemAmountText)).SingleAsync()
            : await fixture.Db.Allocations.AsNoTracking().Select(x => new ValueTuple<string, string?>(x.AmountText, x.ItemAmountText)).SingleAsync();
        Assert.Equal(("2.89", "100.00"), (sourceAmount, itemAmount));
        var fact = Assert.Single(await fixture.Db.RealizedExchangeDifferences.AsNoTracking().ToListAsync());
        // A payable paid with less TRY than it was is a gain; a receivable collected with less is a loss.
        Assert.Equal((FinanceRealizedExchangeDifferenceStates.Rounding, (string?)null, "34.5675", "100.00", "99.90", "0.10",
                payment ? FinanceRealizedExchangeDifferenceEffects.Gain : FinanceRealizedExchangeDifferenceEffects.Loss),
            (fact.State, fact.InvoiceRateText, fact.SettlementRateText, fact.BaseTryText, fact.SettledTryText,
                fact.DifferenceText, fact.Effect!.Value));
        Assert.Equal(fixture.MoneyEventsBefore, await fixture.MoneyEventCountAsync());

        // A release restores the whole remainder and reverses the rounding difference.
        Assert.Equal(CommandOutcome.Succeeded, await fixture.ReleaseAsync());
        Assert.True(FinanceExactDecimalText.Equal("100.00",
            (await fixture.Db.OpenItems.AsNoTracking().SingleAsync()).OutstandingAmountText));
        var reversal = await fixture.Db.RealizedExchangeDifferences.AsNoTracking()
            .SingleAsync(x => x.EventKind == FinanceRealizedExchangeDifferenceEvents.Reversed);
        Assert.Equal((fact.Id, FinanceRealizedExchangeDifferenceStates.Rounding, "0.10"),
            (reversal.ReversesId!.Value, reversal.State, reversal.DifferenceText));
    }

    [Fact]
    public async Task A_remainder_of_a_foreign_hundredth_or_more_stays_open_and_an_amount_above_the_remainder_is_refused()
    {
        await using (var open = await CrossFixture.StartAsync(true, UsdId, "1000.00", TryId, "100.00", null, 34.5675m))
        {
            // 2.88 USD = 99.55 TRY; 0.45 is above 0.345675, so the item stays open and no difference is recorded.
            Assert.Equal(CommandOutcome.Succeeded, await open.CreateAsync("2.88", UsdId));
            Assert.True(FinanceExactDecimalText.Equal("0.45",
                (await open.Db.OpenItems.AsNoTracking().SingleAsync()).OutstandingAmountText));
            Assert.Empty(await open.Db.RealizedExchangeDifferences.AsNoTracking().ToListAsync());
        }

        await using (var over = await CrossFixture.StartAsync(true, UsdId, "1000.00", TryId, "100.00", null, 34.5675m))
        {
            // 2.90 USD = 100.25 TRY is more than the remainder.
            Assert.Equal("finance_allocation_exceeds_open_item", await over.CreateIssueAsync("2.90", UsdId));
        }
    }

    [Theory]
    [InlineData("2.89", "34.5675", "100.00", "99.90", "100.00", "0.10")]
    [InlineData("2.88", "34.5675", "100.00", "99.55", "99.55", "0")]
    [InlineData("1.00", "35", "35.34", "35.00", "35.34", "0.34")]
    [InlineData("1.00", "35", "35.35", "35.00", "35.00", "0")]
    public void The_closing_calculator_follows_the_rate_with_no_fixed_tolerance(string usd, string rate, string outstanding,
        string tryAmount, string closed, string rounding)
    {
        static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        var figures = CrossCurrencySettlementCalculatorV1.SettleTryItem(D(usd), D(rate), D(outstanding))!;
        Assert.Equal((D(tryAmount), D(closed), D(rounding)),
            (figures.TryAmount, figures.ClosedTryAmount, figures.RoundingDifference));
    }

    [Fact]
    public async Task A_cross_currency_allocation_without_a_rate_or_with_the_wrong_amount_currency_or_two_foreign_currencies_is_refused()
    {
        await using (var noRate = await CrossFixture.StartAsync(false, TryId, "100000.00", UsdId, "1000.00", "34.25", null))
        {
            Assert.Equal(FinanceCrossCurrencyAllocation.RateUnavailableCode, (await noRate.CreateIssueAsync("400.00", UsdId)));
            Assert.Empty(await noRate.Db.Allocations.AsNoTracking().ToListAsync());
        }

        await using (var stale = await CrossFixture.StartAsync(false, TryId, "100000.00", UsdId, "1000.00", "34.25", null))
        {
            // A stale version keeps its own code; the rate is not even read (k3-command-skeleton order).
            Assert.Equal("version_conflict", await stale.CreateIssueAsync("400.00", UsdId, itemVersion: "2",
                expected: CommandOutcome.VersionConflict));
            Assert.Empty(stale.Rates.Asked);
        }

        await using (var tryNamed = await CrossFixture.StartAsync(false, TryId, "100000.00", UsdId, "1000.00", "34.25", 35m))
        {
            // The foreign side is named; the TRY side is never the entered amount.
            Assert.Equal(FinanceCrossCurrencyAllocation.AmountCurrencyCode, await tryNamed.CreateIssueAsync("14000.00", TryId));
            Assert.Equal(FinanceCrossCurrencyAllocation.AmountCurrencyCode, await tryNamed.CreateIssueAsync("400.00", null));
        }

        await using (var twoForeign = await CrossFixture.StartAsync(false, EurId, "1000.00", UsdId, "1000.00", "34.25", 35m))
        {
            Assert.Equal(FinanceCrossCurrencyAllocation.UnsupportedCode, await twoForeign.CreateIssueAsync("400.00", UsdId));
        }

        await using (var same = await CrossFixture.StartAsync(false, UsdId, "1000.00", UsdId, "1000.00", "34.25", 35m))
        {
            Assert.Equal(FinanceCrossCurrencyAllocation.AmountCurrencyCode, await same.CreateIssueAsync("400.00", TryId));
            Assert.Equal(CommandOutcome.Succeeded, await same.CreateAsync("400.00", UsdId));
            var row = await same.Db.Allocations.AsNoTracking().SingleAsync();
            Assert.Equal(((Guid?)null, (string?)null, (string?)null, (DateOnly?)null),
                (row.ItemCurrencyId, row.ItemAmountText, row.ExchangeRateText, row.RateDay));
        }
    }

    [Fact]
    public async Task A_try_side_that_needs_more_decimals_than_its_stored_balance_or_more_than_the_open_amount_is_refused()
    {
        // The receipt is stored without decimals; 0.10 USD × 34.25 = 3.43 TRY would grow its scale (FNS-D16).
        await using (var scale = await CrossFixture.StartAsync(false, TryId, "100000", UsdId, "1000.00", "34.25", 34.25m))
        {
            Assert.Equal("finance_allocation_amount_invalid", await scale.CreateIssueAsync("0.10", UsdId));
        }

        await using (var short_ = await CrossFixture.StartAsync(false, TryId, "10000.00", UsdId, "1000.00", "34.25", 35m))
        {
            // 400 USD needs 14000.00 TRY; the receipt has 10000.00.
            Assert.Equal("finance_allocation_exceeds_source", await short_.CreateIssueAsync("400.00", UsdId));
        }
    }

    [Fact]
    public void The_cross_currency_columns_are_set_together_and_their_down_refuses_while_such_an_allocation_exists()
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=invalid;Database=Synthetic;Integrated Security=true;TrustServerCertificate=true").Options, company);
        var model = db.GetService<IDesignTimeModel>().Model;
        foreach (var (type, name) in new[] { (typeof(FinanceAllocationRow), "CK_Allocations_CrossCurrency"),
                     (typeof(FinancePaymentAllocationRow), "CK_PaymentAllocations_CrossCurrency") })
        {
            Assert.Equal(FinanceDbContext.AllocationCrossCurrencyCheck,
                Assert.Single(model.FindEntityType(type)!.GetCheckConstraints(), x => x.Name == name).Sql);
        }

        var migration = new AddCrossCurrencyAllocations();
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52583", guard);
        Assert.Contains("[State] = 4", guard);
        Assert.Contains("[finance].[Allocations]", guard);
        Assert.Contains("[finance].[PaymentAllocations]", guard);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    /// <summary>One recorded receipt (or payment) dated <see cref="SettlementDay"/> and one open item, each in its currency.</summary>
    private sealed class CrossFixture : IAsyncDisposable
    {
        private readonly FinanceContext context;
        private readonly CompanyContext company;
        private readonly SyntheticUser actor;
        private readonly Guid sourceId = Guid.NewGuid();
        private readonly Guid itemId = Guid.NewGuid();
        private readonly bool payment;

        private CrossFixture(bool payment, Guid companyId, FinanceDbContext db, FxRates rates)
        {
            this.payment = payment;
            company = new CompanyContext(); company.Set(companyId);
            actor = new SyntheticUser(companyId);
            context = new FinanceContext(companyId, actor.UserId, "SENTETIK-fx-cross", null);
            Db = db; Rates = rates;
        }

        public FinanceDbContext Db { get; }
        public FxRates Rates { get; }
        public Guid AllocationId { get; } = Guid.NewGuid();
        public int MoneyEventsBefore { get; private set; }

        public static async Task<CrossFixture> StartAsync(bool payment, Guid sourceCurrency, string sourceAmount,
            Guid itemCurrency, string itemAmount, string? invoiceRate, decimal? rate)
        {
            var companyId = Guid.NewGuid(); var scope = new CompanyContext(); scope.Set(companyId);
            var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, scope);
            var fixture = new CrossFixture(payment, companyId, db, new FxRates(rate));
            await fixture.SeedAsync(sourceCurrency, sourceAmount, itemCurrency, itemAmount, invoiceRate);
            return fixture;
        }

        private async Task SeedAsync(Guid sourceCurrency, string sourceAmount, Guid itemCurrency, string itemAmount,
            string? invoiceRate)
        {
            var party = Guid.NewGuid(); var account = Guid.NewGuid(); var companyId = context.CompanyId;
            Db.OpenItems.Add(new FinanceOpenItemRow
            {
                Id = itemId, CompanyId = companyId, PartyId = party, CompanyAccountId = account, CurrencyId = itemCurrency,
                SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1", SourceBatchId = Guid.NewGuid(),
                SourceBatchVersion = "1", SourceBatchChecksum = new string('a', 64),
                SourceKind = payment ? FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment
                    : FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
                Direction = payment ? FinanceOpenItemDirectionCodes.Payable : FinanceOpenItemDirectionCodes.Receivable,
                OriginalAmountText = itemAmount, OutstandingAmountText = itemAmount, Status = FinanceOpenItemStatuses.Open,
                Version = 1, ExchangeRateText = invoiceRate, FunctionalAmountText = invoiceRate is null ? null : "0",
                EconomicDate = new(2026, 11, 1), CreatedBy = actor.UserId, UpdatedBy = actor.UserId,
                CreatedAtUtc = DateTimeOffset.UnixEpoch, UpdatedAtUtc = DateTimeOffset.UnixEpoch,
            });
            if (payment)
            {
                Db.ManualBankPayments.Add(new ManualBankPaymentRow { Id = sourceId, CompanyId = companyId, PartyId = party,
                    CompanyAccountId = account, TreasuryAccountId = Guid.NewGuid(), CurrencyId = sourceCurrency,
                    AmountText = sourceAmount, Status = ManualBankPaymentStatuses.Recorded, Version = 3, ProfileId = "SENTETIK",
                    ProfileVersion = "1", OccurredOn = SettlementDay, PreparedBy = actor.UserId,
                    PreparedAtUtc = DateTimeOffset.UnixEpoch, RecordedBy = actor.UserId, RecordedAtUtc = DateTimeOffset.UnixEpoch });
                Db.OutgoingMoneyEvents.Add(new OutgoingMoneyEventRow { Id = Guid.NewGuid(), CompanyId = companyId,
                    PaymentId = sourceId, PartyId = party, CompanyAccountId = account, CurrencyId = sourceCurrency,
                    AmountText = sourceAmount, ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = SettlementDay,
                    RecordedAtUtc = DateTimeOffset.UnixEpoch, RecordedBy = actor.UserId, CorrelationId = context.CorrelationId });
            }
            else
            {
                Db.ReceiptDrafts.Add(new ReceiptDraftRow { Id = sourceId, CompanyId = companyId, PartyId = party,
                    CompanyAccountId = account, TreasuryAccountId = Guid.NewGuid(), CurrencyId = sourceCurrency,
                    AmountText = sourceAmount, Stage = ReceiptStages.Recorded, Version = 3, ProfileId = "SENTETIK",
                    ProfileVersion = "1", OccurredOn = SettlementDay, CreatedBy = actor.UserId, UpdatedBy = actor.UserId,
                    CreatedAtUtc = DateTimeOffset.UnixEpoch, UpdatedAtUtc = DateTimeOffset.UnixEpoch });
            }

            await Db.SaveChangesAsync(); Db.ChangeTracker.Clear();
            MoneyEventsBefore = await MoneyEventCountAsync();
        }

        public async Task<int> MoneyEventCountAsync() =>
            await Db.MoneyEvents.AsNoTracking().CountAsync() + await Db.OutgoingMoneyEvents.AsNoTracking().CountAsync();

        public async Task<CommandOutcome> CreateAsync(string amount, Guid? amountCurrency) =>
            (await CreateResultAsync(amount, amountCurrency)).Outcome;

        public async Task<string?> CreateIssueAsync(string amount, Guid? amountCurrency, string itemVersion = "1",
            CommandOutcome expected = CommandOutcome.ValidationFailed)
        {
            var (outcome, issues) = await CreateResultAsync(amount, amountCurrency, itemVersion);
            Assert.Equal(expected, outcome);
            return Assert.Single(issues).Code;
        }

        private async Task<(CommandOutcome Outcome, IReadOnlyList<ValidationIssue> Issues)> CreateResultAsync(string amount,
            Guid? amountCurrency, string itemVersion = "1")
        {
            var envelope = new FinanceAuditEnvelope("SENTETIK", [], "test", null, null);
            var key = new CommandMetadata($"fx-cross-{Guid.NewGuid():N}");
            if (payment)
            {
                var service = new FinancePaymentAllocationService(Db, company, actor, new AllowAll(), new Collector(), envelope,
                    TimeProvider.System, Rates);
                var result = await service.CreateAsync(context, key, new(AllocationId, sourceId, "3", itemId, itemVersion, amount,
                    "SENTETIK", AmountCurrencyId: amountCurrency), default);
                Db.ChangeTracker.Clear();
                return (result.Outcome, result.Issues);
            }

            var receipts = new FinanceAllocationService(Db, company, actor, new AllowAll(), new Collector(), envelope,
                TimeProvider.System, Rates);
            var created = await receipts.CreateAsync(context, key, new(AllocationId, sourceId, "3", itemId, itemVersion, amount,
                "SENTETIK", AmountCurrencyId: amountCurrency), default);
            Db.ChangeTracker.Clear();
            return (created.Outcome, created.Issues);
        }

        public async Task<CommandOutcome> ReleaseAsync()
        {
            var envelope = new FinanceAuditEnvelope("SENTETIK", [], "test", null, null);
            var request = new ReleaseFinanceAllocationRequest(AllocationId, "1", "2", "SENTETIK release", null);
            if (payment)
            {
                var service = new FinancePaymentAllocationService(Db, company, actor, new AllowAll(), new Collector(), envelope,
                    TimeProvider.System, Rates);
                return (await service.ReleaseAsync(context, new("fx-cross-release"), request, default)).Outcome;
            }

            var receipts = new FinanceAllocationService(Db, company, actor, new AllowAll(), new Collector(), envelope,
                TimeProvider.System, Rates);
            return (await receipts.ReleaseAsync(context, new("fx-cross-release"), request, default)).Outcome;
        }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
}
