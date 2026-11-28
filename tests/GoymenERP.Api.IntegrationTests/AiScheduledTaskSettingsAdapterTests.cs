using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Work.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiScheduledTaskSettingsAdapterTests
{
    private static readonly Guid Company = TestCompanyIds.CompanyA;
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Ai53_reuses_native_morning_slot_and_budget_with_configurable_initial_one_limit_without_spending()
    {
        var f = new Fixture(); var answer = await f.Read();
        Assert.NotNull(answer); Assert.Equal(Company, answer.CompanyId); Assert.Equal(1, answer.MaximumActiveTasks);
        Assert.True(answer.ExecutionBudgetAvailable); Assert.Equal("work-schedule-1", answer.ScheduleVersion);
        Assert.Equal(new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero), answer.SlotUtc);
        Assert.Equal(2, f.Schedules.Reads); Assert.Equal(3, f.Policy.Reads); Assert.Equal(1, f.Ledger.Reads);
        f.Options.MaximumActiveMorningTasks = 4;
        Assert.Equal(4, (await f.Read())!.MaximumActiveTasks);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(int.MaxValue)]
    public async Task Versioned_company_limit_overrides_legacy_options_without_spending_or_new_policy_limits(int maximum)
    {
        var f = new Fixture();
        f.Policy.Policy = f.Policy.Policy with { MaximumActiveMorningTasks = maximum };
        var result = await f.Read();
        Assert.NotNull(result);
        Assert.Equal(maximum, result.MaximumActiveTasks);
        Assert.True(result.ExecutionBudgetAvailable);
        Assert.Equal(1, f.Options.MaximumActiveMorningTasks);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Corrupt_explicit_company_limit_is_unavailable_instead_of_falling_back(int maximum)
    {
        var f = new Fixture();
        f.Policy.Policy = f.Policy.Policy with { MaximumActiveMorningTasks = maximum };
        Assert.Null(await f.Read());
        Assert.Equal(0, f.Ledger.Reads);
    }

    [Fact]
    public async Task Same_version_limit_drift_during_budget_read_closes_execution()
    {
        var f = new Fixture();
        f.Policy.Policy = f.Policy.Policy with { MaximumActiveMorningTasks = 2 };
        f.Ledger.After = () => f.Policy.Policy = f.Policy.Policy with { MaximumActiveMorningTasks = 3 };
        Assert.Null(await f.Read());
    }

    [Theory]
    [InlineData(90, true)] [InlineData(91, false)] [InlineData(100, false)] [InlineData(long.MaxValue, false)]
    public async Task Native_budget_preflight_keeps_the_existing_reservation_boundary_and_never_overflows(long used, bool available)
    {
        var f = new Fixture(); f.Ledger.Usage = f.Ledger.Usage with { CommittedUnits = used };
        Assert.Equal(available, (await f.Read())!.ExecutionBudgetAvailable);
        Assert.Equal(1, f.Options.MaximumActiveMorningTasks);
    }

    [Theory]
    [InlineData("policy-unavailable")] [InlineData("ledger-unavailable")] [InlineData("foreign-policy")]
    [InlineData("foreign-usage")] [InlineData("old-month")] [InlineData("negative-usage")]
    [InlineData("negative-count")] [InlineData("no-ceiling")] [InlineData("no-reservation")]
    [InlineData("feature-off")] [InlineData("unrecorded-policy")] [InlineData("changed-policy")]
    public async Task Unreadable_exhausted_or_changed_AI_budget_keeps_the_task_waiting_without_mutating_Work(string fault)
    {
        var f = new Fixture();
        if (fault == "policy-unavailable") f.Policy.Failure = new InvalidOperationException("SENTETIK");
        if (fault == "ledger-unavailable") f.Ledger.Failure = new InvalidOperationException("SENTETIK");
        if (fault == "foreign-policy") f.Policy.Policy = f.Policy.Policy with { CompanyId = TestCompanyIds.CompanyB };
        if (fault == "foreign-usage") f.Ledger.Usage = f.Ledger.Usage with { CompanyId = TestCompanyIds.CompanyB };
        if (fault == "old-month") f.Ledger.Usage = f.Ledger.Usage with { BudgetMonth = 202610 };
        if (fault == "negative-usage") f.Ledger.Usage = f.Ledger.Usage with { CommittedUnits = -1 };
        if (fault == "negative-count") f.Ledger.Usage = f.Ledger.Usage with { EntryCount = -1 };
        if (fault == "no-ceiling") f.Policy.Policy = f.Policy.Policy with { MonthlyUsageCeiling = null };
        if (fault == "no-reservation") f.Policy.Policy = f.Policy.Policy with { MaxUnitsPerRequest = null };
        if (fault == "feature-off") f.Policy.Policy = f.Policy.Policy with { EnabledFeatures = new HashSet<AiFeatureV1>() };
        if (fault == "unrecorded-policy") f.Policy.Policy = SettingsAiGatewayPolicyV1.NotRecorded(Company);
        if (fault == "changed-policy") f.Policy.After = () => f.Policy.Policy = f.Policy.Policy with { Version = f.Policy.Policy.Version + 1 };
        var answer = await f.Read();
        if (fault is "policy-unavailable" or "foreign-policy")
        {
            Assert.Null(answer); // No native limit proof exists; do not substitute an options limit for an unknown policy.
            return;
        }
        Assert.NotNull(answer); Assert.False(answer.ExecutionBudgetAvailable);
        Assert.Equal("work-schedule-1", answer.ScheduleVersion); Assert.Equal(2, f.Schedules.Reads);
    }

    [Theory]
    [InlineData("actor")] [InlineData("company")] [InlineData("logout")] [InlineData("membership")]
    public async Task Native_owner_await_cannot_release_after_context_or_membership_drift(string fault)
    {
        var f = new Fixture(); f.Ledger.After = () =>
        {
            if (fault == "actor") f.User.Actor = "SENTETIK-other";
            if (fault == "company") f.Company.Set(TestCompanyIds.CompanyB);
            if (fault == "logout") f.User.IsAuthenticated = false;
            if (fault == "membership") f.User.Access = false;
        };
        Assert.Equal(403, (await Assert.ThrowsAsync<AiScheduledTaskException>(() => f.Read())).Status);
    }

    [Theory]
    [InlineData("version")] [InlineData("company")] [InlineData("slot")] [InlineData("limit")]
    public async Task Late_schedule_or_limit_changes_never_release_the_previous_configuration(string fault)
    {
        var f = new Fixture(); f.Schedules.After = () =>
        {
            if (f.Schedules.Reads != 2) return;
            if (fault == "version") f.Schedules.Schedule = f.Schedules.Schedule with { Version = "work-schedule-2" };
            if (fault == "company") f.Schedules.Schedule = f.Schedules.Schedule with { CompanyId = TestCompanyIds.CompanyB };
            if (fault == "slot") f.Schedules.Schedule = f.Schedules.Schedule with { LocalTimes = [new(8, 0)] };
            if (fault == "limit") f.Options.MaximumActiveMorningTasks = 2;
        };
        Assert.Null(await f.Read());
    }

    [Theory]
    [InlineData(null)] [InlineData(0)] [InlineData(-1)]
    public async Task Invalid_configured_limit_is_not_replaced_with_the_initial_default(int? maximum)
    { var f = new Fixture(); f.Options.MaximumActiveMorningTasks = maximum; Assert.Null(await f.Read()); Assert.Equal(0, f.Schedules.Reads); }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Existing_AI_and_C5_flags_stay_closed_without_any_owner_read(bool global)
    {
        var f = new Fixture(); if (global) f.Runtime.Enabled = false; else f.Options.Enabled = false;
        Assert.Equal(503, (await Assert.ThrowsAsync<AiScheduledTaskException>(() => f.Read())).Status);
        Assert.Equal(0, f.Schedules.Reads); Assert.Equal(0, f.Policy.Reads);
    }

    [Fact]
    public async Task Token_ignoring_budget_cannot_release_after_cancellation_and_no_write_port_is_called()
    {
        var f = new Fixture(); using var cancel = new CancellationTokenSource(); f.Ledger.After = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Read(cancel.Token));
        Assert.Equal(1, f.Ledger.Reads);
    }

    [Fact]
    public void Real_host_registers_the_scoped_adapter_without_enabling_a_task_or_model()
    {
        using var factory = new GoymenErpApiFactory(); using var scope = factory.Services.CreateScope();
        Assert.IsType<AiScheduledTaskSettingsAdapterV1>(scope.ServiceProvider.GetRequiredService<IAiScheduledTaskSettingsV1>());
        Assert.False(scope.ServiceProvider.GetRequiredService<IOptions<AiScheduledTaskApiOptions>>().Value.Enabled);
        Assert.False(scope.ServiceProvider.GetRequiredService<IOptions<AiRuntimeOptions>>().Value.Enabled);
    }

    private sealed class Fixture
    {
        internal readonly AiReportingOtifToolTests.TestCompany Company = new();
        internal readonly AiReportingOtifToolTests.TestUser User = new();
        internal readonly ScheduleSource Schedules = new(); internal readonly PolicySource Policy = new(); internal readonly LedgerSource Ledger = new();
        internal readonly AiRuntimeOptions Runtime = new() { Enabled = true };
        internal readonly AiScheduledTaskApiOptions Options = new() { Enabled = true };
        internal Task<AiScheduledTaskSettingsV1?> Read(CancellationToken token = default) => new AiScheduledTaskSettingsAdapterV1(
            Company, User, Microsoft.Extensions.Options.Options.Create(Runtime), Microsoft.Extensions.Options.Options.Create(Options),
            new Clock(), Schedules, Policy, Ledger).ReadAsync(TestCompanyIds.CompanyA, User.Actor, token);
    }
    private sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }
    private sealed class ScheduleSource : IWorkDigestScheduleReaderV1
    {
        internal WorkDigestScheduleV1 Schedule = new(true, Company, [new(9, 0), new(13, 0), new(17, 0)], "UTC", "work-schedule-1");
        internal int Reads; internal Action? After;
        public Task<WorkDigestScheduleV1> ReadAsync(CancellationToken cancellationToken = default)
        { Reads++; After?.Invoke(); return Task.FromResult(Schedule); }
    }
    private sealed class PolicySource : ISettingsAiGatewayPolicyProviderV1
    {
        internal SettingsAiGatewayPolicyV1 Policy = new(Company, 1, 100, 10, new HashSet<AiFeatureV1> { AiFeatureV1.Scheduled }, []);
        internal int Reads; internal Exception? Failure; internal Action? After;
        public Task<SettingsAiGatewayPolicyV1> GetAiGatewayPolicyAsync(Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Equal(Company, companyId); Reads++; var answer = Policy; After?.Invoke();
            return Failure is { } failure ? Task.FromException<SettingsAiGatewayPolicyV1>(failure) : Task.FromResult(answer);
        }
    }
    private sealed class LedgerSource : ISettingsAiBudgetLedgerV1
    {
        internal SettingsAiBudgetMonthUsageV1 Usage = new(Company, 202611, 0, 0);
        internal int Reads; internal Exception? Failure; internal Action? After;
        public Task<SettingsAiBudgetMonthUsageV1> GetCurrentMonthUsageAsync(Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Equal(Company, companyId); Reads++; After?.Invoke();
            return Failure is { } failure ? Task.FromException<SettingsAiBudgetMonthUsageV1>(failure) : Task.FromResult(Usage);
        }
        public Task<SettingsAiBudgetReservationV1> ReserveAsync(SettingsAiBudgetReservationRequestV1 request, CancellationToken token = default) =>
            throw new NotSupportedException("A metadata preflight must never reserve or spend.");
        public Task SettleAsync(Guid companyId, Guid entryId, int usedUnits, CancellationToken token = default) =>
            throw new NotSupportedException("A metadata preflight must never settle or write a second ledger.");
    }
}
