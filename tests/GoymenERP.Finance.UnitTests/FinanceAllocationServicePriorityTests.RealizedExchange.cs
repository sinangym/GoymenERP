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
/// FX-C (FNS-D158, FNS-D160, FNS-D164, YOL-D105): a receipt allocated to a foreign receivable, or a payment allocated to
/// a foreign payable, records one immutable realized exchange difference in the same save — allocated amount at the
/// settlement day's (the receipt's / payment's business date) TCMB forex selling rate against the item's own invoice
/// rate, each figure rounded to kuruş half away from zero. No second money event; a release writes a reversing fact.
/// SENTETIK / NOT_ENV (in-memory); the SQL evidence is <c>FinancePaymentAllocationSqlServerRelationalAcceptanceTests</c>.
/// </summary>
public sealed partial class FinanceAllocationServicePriorityTests
{
    private static readonly Guid TryId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly DateOnly SettlementDay = new(2026, 12, 3);

    public static TheoryData<string, string, string, string, string, string, int> RealizedGolden => new()
    {
        // direction, allocated, invoice rate, settlement rate → base TL, settled TL, effect (Gain=1/Loss=2/Zero=0)
        { "Receivable", "400.00", "34.25", "35.1234", "13700.00", "14049.36", 1 },
        { "Payable", "400.00", "34.25", "35.1234", "13700.00", "14049.36", 2 },
        { "Receivable", "100.00", "36", "35.5", "3600.00", "3550.00", 2 },
        { "Payable", "100.00", "36", "35.5", "3600.00", "3550.00", 1 },
        { "Receivable", "1.00", "2.345", "2.355", "2.35", "2.36", 1 },
        { "Receivable", "250.50", "34.1", "34.1", "8542.05", "8542.05", 0 },
    };

    [Theory]
    [MemberData(nameof(RealizedGolden))]
    public async Task A_foreign_allocation_records_one_realized_difference_at_the_settlement_days_rate_in_the_same_save(
        string direction, string allocated, string invoiceRate, string settlementRate, string baseTry, string settledTry,
        int effect)
    {
        var payment = direction == "Payable";
        await using var fixture = await FxFixture.StartAsync(payment, "1000.00", invoiceRate,
            decimal.Parse(settlementRate, System.Globalization.CultureInfo.InvariantCulture));

        var created = await fixture.CreateAsync(allocated);

        Assert.Equal(CommandOutcome.Succeeded, created);
        var fact = Assert.Single(await fixture.Db.RealizedExchangeDifferences.AsNoTracking().ToListAsync());
        Assert.Equal((payment ? FinanceRealizedExchangeDifferenceSources.PaymentAllocation : FinanceRealizedExchangeDifferenceSources.ReceiptAllocation,
                fixture.AllocationId, FinanceRealizedExchangeDifferenceEvents.Recorded, (Guid?)null),
            (fact.SourceKind, fact.AllocationId, fact.EventKind, fact.ReversesId));
        Assert.Equal((FinanceRealizedExchangeDifferenceStates.Calculated, allocated, invoiceRate, SettlementDay),
            (fact.State, fact.AmountText, fact.InvoiceRateText, fact.SettlementDay));
        Assert.Equal((baseTry, settledTry, effect), (fact.BaseTryText, fact.SettledTryText, fact.Effect!.Value));
        Assert.Equal([(SettlementDay, fixture.Currency)], fixture.Rates.Asked);
        // The allocation is the only money-side change: no new money event is produced.
        Assert.Equal(fixture.MoneyEventsBefore, await fixture.MoneyEventCountAsync());
    }

    [Fact]
    public async Task A_release_writes_a_reversing_fact_and_the_recorded_fact_cannot_be_changed_or_deleted()
    {
        await using var fixture = await FxFixture.StartAsync(false, "1000.00", "34.25", 35m);
        Assert.Equal(CommandOutcome.Succeeded, await fixture.CreateAsync("400.00"));
        Assert.Equal(CommandOutcome.Succeeded, await fixture.ReleaseAsync());

        var facts = await fixture.Db.RealizedExchangeDifferences.AsNoTracking().OrderBy(x => x.EventKind).ToListAsync();
        Assert.Equal(2, facts.Count);
        var (recorded, reversal) = (facts[0], facts[1]);
        Assert.Equal((FinanceRealizedExchangeDifferenceEvents.Reversed, recorded.Id), (reversal.EventKind, reversal.ReversesId));
        Assert.Equal((recorded.AmountText, recorded.BaseTryText, recorded.SettledTryText, recorded.Effect, recorded.DifferenceText),
            (reversal.AmountText, reversal.BaseTryText, reversal.SettledTryText, reversal.Effect, reversal.DifferenceText));
        // 400 × 34.25 = 13700.00; 400 × 35 = 14000.00; gain 300.00.
        Assert.Equal(("13700.00", "14000.00", FinanceRealizedExchangeDifferenceEffects.Gain, "300.00"),
            (recorded.BaseTryText, recorded.SettledTryText, recorded.Effect!.Value, recorded.DifferenceText));

        fixture.Db.ChangeTracker.Clear();
        var tracked = await fixture.Db.RealizedExchangeDifferences.FirstAsync();
        tracked.DifferenceText = "1.00";
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Db.SaveChangesAsync());
        fixture.Db.ChangeTracker.Clear();
        fixture.Db.RealizedExchangeDifferences.Remove(await fixture.Db.RealizedExchangeDifferences.FirstAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_try_item_records_nothing_and_a_missing_rate_or_invoice_rate_is_recorded_as_not_calculated()
    {
        await using (var lira = await FxFixture.StartAsync(false, "1000.00", null, 35m, currency: TryId))
        {
            Assert.Equal(CommandOutcome.Succeeded, await lira.CreateAsync("400.00"));
            Assert.Empty(await lira.Db.RealizedExchangeDifferences.AsNoTracking().ToListAsync());
            Assert.Empty(lira.Rates.Asked);
        }

        await using (var noRate = await FxFixture.StartAsync(true, "1000.00", "34.25", null))
        {
            Assert.Equal(CommandOutcome.Succeeded, await noRate.CreateAsync("400.00"));
            var fact = Assert.Single(await noRate.Db.RealizedExchangeDifferences.AsNoTracking().ToListAsync());
            Assert.Equal((FinanceRealizedExchangeDifferenceStates.RateUnavailable, "34.25", (string?)null, (int?)null),
                (fact.State, fact.InvoiceRateText, fact.SettlementRateText, fact.Effect));
        }

        await using (var noBase = await FxFixture.StartAsync(false, "1000.00", null, 35m))
        {
            Assert.Equal(CommandOutcome.Succeeded, await noBase.CreateAsync("400.00"));
            var fact = Assert.Single(await noBase.Db.RealizedExchangeDifferences.AsNoTracking().ToListAsync());
            Assert.Equal((FinanceRealizedExchangeDifferenceStates.BaseUnknown, (string?)null),
                (fact.State, fact.InvoiceRateText));
            Assert.Empty(noBase.Rates.Asked);
        }
    }

    [Fact]
    public async Task A_replayed_allocation_and_a_refused_one_record_no_second_fact()
    {
        await using var fixture = await FxFixture.StartAsync(false, "1000.00", "34.25", 35m);
        Assert.Equal(CommandOutcome.Succeeded, await fixture.CreateAsync("400.00"));
        Assert.Equal(CommandOutcome.Succeeded, await fixture.CreateAsync("400.00"));
        Assert.Single(await fixture.Db.RealizedExchangeDifferences.AsNoTracking().ToListAsync());

        await using var refused = await FxFixture.StartAsync(false, "1000.00", "34.25", 35m);
        Assert.NotEqual(CommandOutcome.Succeeded, await refused.CreateAsync("2000.00"));
        Assert.Empty(await refused.Db.RealizedExchangeDifferences.AsNoTracking().ToListAsync());
    }

    [Fact]
    public void The_realized_difference_table_is_company_bound_checked_and_its_down_refuses_while_facts_exist()
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=invalid;Database=Synthetic;Integrated Security=true;TrustServerCertificate=true").Options, company);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(FinanceRealizedExchangeDifferenceRow))!;
        Assert.Equal(["CompanyId", "Id"], entity.FindPrimaryKey()!.Properties.Select(x => x.Name).ToArray());
        Assert.NotEmpty(entity.GetDeclaredQueryFilters());
        Assert.Equal(FinanceDbContext.RealizedExchangeDifferenceCheck,
            Assert.Single(entity.GetCheckConstraints(), x => x.Name == "CK_RealizedExchangeDifferences_Shape").Sql);
        var unique = entity.GetIndexes().Where(x => x.IsUnique)
            .ToDictionary(x => string.Join(",", x.Properties.Select(p => p.Name)), x => x.GetFilter());
        Assert.Equal(2, unique.Count);
        Assert.Null(unique["CompanyId,SourceKind,AllocationId,EventKind"]);
        // A fact is superseded at most once: a racing release and completion of the same pending fact cannot both commit.
        Assert.Equal("[ReversesId] IS NOT NULL", unique["CompanyId,ReversesId"]);

        var migration = new AddRealizedExchangeDifferences();
        var triggers = migration.UpOperations.OfType<SqlOperation>().Select(x => x.Sql).ToList();
        Assert.Equal(2, triggers.Count);
        Assert.Contains("THROW 52580", triggers[0]);
        Assert.Contains("THROW 52582", triggers[1]);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52581", guard);
        Assert.Contains("[finance].[RealizedExchangeDifferences]", guard);
        Assert.Contains("[finance].[RealizedExchangeCompletionCommands]", guard);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task A_pending_difference_is_completed_once_at_the_same_days_rate_when_it_arrives_and_a_release_reverses_the_completion()
    {
        // SINAN-CEVAP 2026-12-09: no rate → the allocation goes through and the fact is pending; the day's rate is
        // loaded → the completion writes one completing fact at that same day's rate; nothing is updated or deleted.
        await using var fixture = await FxFixture.StartAsync(false, "1000.00", "34.25", null);
        Assert.Equal(CommandOutcome.Succeeded, await fixture.CreateAsync("400.00"));
        var nothingYet = await fixture.CompleteAsync("fx-complete-1", SettlementDay);
        Assert.Equal((CommandOutcome.Succeeded, 0, 1), (nothingYet.Outcome, nothingYet.Completed, nothingYet.StillPending));

        fixture.Rates.Rate = 35m;
        var done = await fixture.CompleteAsync("fx-complete-2", SettlementDay);
        Assert.Equal((CommandOutcome.Succeeded, 1, 0, false), (done.Outcome, done.Completed, done.StillPending, done.IsReplay));
        var facts = await fixture.Db.RealizedExchangeDifferences.AsNoTracking().OrderBy(x => x.EventKind).ToListAsync();
        Assert.Equal(2, facts.Count);
        var (pending, completing) = (facts[0], facts[1]);
        Assert.Equal((FinanceRealizedExchangeDifferenceStates.RateUnavailable, (string?)null), (pending.State, pending.DifferenceText));
        Assert.Equal((FinanceRealizedExchangeDifferenceEvents.Completed, pending.Id, FinanceRealizedExchangeDifferenceStates.Calculated),
            (completing.EventKind, completing.ReversesId, completing.State));
        // 400 × 34.25 = 13700.00; 400 × 35 = 14000.00; gain 300.00, at the payment day (not the completion day).
        Assert.Equal(("13700.00", "14000.00", FinanceRealizedExchangeDifferenceEffects.Gain, "300.00", SettlementDay),
            (completing.BaseTryText, completing.SettledTryText, completing.Effect!.Value, completing.DifferenceText,
                completing.SettlementDay));

        var replay = await fixture.CompleteAsync("fx-complete-2", SettlementDay);
        Assert.True(replay.IsReplay);
        Assert.Equal(1, replay.Completed);
        Assert.Equal(CommandOutcome.IdempotencyConflict,
            (await fixture.CompleteAsync("fx-complete-2", SettlementDay.AddDays(-1))).Outcome);
        Assert.Equal(0, (await fixture.CompleteAsync("fx-complete-3", SettlementDay)).Completed);
        Assert.Equal(2, await fixture.Db.RealizedExchangeDifferences.CountAsync());

        Assert.Equal(CommandOutcome.Succeeded, await fixture.ReleaseAsync());
        var reversal = await fixture.Db.RealizedExchangeDifferences.AsNoTracking()
            .SingleAsync(x => x.EventKind == FinanceRealizedExchangeDifferenceEvents.Reversed);
        Assert.Equal((completing.Id, "300.00"), (reversal.ReversesId, reversal.DifferenceText));
    }

    [Fact]
    public async Task A_released_pending_difference_is_not_completed_and_a_future_day_or_an_unauthorized_actor_is_refused()
    {
        await using var fixture = await FxFixture.StartAsync(true, "1000.00", "34.25", null);
        Assert.Equal(CommandOutcome.Succeeded, await fixture.CreateAsync("400.00"));
        Assert.Equal(CommandOutcome.Succeeded, await fixture.ReleaseAsync());
        fixture.Rates.Rate = 35m;
        Assert.Equal((CommandOutcome.Succeeded, 0, 0),
            ((await fixture.CompleteAsync("fx-released", SettlementDay)) is var r ? (r.Outcome, r.Completed, r.StillPending) : default));
        Assert.Equal(CommandOutcome.ValidationFailed,
            (await fixture.CompleteAsync("fx-future", DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2))).Outcome);
        Assert.Equal(CommandOutcome.Denied, (await fixture.CompleteAsync("fx-denied", SettlementDay, deny: true)).Outcome);
    }

    [Fact]
    public async Task A_completion_touches_only_its_own_days_pending_facts_and_never_a_fact_without_an_invoice_rate()
    {
        await using var pending = await FxFixture.StartAsync(true, "1000.00", "34.25", null);
        Assert.Equal(CommandOutcome.Succeeded, await pending.CreateAsync("400.00"));
        pending.Rates.Rate = 35m;
        var otherDay = await pending.CompleteAsync("fx-other-day", SettlementDay.AddDays(-1));
        Assert.Equal((CommandOutcome.Succeeded, 0, 0), (otherDay.Outcome, otherDay.Completed, otherDay.StillPending));
        Assert.Single(await pending.Db.RealizedExchangeDifferences.AsNoTracking().ToListAsync());

        await using var baseUnknown = await FxFixture.StartAsync(false, "1000.00", null, 35m);
        Assert.Equal(CommandOutcome.Succeeded, await baseUnknown.CreateAsync("400.00"));
        var notCalculable = await baseUnknown.CompleteAsync("fx-base-unknown", SettlementDay);
        Assert.Equal((CommandOutcome.Succeeded, 0, 0), (notCalculable.Outcome, notCalculable.Completed, notCalculable.StillPending));
        Assert.Equal(FinanceRealizedExchangeDifferenceStates.BaseUnknown,
            (await baseUnknown.Db.RealizedExchangeDifferences.AsNoTracking().SingleAsync()).State);
    }

    [Fact]
    public async Task A_pending_difference_whose_allocation_was_released_elsewhere_is_not_completed()
    {
        // An invoice cancellation (SAT-D96) releases the allocation in its own save; the completion asks the allocation's
        // status and leaves the fact to that release's reversal.
        await using var fixture = await FxFixture.StartAsync(false, "1000.00", "34.25", null);
        Assert.Equal(CommandOutcome.Succeeded, await fixture.CreateAsync("400.00"));
        var allocation = await fixture.Db.Allocations.SingleAsync(x => x.Id == fixture.AllocationId);
        allocation.Status = FinanceAllocationStatuses.Released;
        allocation.Version = checked(allocation.Version + 1);
        allocation.ReleasedBy = allocation.CreatedBy;
        allocation.ReleasedAtUtc = DateTimeOffset.UtcNow;
        allocation.ReleaseReason = "SENTETIK fatura iptali";
        allocation.ReleaseCancellationId = Guid.NewGuid();
        await fixture.Db.SaveChangesAsync(); fixture.Db.ChangeTracker.Clear();

        fixture.Rates.Rate = 35m;
        var result = await fixture.CompleteAsync("fx-released-elsewhere", SettlementDay);
        Assert.Equal((CommandOutcome.Succeeded, 0, 0), (result.Outcome, result.Completed, result.StillPending));
        Assert.Single(await fixture.Db.RealizedExchangeDifferences.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task A_rate_days_open_amount_is_exactly_the_settlements_still_waiting_for_that_days_rate()
    {
        await using var fixture = await FxFixture.StartAsync(true, "1000.00", "34.25", null);
        Assert.Empty((await fixture.OpenAmountsAsync(SettlementDay))!);
        Assert.Equal(CommandOutcome.Succeeded, await fixture.CreateAsync("400.00"));
        var open = Assert.Single((await fixture.OpenAmountsAsync(SettlementDay))!);
        Assert.Equal((fixture.Currency, 400m), (open.CurrencyId, open.Amount));
        Assert.Empty((await fixture.OpenAmountsAsync(SettlementDay.AddDays(1)))!);
        Assert.Null(await fixture.OpenAmountsAsync(SettlementDay, Guid.NewGuid()));

        // Once the rate is stored on the difference, the day's rate no longer changes it.
        fixture.Rates.Rate = 35m;
        Assert.Equal(1, (await fixture.CompleteAsync("fx-open-amount", SettlementDay)).Completed);
        Assert.Empty((await fixture.OpenAmountsAsync(SettlementDay))!);
    }

    private sealed class FxRates(decimal? rate) : IFinanceTryRateSourceV1
    {
        public List<(DateOnly Day, Guid Currency)> Asked { get; } = [];
        public Guid TryCurrencyId => TryId;
        public decimal? Rate { get; set; } = rate;

        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId, CancellationToken cancellationToken)
        {
            Asked.Add((rateDay, currencyId));
            return Task.FromResult(Rate is { } value
                ? new FinanceTryRateAnswerV1(FinanceTryRateOutcomeV1.Resolved, value)
                : FinanceTryRateAnswerV1.None);
        }
    }

    private sealed class DenyWrite : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? id,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Denied);
    }

    /// <summary>One recorded receipt (or payment) of 1000 dated <see cref="SettlementDay"/> and one open item.</summary>
    private sealed class FxFixture : IAsyncDisposable
    {
        private readonly FinanceContext context;
        private readonly CompanyContext company;
        private readonly SyntheticUser actor;
        private readonly Guid sourceId = Guid.NewGuid();
        private readonly Guid itemId = Guid.NewGuid();
        private readonly bool payment;

        private FxFixture(bool payment, Guid companyId, FinanceDbContext db, FxRates rates, Guid currency)
        {
            this.payment = payment;
            company = new CompanyContext(); company.Set(companyId);
            actor = new SyntheticUser(companyId);
            context = new FinanceContext(companyId, actor.UserId, "SENTETIK-fx-realized", null);
            Db = db; Rates = rates; Currency = currency;
        }

        public FinanceDbContext Db { get; }
        public FxRates Rates { get; }
        public Guid Currency { get; }
        public Guid AllocationId { get; } = Guid.NewGuid();
        public int MoneyEventsBefore { get; private set; }

        public static async Task<FxFixture> StartAsync(bool payment, string itemAmount, string? invoiceRate, decimal? rate,
            Guid? currency = null)
        {
            var companyId = Guid.NewGuid(); var scope = new CompanyContext(); scope.Set(companyId);
            var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, scope);
            var fixture = new FxFixture(payment, companyId, db, new FxRates(rate),
                currency ?? Guid.Parse("23232323-2323-4232-8232-232323232323"));
            await fixture.SeedAsync(itemAmount, invoiceRate);
            return fixture;
        }

        private async Task SeedAsync(string itemAmount, string? invoiceRate)
        {
            var party = Guid.NewGuid(); var account = Guid.NewGuid(); var companyId = context.CompanyId;
            Db.OpenItems.Add(new FinanceOpenItemRow
            {
                Id = itemId, CompanyId = companyId, PartyId = party, CompanyAccountId = account, CurrencyId = Currency,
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
                    CompanyAccountId = account, TreasuryAccountId = Guid.NewGuid(), CurrencyId = Currency, AmountText = "1000.00",
                    Status = ManualBankPaymentStatuses.Recorded, Version = 3, ProfileId = "SENTETIK", ProfileVersion = "1",
                    OccurredOn = SettlementDay, PreparedBy = actor.UserId, PreparedAtUtc = DateTimeOffset.UnixEpoch,
                    RecordedBy = actor.UserId, RecordedAtUtc = DateTimeOffset.UnixEpoch });
                Db.OutgoingMoneyEvents.Add(new OutgoingMoneyEventRow { Id = Guid.NewGuid(), CompanyId = companyId,
                    PaymentId = sourceId, PartyId = party, CompanyAccountId = account, CurrencyId = Currency,
                    AmountText = "1000.00", ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = SettlementDay,
                    RecordedAtUtc = DateTimeOffset.UnixEpoch, RecordedBy = actor.UserId, CorrelationId = context.CorrelationId });
            }
            else
            {
                Db.ReceiptDrafts.Add(new ReceiptDraftRow { Id = sourceId, CompanyId = companyId, PartyId = party,
                    CompanyAccountId = account, TreasuryAccountId = Guid.NewGuid(), CurrencyId = Currency, AmountText = "1000.00",
                    Stage = ReceiptStages.Recorded, Version = 3, ProfileId = "SENTETIK", ProfileVersion = "1",
                    OccurredOn = SettlementDay, CreatedBy = actor.UserId, UpdatedBy = actor.UserId,
                    CreatedAtUtc = DateTimeOffset.UnixEpoch, UpdatedAtUtc = DateTimeOffset.UnixEpoch });
            }

            await Db.SaveChangesAsync(); Db.ChangeTracker.Clear();
            MoneyEventsBefore = await MoneyEventCountAsync();
        }

        public async Task<int> MoneyEventCountAsync() =>
            await Db.MoneyEvents.AsNoTracking().CountAsync() + await Db.OutgoingMoneyEvents.AsNoTracking().CountAsync();

        public async Task<CommandOutcome> CreateAsync(string amount)
        {
            var envelope = new FinanceAuditEnvelope("SENTETIK", [], "test", null, null);
            if (payment)
            {
                var service = new FinancePaymentAllocationService(Db, company, actor, new AllowAll(), new Collector(), envelope,
                    TimeProvider.System, Rates);
                return (await service.CreateAsync(context, new("fx-create"),
                    new(AllocationId, sourceId, "3", itemId, "1", amount, "SENTETIK"), default)).Outcome;
            }

            var receipts = new FinanceAllocationService(Db, company, actor, new AllowAll(), new Collector(), envelope,
                TimeProvider.System, Rates);
            return (await receipts.CreateAsync(context, new("fx-create"),
                new(AllocationId, sourceId, "3", itemId, "1", amount, "SENTETIK"), default)).Outcome;
        }

        public async Task<CommandOutcome> ReleaseAsync()
        {
            var envelope = new FinanceAuditEnvelope("SENTETIK", [], "test", null, null);
            var request = new ReleaseFinanceAllocationRequest(AllocationId, "1", "2", "SENTETIK release", null);
            if (payment)
            {
                var service = new FinancePaymentAllocationService(Db, company, actor, new AllowAll(), new Collector(), envelope,
                    TimeProvider.System, Rates);
                return (await service.ReleaseAsync(context, new("fx-release"), request, default)).Outcome;
            }

            var receipts = new FinanceAllocationService(Db, company, actor, new AllowAll(), new Collector(), envelope,
                TimeProvider.System, Rates);
            return (await receipts.ReleaseAsync(context, new("fx-release"), request, default)).Outcome;
        }

        public async Task<RealizedExchangeCompletionResultV1> CompleteAsync(string key, DateOnly day, bool deny = false)
        {
            var envelope = new FinanceAuditEnvelope("SENTETIK", [], "test", null, null);
            var service = new FinanceRealizedExchangeCompletionService(Db, company, actor,
                deny ? new DenyWrite() : new AllowAll(), new Collector(), envelope, TimeProvider.System, Rates);
            var result = await service.CompleteAsync(context, new(key), new(day), default);
            Db.ChangeTracker.Clear();
            return result;
        }

        public Task<IReadOnlyList<GoymenERP.Modules.Settings.Application.Contracts.V1.ExchangeRateOpenAmountV1>?> OpenAmountsAsync(DateOnly day, Guid? companyId = null) =>
            new FinanceRateDayOpenAmountSource(Db, company).ReadAsync(companyId ?? context.CompanyId, day, default);

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
}
