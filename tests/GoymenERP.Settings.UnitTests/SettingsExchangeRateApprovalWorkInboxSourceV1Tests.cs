using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Infrastructure.WorkInbox;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Settings.UnitTests;

/// <summary>
/// Unapproved manual rates in the Work inbox: the approver the duties name sees them; when nobody independent (or active) is left the
/// second manager does; while no duties are published the people who may publish them do. SENTETIK / NOT_ENV.
/// </summary>
public sealed class SettingsExchangeRateApprovalWorkInboxSourceV1Tests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 23, 7, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Date = new(2026, 12, 21);
    private static readonly Guid CompanyA = Guid.Parse("a1111111-1111-4111-8111-111111111111");
    private static readonly Guid Finance = Guid.Parse("f1111111-1111-4111-8111-111111111111");
    private static readonly Guid General = Guid.Parse("e2222222-2222-4222-8222-222222222222");
    private static readonly Guid Second = Guid.Parse("d4444444-4444-4444-8444-444444444444");
    private static readonly Guid Clerk = Guid.Parse("c3333333-3333-4333-8333-333333333333");

    private readonly string databaseName = "exchange-rate-inbox-" + Guid.NewGuid().ToString("N");
    private readonly HashSet<string> withheld = new(StringComparer.Ordinal);
    private readonly HashSet<Guid> inactive = [];
    private readonly Guid rateId = Guid.NewGuid();

    [Fact]
    public async Task The_duty_that_did_not_change_the_rate_sees_it_and_nobody_else()
    {
        await SeedAsync(Clerk, duties: true);
        var item = Assert.Single(await ApprovalsOf(Finance));
        Assert.Equal((rateId, "USD 21.12.2026", "/ayarlar/kurlar", "settings.exchange-rate-approval.v1", Start),
            (item.ItemId, item.DocumentLabel, item.Link, item.Kind, item.WaitingSinceUtc));
        Assert.True(NativeApprovalQueueRulesV1.IsValidKind(item.Module, item.Kind));
        Assert.All(item.Rules, rule => Assert.True(WorkInboxRulesV1.IsValidRule("settings", rule)));
        Assert.Empty(await ApprovalsOf(General));
        Assert.Empty(await ApprovalsOf(Clerk));
        Assert.Empty(await NoticesOf(Second));
        withheld.Add(SettingsExchangeRatePermissionManifestV1.Approve);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Denied, (await Approval(Finance)).Outcome);
    }

    [Fact]
    public async Task A_rate_the_finance_duty_changed_goes_to_the_general_duty_and_to_the_second_manager_when_that_person_left()
    {
        await SeedAsync(Finance, duties: true);
        Assert.Empty(await ApprovalsOf(Finance));
        Assert.Single(await ApprovalsOf(General));
        Assert.Empty(await NoticesOf(Second));
        inactive.Add(General);
        Assert.Equal([SettingsExchangeRateApproverMissingWorkInboxSourceV1.ApproverNotActiveRule],
            Assert.Single(await NoticesOf(Second)).Rules.Select(rule => rule.RuleCode));
        Assert.Empty(await NoticesOf(Clerk));
    }

    [Fact]
    public async Task Without_an_independent_person_only_the_second_manager_is_told()
    {
        await SeedAsync(Finance, duties: true, secondChanger: General);
        Assert.Empty(await ApprovalsOf(Finance));
        Assert.Empty(await ApprovalsOf(General));
        Assert.Equal([SettingsExchangeRateApproverMissingWorkInboxSourceV1.NoIndependentApproverRule],
            Assert.Single(await NoticesOf(Second)).Rules.Select(rule => rule.RuleCode));
        Assert.Empty(await NoticesOf(Finance));
    }

    [Fact]
    public async Task Without_published_duties_the_people_who_may_start_their_setup_are_told()
    {
        await SeedAsync(Clerk, duties: false);
        Assert.Empty(await ApprovalsOf(Finance));
        Assert.Equal([SettingsExchangeRateApproverMissingWorkInboxSourceV1.DutiesNotDefinedRule],
            Assert.Single(await NoticesOf(Clerk)).Rules.Select(rule => rule.RuleCode));
        withheld.Add(SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupStart);
        Assert.Empty(await NoticesOf(Clerk));
    }

    [Fact]
    public async Task A_half_day_mark_waits_like_a_rate_until_it_is_decided()
    {
        await SeedAsync(Clerk, duties: true);
        var (day, markId) = (Date.AddDays(1), Guid.NewGuid());
        await using (var context = Context())
        {
            context.ExchangeRateDays.Add(new ExchangeRateDayRow { CompanyId = CompanyA, Date = day, Version = 1, LastRecordVersion = 1,
                UpdatedAtUtc = Start, UpdatedBy = "SENTETIK" });
            context.ExchangeRateRecords.Add(new ExchangeRateRecordRow { CompanyId = CompanyA, Id = markId, Date = day, RecordVersion = 1,
                Kind = ExchangeRateRecordKindsV1.HalfDay, Provenance = ExchangeRateProvenancesV1.Manual, State = ExchangeRateHalfDayStatesV1.HalfDay,
                RecordedBy = Finance.ToString("D"), RecordedAtUtc = Start, Reason = "SENTETIK" });
            await context.SaveChangesAsync();
        }

        // The finance duty's person marked the day: the rate stays theirs to approve, the mark is the general duty's.
        Assert.Equal([rateId], (await ApprovalsOf(Finance)).Select(item => item.ItemId));
        var item = Assert.Single(await ApprovalsOf(General));
        Assert.Equal((markId, "Tam gün/yarım gün 22.12.2026"), (item.ItemId, item.DocumentLabel));
        await using (var context = Context())
        {
            context.ExchangeRateHalfDayApprovals.Add(new ExchangeRateHalfDayApprovalRow { CompanyId = CompanyA, RecordId = markId, Date = day,
                Decision = ExchangeRateApprovalStatesV1.Approved, Duty = "General", DutiesVersion = 1, ChangedBy = Finance.ToString("D"),
                DecidedBy = General.ToString("D"), DecidedAtUtc = Start, PreviousState = "Undetermined", NewState = "HalfDay" });
            await context.SaveChangesAsync();
        }

        Assert.Empty(await ApprovalsOf(General));
    }

    [Fact]
    public async Task Who_changed_the_duties_while_the_rate_waited_is_no_approver_of_it()
    {
        await SeedAsync(Clerk, duties: true, dutiesBy: Finance);
        Assert.Empty(await ApprovalsOf(Finance));
        Assert.Single(await ApprovalsOf(General));
    }

    [Fact]
    public async Task Who_published_the_duties_before_the_rate_was_entered_stays_its_approver()
    {
        await SeedAsync(Clerk, duties: true, dutiesBy: Finance, dutiesAt: Start.AddMinutes(-1));
        Assert.Single(await ApprovalsOf(Finance));
    }

    [Fact]
    public async Task A_temporary_assignment_ends_by_itself_and_the_permanent_people_approve_again()
    {
        await SeedAsync(Clerk, duties: true, dutiesAt: Start.AddDays(-2));
        // KLN-D162: the general duty's person names a substitute through the day before the clock's today.
        await PublishAsync(2, Second, General, Start.AddDays(-1), DateOnly.FromDateTime(clock.Now.UtcDateTime).AddDays(-1));
        Assert.Single(await ApprovalsOf(Finance));
        Assert.Empty(await ApprovalsOf(Second));
        clock.Now = clock.Now.AddDays(-1);
        Assert.Empty(await ApprovalsOf(Finance));
        Assert.Single(await ApprovalsOf(Second));
        // A superseded temporary assignment never comes back when the later one ends.
        await PublishAsync(3, Clerk, General, Start.AddDays(-1), DateOnly.FromDateTime(clock.Now.UtcDateTime).AddDays(-1));
        Assert.Single(await ApprovalsOf(Finance));
        Assert.Empty(await ApprovalsOf(Second));
    }

    [Fact]
    public async Task Who_changed_the_rate_cannot_appoint_its_approver_while_it_waits()
    {
        await SeedAsync(General, duties: true, dutiesAt: Start.AddDays(-1));
        await PublishAsync(2, Second, General, Start.AddMinutes(1), null);
        // The appointed person is not an approver of this rate; the old finance person holds the duty no more: the rate waits.
        Assert.Empty(await ApprovalsOf(Second));
        Assert.Empty(await ApprovalsOf(Finance));
        Assert.Equal([SettingsExchangeRateApproverMissingWorkInboxSourceV1.NoIndependentApproverRule],
            Assert.Single(await NoticesOf(Second)).Rules.Select(rule => rule.RuleCode));
    }

    private async Task PublishAsync(long version, Guid finance, Guid by, DateTimeOffset at, DateOnly? until)
    {
        await using var context = Context();
        context.ExchangeRateApprovalDuties.Add(new ExchangeRateApprovalDutiesRow { CompanyId = CompanyA, Version = version,
            FinanceApproverUserId = finance, GeneralApproverUserId = General, SecondManagerUserId = Second, PublishedBy = by.ToString("D"),
            PublishedAtUtc = at, Reason = "SENTETIK", TemporaryUntil = until });
        await context.SaveChangesAsync();
    }

    private readonly Clock clock = new();

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = Start.AddDays(5);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private async Task<IReadOnlyList<WorkInboxItemV1>> ApprovalsOf(Guid person) => (await Approval(person)).Items!;

    private Task<WorkInboxSourceResultV1> Approval(Guid person) => new SettingsExchangeRateApprovalPendingWorkInboxSourceV1(Context(), Fence(person), clock)
        .ListPendingAsync(Caller(person), 10, CancellationToken.None);

    private async Task<IReadOnlyList<WorkInboxItemV1>> NoticesOf(Guid person) => (await new SettingsExchangeRateApproverMissingWorkInboxSourceV1(
        Context(), Fence(person), new Directory(this), clock).ListPendingAsync(Caller(person), 10, CancellationToken.None)).Items!;

    private static WorkInboxSourceContextV1 Caller(Guid person) => new(CompanyA, person.ToString("D"), "SENTETIK-correlation", null);

    private static CompanyContext Company()
    {
        var context = new CompanyContext();
        context.Set(CompanyA);
        return context;
    }

    private SettingsDbContext Context() =>
        new(new DbContextOptionsBuilder<SettingsDbContext>().UseInMemoryDatabase(databaseName).Options, Company());

    private SettingsWorkInboxFence Fence(Guid person) => new(Company(), new User(person), new Authority(this));

    private async Task SeedAsync(Guid changer, bool duties, Guid? secondChanger = null, Guid? dutiesBy = null,
        DateTimeOffset? dutiesAt = null)
    {
        await using var context = Context();
        context.ExchangeRateDays.Add(new ExchangeRateDayRow { CompanyId = CompanyA, Date = Date, Version = 3, LastRecordVersion = 3,
            UpdatedAtUtc = Start, UpdatedBy = "SENTETIK" });
        Add(context, Guid.NewGuid(), 1, ExchangeRateProvenancesV1.Official, "SENTETIK-import", 40m);
        if (secondChanger is { } earlier)
        {
            Add(context, Guid.NewGuid(), 2, ExchangeRateProvenancesV1.Manual, earlier.ToString("D"), 40.5m);
        }

        Add(context, rateId, 3, ExchangeRateProvenancesV1.Manual, changer.ToString("D"), 41m);
        if (duties)
        {
            context.ExchangeRateApprovalDuties.Add(new ExchangeRateApprovalDutiesRow { CompanyId = CompanyA, Version = 1,
                FinanceApproverUserId = Finance, GeneralApproverUserId = General, SecondManagerUserId = Second,
                PublishedBy = dutiesBy?.ToString("D") ?? "SENTETIK", PublishedAtUtc = dutiesAt ?? Start, Reason = "SENTETIK" });
        }

        await context.SaveChangesAsync();
    }

    private static void Add(SettingsDbContext context, Guid id, long version, string provenance, string actor, decimal rate)
    {
        context.ExchangeRateRecords.Add(new ExchangeRateRecordRow { CompanyId = CompanyA, Id = id, Date = Date, RecordVersion = version,
            Kind = ExchangeRateRecordKindsV1.Bulletin, Provenance = provenance, State = ExchangeRateBulletinStatesV1.Published,
            Source = ExchangeRateSourcesV1.Tcmb, RecordedAtUtc = Start, RecordedBy = actor, Reason = "SENTETIK" });
        context.ExchangeRateRecordRates.Add(new ExchangeRateRecordRateRow { CompanyId = CompanyA, RecordId = id, CurrencyCode = "USD", SellingRate = rate });
    }

    private sealed class User(Guid person) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => person.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds => new HashSet<Guid> { CompanyA };
        public bool CanAccessCompany(Guid companyId) => companyId == CompanyA;
    }

    private sealed class Authority(SettingsExchangeRateApprovalWorkInboxSourceV1Tests test) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PermissionScope(!test.withheld.Contains(permission), true, new HashSet<string>(StringComparer.Ordinal),
                new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
    }

    private sealed class Directory(SettingsExchangeRateApprovalWorkInboxSourceV1Tests test) : ISettingsPersonDirectoryV1
    {
        public Task<SettingsPersonSearchAnswerV1> SearchActiveAsync(Guid companyId, string actorId, string? query, int limit,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<SettingsPersonCompaniesAnswerV1> GetActiveCompaniesAsync(Guid contextCompanyId, string actorId, Guid userId,
            IReadOnlyList<Guid> companyIds, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SettingsPersonCompaniesAnswerV1(SettingsPersonDirectoryOutcomeV1.Found, test.inactive.Contains(userId) ? [] : companyIds));

        public Task<bool?> IsAccountClosedAsync(Guid companyId, string actorId, Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<SalesDiscountLimitPersonV1>> NamesAsync(Guid companyId, string actorId, IReadOnlyList<Guid> people,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>?> WithoutPermissionAsync(Guid companyId, string permission, IReadOnlyList<Guid> people,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
