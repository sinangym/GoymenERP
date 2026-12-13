using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FX-E (FNS-D162): the realized exchange difference report reads the stored facts of a settlement-day range — per
/// allocation the completing fact over the recorded one, a reversed allocation left out, pending and base-unknown lines
/// apart, and the measured lines summed per party account as invoice candidates. SENTETIK / NOT_ENV (in-memory).
/// </summary>
public sealed partial class FinanceAllocationServicePriorityTests
{
    private static readonly DateOnly ReportDay = new(2026, 12, 3);

    [Fact]
    public async Task The_report_shows_each_allocations_standing_measurement_apart_from_pending_ones_and_sums_candidates_per_party()
    {
        var company = Guid.NewGuid();
        var (db, service, context) = ReportFixture(company);
        var partyA = Guid.NewGuid(); var partyB = Guid.NewGuid(); var account = Guid.NewGuid();
        var gain = Guid.NewGuid(); var loss = Guid.NewGuid(); var pending = Guid.NewGuid(); var completed = Guid.NewGuid();
        var released = Guid.NewGuid(); var rounding = Guid.NewGuid(); var noBase = Guid.NewGuid(); var outside = Guid.NewGuid();
        db.RealizedExchangeDifferences.AddRange(
            Fact(company, gain, partyA, account, FinanceRealizedExchangeDifferenceStates.Calculated, "300.00",
                FinanceRealizedExchangeDifferenceEffects.Gain),
            Fact(company, loss, partyA, account, FinanceRealizedExchangeDifferenceStates.Calculated, "100.00",
                FinanceRealizedExchangeDifferenceEffects.Loss,
                sourceKind: FinanceRealizedExchangeDifferenceSources.PaymentAllocation),
            Fact(company, pending, partyB, account, FinanceRealizedExchangeDifferenceStates.RateUnavailable, null, null),
            Fact(company, noBase, partyB, account, FinanceRealizedExchangeDifferenceStates.BaseUnknown, null, null),
            Fact(company, rounding, partyB, account, FinanceRealizedExchangeDifferenceStates.Rounding, "0.10",
                FinanceRealizedExchangeDifferenceEffects.Loss),
            Fact(company, released, partyB, account, FinanceRealizedExchangeDifferenceStates.Calculated, "50.00",
                FinanceRealizedExchangeDifferenceEffects.Gain),
            Fact(company, released, partyB, account, FinanceRealizedExchangeDifferenceStates.Calculated, "50.00",
                FinanceRealizedExchangeDifferenceEffects.Gain, FinanceRealizedExchangeDifferenceEvents.Reversed, economicDate: ReportDay.AddDays(1)),
            Fact(company, completed, partyB, account, FinanceRealizedExchangeDifferenceStates.RateUnavailable, null, null),
            Fact(company, completed, partyB, account, FinanceRealizedExchangeDifferenceStates.Calculated, "25.00",
                FinanceRealizedExchangeDifferenceEffects.Gain, FinanceRealizedExchangeDifferenceEvents.Completed),
            Fact(company, outside, partyB, account, FinanceRealizedExchangeDifferenceStates.Calculated, "999.00",
                FinanceRealizedExchangeDifferenceEffects.Gain, day: ReportDay.AddDays(40)));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();

        var result = await service.ReadAuthorizedAsync(context, ReportDay.AddDays(-1), ReportDay.AddDays(1), default);

        Assert.Equal(RealizedExchangeDifferenceReportOutcome.Found, result.Outcome);
        var report = result.Report!;
        Assert.Equal(new[] { gain, loss, completed, rounding }.OrderBy(x => x),
            report.Lines.Select(x => x.AllocationId).OrderBy(x => x));
        Assert.True(report.Lines.Single(x => x.AllocationId == completed).Completed);
        Assert.Equal(RealizedExchangeDifferenceStatusV1.Rounding, report.Lines.Single(x => x.AllocationId == rounding).Status);
        Assert.Equal(new[] { (pending, RealizedExchangeDifferenceStatusV1.Pending), (noBase, RealizedExchangeDifferenceStatusV1.BaseUnknown) }
                .OrderBy(x => x.Item1),
            report.Pending.Select(x => (x.AllocationId, x.Status)).OrderBy(x => x.Item1));
        // A released allocation is listed apart with its reversal day and counted in no total.
        var gone = Assert.Single(report.Reversed);
        Assert.Equal((released, (DateOnly?)ReportDay.AddDays(1)), (gone.AllocationId, gone.ReversedOn));
        // 300 + 25 gained, 100 + 0.10 lost; a released allocation and a day outside the range are not counted.
        Assert.Equal(("325.00", "100.10"), (report.GainTry, report.LossTry));
        // A receivable gain and a payable loss of the same party are never netted: they point at opposite invoices.
        var receivable = report.Candidates.Single(x => x.PartyId == partyA && x.Source == RealizedExchangeDifferenceSourceV1.Receipt);
        Assert.Equal(("300.00", "0.00", FxDifferenceEffect.Gain, "300.00", 1),
            (receivable.GainTry, receivable.LossTry, receivable.NetEffect, receivable.NetTry, receivable.Lines));
        var payable = report.Candidates.Single(x => x.PartyId == partyA && x.Source == RealizedExchangeDifferenceSourceV1.Payment);
        Assert.Equal(("0.00", "100.00", FxDifferenceEffect.Loss, "100.00", 1),
            (payable.GainTry, payable.LossTry, payable.NetEffect, payable.NetTry, payable.Lines));
        var b = report.Candidates.Single(x => x.PartyId == partyB);
        Assert.Equal(("25.00", "0.10", FxDifferenceEffect.Gain, "24.90", 2), (b.GainTry, b.LossTry, b.NetEffect, b.NetTry, b.Lines));
    }

    [Fact]
    public async Task Another_companys_facts_never_reach_the_report_and_an_authority_withdrawn_during_the_read_answers_nothing()
    {
        var database = Guid.NewGuid().ToString();
        var other = Guid.NewGuid();
        var (otherDb, _, _) = ReportFixture(other, database: database);
        otherDb.RealizedExchangeDifferences.Add(Fact(other, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            FinanceRealizedExchangeDifferenceStates.Calculated, "500.00", FinanceRealizedExchangeDifferenceEffects.Gain));
        await otherDb.SaveChangesAsync();

        var company = Guid.NewGuid();
        var (db, service, context) = ReportFixture(company, database: database);
        db.RealizedExchangeDifferences.Add(Fact(company, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            FinanceRealizedExchangeDifferenceStates.Calculated, "7.00", FinanceRealizedExchangeDifferenceEffects.Gain));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();

        var report = (await service.ReadAuthorizedAsync(context, ReportDay, ReportDay, default)).Report!;
        Assert.Equal(("7.00", 1), (report.GainTry, Assert.Single(report.Candidates).Lines));
        Assert.All(report.Lines, line => Assert.NotEqual("500.00", line.Difference));

        // Both authorities pass before the read (two checks); the re-measure after it is denied: nothing is answered.
        var (_, withdrawn, withdrawnContext) = ReportFixture(company, database: database, permissions: new WithdrawnAfter(2));
        var refused = await withdrawn.ReadAuthorizedAsync(withdrawnContext, ReportDay, ReportDay, default);
        Assert.Equal((RealizedExchangeDifferenceReportOutcome.Denied, (RealizedExchangeDifferenceReportV1?)null),
            (refused.Outcome, refused.Report));
    }

    [Fact]
    public async Task A_broken_stored_chain_makes_the_report_unavailable_rather_than_partial()
    {
        var company = Guid.NewGuid();
        var (db, service, context) = ReportFixture(company);
        var party = Guid.NewGuid(); var account = Guid.NewGuid();
        // A completing fact without its recorded fact.
        db.RealizedExchangeDifferences.Add(Fact(company, Guid.NewGuid(), party, account,
            FinanceRealizedExchangeDifferenceStates.Calculated, "1.00", FinanceRealizedExchangeDifferenceEffects.Gain,
            FinanceRealizedExchangeDifferenceEvents.Completed));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.Equal(RealizedExchangeDifferenceReportOutcome.Unavailable,
            (await service.ReadAuthorizedAsync(context, ReportDay, ReportDay, default)).Outcome);
    }

    [Fact]
    public async Task The_report_refuses_a_reversed_or_too_long_range_and_an_actor_without_the_ledger_authorities()
    {
        var company = Guid.NewGuid();
        var (_, service, context) = ReportFixture(company);
        Assert.Equal(RealizedExchangeDifferenceReportOutcome.Invalid,
            (await service.ReadAuthorizedAsync(context, ReportDay, ReportDay.AddDays(-1), default)).Outcome);
        Assert.Equal(RealizedExchangeDifferenceReportOutcome.Invalid,
            (await service.ReadAuthorizedAsync(context, ReportDay, ReportDay.AddDays(366), default)).Outcome);
        Assert.Equal(RealizedExchangeDifferenceReportOutcome.Found,
            (await service.ReadAuthorizedAsync(context, ReportDay, ReportDay.AddDays(365), default)).Outcome);

        var (_, denied, deniedContext) = ReportFixture(company, deny: true);
        Assert.Equal(RealizedExchangeDifferenceReportOutcome.Denied,
            (await denied.ReadAuthorizedAsync(deniedContext, ReportDay, ReportDay, default)).Outcome);
    }

    [Fact]
    public async Task An_offsets_two_legs_are_reported_as_their_own_sources_and_candidates_per_side()
    {
        // FX-F1b: one offset id carries a receivable-leg and a payable-leg fact; each is its own line and candidate side.
        var company = Guid.NewGuid();
        var (db, service, context) = ReportFixture(company);
        var party = Guid.NewGuid(); var account = Guid.NewGuid(); var offset = Guid.NewGuid();
        db.RealizedExchangeDifferences.AddRange(
            Fact(company, offset, party, account, FinanceRealizedExchangeDifferenceStates.Calculated, "100.00",
                FinanceRealizedExchangeDifferenceEffects.Gain, sourceKind: FinanceRealizedExchangeDifferenceSources.OffsetReceivable),
            Fact(company, offset, party, account, FinanceRealizedExchangeDifferenceStates.Calculated, "40.00",
                FinanceRealizedExchangeDifferenceEffects.Loss, sourceKind: FinanceRealizedExchangeDifferenceSources.OffsetPayable));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();

        var report = (await service.ReadAuthorizedAsync(context, ReportDay, ReportDay, default)).Report!;

        Assert.Equal(new[] { RealizedExchangeDifferenceSourceV1.OffsetReceivable, RealizedExchangeDifferenceSourceV1.OffsetPayable }.Order(),
            report.Lines.Select(x => x.Source).Order());
        Assert.All(report.Lines, line => Assert.Equal(offset, line.AllocationId));
        Assert.Equal(("100.00", "40.00"), (report.GainTry, report.LossTry));
        Assert.Equal(2, report.Candidates.Count);
    }

    private static (FinanceDbContext Db, FinanceRealizedExchangeDifferenceReportService Service, FinanceContext Context)
        ReportFixture(Guid company, bool deny = false, string? database = null, IFinancePermissionPort? permissions = null)
    {
        var scope = new CompanyContext(); scope.Set(company);
        var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(database ?? Guid.NewGuid().ToString()).Options, scope);
        var actor = new SyntheticUser(company);
        return (db, new FinanceRealizedExchangeDifferenceReportService(db, scope, actor,
            permissions ?? (deny ? new DenyWrite() : new AllowAll())),
            new FinanceContext(company, actor.UserId, "SENTETIK-fx-report", null));
    }

    /// <summary>Allows the first <paramref name="allowed"/> checks, then denies (an authority withdrawn during the read).</summary>
    private sealed class WithdrawnAfter(int allowed) : IFinancePermissionPort
    {
        private int checks;

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? id,
            CancellationToken cancellationToken) =>
            Task.FromResult(++checks <= allowed ? PermissionDecision.Allowed : PermissionDecision.Denied);
    }

    private static FinanceRealizedExchangeDifferenceRow Fact(Guid company, Guid allocation, Guid party, Guid account, int state,
        string? difference, int? effect, int eventKind = FinanceRealizedExchangeDifferenceEvents.Recorded, DateOnly? day = null,
        int sourceKind = FinanceRealizedExchangeDifferenceSources.ReceiptAllocation, DateOnly? economicDate = null) =>
        new()
        {
            Id = Guid.NewGuid(), CompanyId = company, SourceKind = sourceKind, EconomicDate = economicDate,
            AllocationId = allocation, EventKind = eventKind,
            ReversesId = eventKind == FinanceRealizedExchangeDifferenceEvents.Recorded ? null : Guid.NewGuid(),
            OpenItemId = Guid.NewGuid(), PartyId = party, CompanyAccountId = account, CurrencyId = UsdId, AmountText = "10.00",
            State = state, InvoiceRateText = state == FinanceRealizedExchangeDifferenceStates.BaseUnknown
                || state == FinanceRealizedExchangeDifferenceStates.Rounding ? null : "34.25",
            SettlementDay = day ?? ReportDay,
            SettlementRateText = difference is null ? null : "35", BaseTryText = difference is null ? null : "342.50",
            SettledTryText = difference is null ? null : "350.00", Effect = effect, DifferenceText = difference,
            CreatedBy = "SENTETIK", CreatedAtUtc = DateTimeOffset.UnixEpoch,
        };
}
