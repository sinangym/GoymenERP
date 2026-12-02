using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.WorkDeadlines;

namespace GoymenERP.Settings.UnitTests;

// All calendar dates and obligations below are synthetic, not legal calendar policy.
public sealed class SettingsLegalDeadlineWorkSourceV1Tests
{
    private static readonly Guid Company = Guid.Parse("15000000-0000-0000-0000-0000000000c1");
    private static readonly Guid Foreign = Guid.Parse("15000000-0000-0000-0000-0000000000c2");
    private const string ActorId = "SENTETIK-deadline-reader";

    [Fact]
    public async Task Prior_year_weekend_deadline_remains_upcoming_after_new_year_holiday_adjustment()
    {
        var holidays = new Holidays([new(2028, 1, []), new(2029, 1, [new(2029, 1, 1)])]);
        var result = await Source(holidays).ListUpcomingAsync(Context(), 20);
        Assert.Equal(WorkDeadlineSourceOutcomeV1.Found, result.Outcome);
        var item = Assert.Single(result.Items, item => item.State == WorkDeadlineStatesV1.Defined);
        Assert.Equal(new DateOnly(2028, 12, 31), item.OriginalDueDate);
        Assert.Equal(new DateOnly(2029, 1, 2), item.DueDate);
        Assert.Equal(1, item.DaysRemaining);
        Assert.Equal(WorkDeadlineAdjustmentsV1.MovedToBusinessDay, item.DueDateAdjustment);
        Assert.Equal((Company, 2027, 2032), holidays.Request);
    }

    [Fact]
    public async Task Missing_holiday_year_does_not_fabricate_a_business_day_adjustment()
    {
        var holidays = new Holidays([new(2028, 1, [])]);
        var result = await Source(holidays).ListUpcomingAsync(Context(), 20);
        Assert.Equal(WorkDeadlineSourceOutcomeV1.Found, result.Outcome);
        var item = Assert.Single(result.Items, item => item.State == WorkDeadlineStatesV1.Defined);
        Assert.Equal(new DateOnly(2029, 1, 31), item.OriginalDueDate);
        Assert.Equal(item.OriginalDueDate, item.DueDate);
        Assert.Equal(WorkDeadlineAdjustmentsV1.HolidayCalendarUndefined, item.DueDateAdjustment);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Denied_permission_or_foreign_company_never_reads_calendar(bool granted, bool foreign)
    {
        var holidays = new Holidays([]);
        var calendar = new Calendar();
        var source = Source(holidays, granted: granted, calendar: calendar);
        var result = await source.ListUpcomingAsync(Context(foreign ? Foreign : Company), 20);
        Assert.Equal(WorkDeadlineSourceOutcomeV1.Denied, result.Outcome);
        Assert.Empty(result.Items); Assert.Equal(0, calendar.Reads); Assert.Equal(0, holidays.Reads);
    }

    [Fact]
    public async Task Historical_read_range_clamps_to_native_minimum_year()
    {
        var holidays = new Holidays([]);
        await Source(holidays, now: new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero)).ListUpcomingAsync(Context(), 20);
        Assert.Equal((Company, SettingsWorkHolidayCalendarLimitsV1.MinimumYear, 2003), holidays.Request);
    }

    private static WorkDeadlineSourceContextV1 Context(Guid? company = null) => new(company ?? Company, ActorId, "SENTETIK-correlation");
    private static SettingsLegalDeadlineWorkSourceV1 Source(Holidays holidays, bool granted = true, Calendar? calendar = null,
        DateTimeOffset? now = null) => new(new CompanyContext(), new Actor(), new Authority(granted), calendar ?? new Calendar(),
            new Clock(now ?? new DateTimeOffset(2029, 1, 1, 0, 0, 0, TimeSpan.Zero)), holidays);

    private sealed class Calendar : ISettingsLegalDeadlineCalendarProviderV1
    {
        public int Reads;
        public Task<SettingsLegalDeadlineCalendarV1> GetLegalDeadlineCalendarAsync(Guid companyId, CancellationToken cancellationToken = default)
        {
            Reads++; Assert.Equal(Company, companyId);
            return Task.FromResult(new SettingsLegalDeadlineCalendarV1(companyId, 1, [new(LegalDeadlineObligationV1.VatReturn, 1, 1, 31)]));
        }
    }
    private sealed class Holidays(IReadOnlyList<SettingsWorkHolidayCalendarYearV1> years) : ISettingsWorkHolidayCalendarProviderV1
    {
        public int Reads;
        public (Guid Company, int First, int Last) Request;
        public Task<SettingsWorkHolidayCalendarsV1> GetWorkHolidayCalendarsAsync(Guid companyId, int fromYear, int toYear,
            CancellationToken cancellationToken = default)
        {
            Reads++; Request = (companyId, fromYear, toYear);
            // Honor the real provider contract: excluded years must not accidentally rescue the source.
            return Task.FromResult(new SettingsWorkHolidayCalendarsV1(companyId,
                years.Where(year => year.Year >= fromYear && year.Year <= toYear).ToArray()));
        }
    }
    private sealed class CompanyContext : ICompanyContext
    {
        public bool IsResolved => true;
        public Guid CompanyId => Company;
        public void Set(Guid id) => throw new NotSupportedException();
    }
    private sealed class Actor : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string UserId => ActorId;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }
    private sealed class Authority(bool granted) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Equal(SettingsLegalDeadlinePermissionsV1.DeadlinesRead, permission); Assert.Equal(Company, companyId);
            return Task.FromResult(new PermissionScope(granted, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
