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
                FinanceRealizedExchangeDifferenceEffects.Loss),
            Fact(company, pending, partyB, account, FinanceRealizedExchangeDifferenceStates.RateUnavailable, null, null),
            Fact(company, noBase, partyB, account, FinanceRealizedExchangeDifferenceStates.BaseUnknown, null, null),
            Fact(company, rounding, partyB, account, FinanceRealizedExchangeDifferenceStates.Rounding, "0.10",
                FinanceRealizedExchangeDifferenceEffects.Loss),
            Fact(company, released, partyB, account, FinanceRealizedExchangeDifferenceStates.Calculated, "50.00",
                FinanceRealizedExchangeDifferenceEffects.Gain),
            Fact(company, released, partyB, account, FinanceRealizedExchangeDifferenceStates.Calculated, "50.00",
                FinanceRealizedExchangeDifferenceEffects.Gain, FinanceRealizedExchangeDifferenceEvents.Reversed),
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
        // 300 + 25 gained, 100 + 0.10 lost; a released allocation and a day outside the range are not counted.
        Assert.Equal(("325.00", "100.10"), (report.GainTry, report.LossTry));
        var a = report.Candidates.Single(x => x.PartyId == partyA);
        Assert.Equal(("300.00", "100.00", FxDifferenceEffect.Gain, "200.00", 2), (a.GainTry, a.LossTry, a.NetEffect, a.NetTry, a.Lines));
        var b = report.Candidates.Single(x => x.PartyId == partyB);
        Assert.Equal(("25.00", "0.10", FxDifferenceEffect.Gain, "24.90", 2), (b.GainTry, b.LossTry, b.NetEffect, b.NetTry, b.Lines));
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

    private static (FinanceDbContext Db, FinanceRealizedExchangeDifferenceReportService Service, FinanceContext Context)
        ReportFixture(Guid company, bool deny = false)
    {
        var scope = new CompanyContext(); scope.Set(company);
        var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, scope);
        var actor = new SyntheticUser(company);
        return (db, new FinanceRealizedExchangeDifferenceReportService(db, scope, actor,
            deny ? new DenyWrite() : new AllowAll()), new FinanceContext(company, actor.UserId, "SENTETIK-fx-report", null));
    }

    private static FinanceRealizedExchangeDifferenceRow Fact(Guid company, Guid allocation, Guid party, Guid account, int state,
        string? difference, int? effect, int eventKind = FinanceRealizedExchangeDifferenceEvents.Recorded, DateOnly? day = null) =>
        new()
        {
            Id = Guid.NewGuid(), CompanyId = company, SourceKind = FinanceRealizedExchangeDifferenceSources.ReceiptAllocation,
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
