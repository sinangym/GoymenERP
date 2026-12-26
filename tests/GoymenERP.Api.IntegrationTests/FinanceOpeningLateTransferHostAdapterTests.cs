using System.Reflection;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.Api.SettingsRuntime;
using GoymenERP.Api.Shell;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Periods;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// kural + YOL-D152: the host answers Finance's opening journal gate from Accounting's own reads and the late-transfer last
/// day from Settings (the decided default 15 January 2027 while nothing is recorded), replacing Finance's not_registered
/// defaults in either registration order; every failure is Unavailable, never "not posted" and never a day. SENTETIK: no
/// database, no HTTP.
/// </summary>
public sealed class FinanceOpeningLateTransferHostAdapterTests
{
    private static readonly Guid Company = TestCompanyIds.CompanyA;
    private static readonly DateOnly OpeningDate = new(2026, 12, 31);

    [Fact]
    public void The_host_replaces_both_finance_defaults_whichever_registers_first()
    {
        var financeFirst = new ServiceCollection();
        financeFirst.AddFinanceServices();
        financeFirst.AddTrainCompletionOwnerBindings();
        var hostFirst = new ServiceCollection();
        hostFirst.AddTrainCompletionOwnerBindings();
        hostFirst.AddFinanceServices();
        foreach (var services in new[] { financeFirst, hostFirst })
        {
            Assert.Equal(typeof(AccountingFinanceOpeningJournalGatePortV1),
                Assert.Single(services, item => item.ServiceType == typeof(IFinanceOpeningJournalGateReadPortV1)).ImplementationType);
            Assert.Equal(typeof(SettingsFinanceOpeningLateTransferDeadlinePortV1),
                Assert.Single(services, item => item.ServiceType == typeof(IFinanceOpeningLateTransferDeadlineReadPortV1)).ImplementationType);
        }
    }

    [Fact]
    public async Task The_gate_is_not_posted_without_an_opening_journal_and_unavailable_when_accounting_cannot_be_read()
    {
        Assert.Equal(FinanceOpeningJournalGateAnswerV1.NotPosted, await Gate([], Periods.Covering(null)).ReadAsync(Company));
        Assert.Equal(FinanceOpeningJournalGateStatusV1.Unavailable,
            (await new AccountingFinanceOpeningJournalGatePortV1(new Openings(null), Periods.Covering(null), Resolved()).ReadAsync(Company)).Status);
        Assert.Equal(FinanceOpeningJournalGateStatusV1.Unavailable, (await Gate(
            [new AccountingOpeningJournalPostedRowV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), OpeningDate)], Periods.Covering(null))
            .ReadAsync(Company)).Status);
        await Assert.ThrowsAsync<ArgumentException>(() => Gate([], Periods.Covering(null)).ReadAsync(TestCompanyIds.CompanyB));
    }

    [Fact]
    public async Task The_gate_answers_the_first_posting_instant_and_the_state_of_its_period_never_assuming_open()
    {
        var first = new DateTimeOffset(2027, 1, 3, 8, 0, 0, TimeSpan.Zero);
        AccountingOpeningJournalPostedRowV1[] posted =
        [
            new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), OpeningDate) { StoredAtUtc = first.AddHours(2) },
            new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), OpeningDate) { StoredAtUtc = first },
        ];
        var open = await Gate(posted, Periods.Covering(Period(closed: false))).ReadAsync(Company);
        Assert.Equal(new FinanceOpeningJournalGateAnswerV1(FinanceOpeningJournalGateStatusV1.Posted, first, OpeningDate,
            FinanceOpeningJournalPeriodStateV1.Open, null), open);
        Assert.Equal(FinanceOpeningJournalPeriodStateV1.NotOpen,
            (await Gate(posted, Periods.Covering(Period(closed: true))).ReadAsync(Company)).PeriodState);
        Assert.Equal(FinanceOpeningJournalPeriodStateV1.Unknown, (await Gate(posted, Periods.Covering(null)).ReadAsync(Company)).PeriodState);
        Assert.Equal(FinanceOpeningJournalPeriodStateV1.Unknown, (await Gate(posted, Periods.Throwing()).ReadAsync(Company)).PeriodState);
    }

    [Fact]
    public async Task The_last_day_is_the_settings_default_and_unavailable_when_settings_refuses()
    {
        // The setting's version goes with the day: without it no late-day proposal could be pinned (FNS-D310).
        Assert.Equal(new FinanceOpeningLateTransferDeadlineAnswerV1(FinanceOpeningLateTransferDeadlineStatusV1.Found, new DateOnly(2027, 1, 15),
            null, SettingsVersion: 0), await new SettingsFinanceOpeningLateTransferDeadlinePortV1(new Deadline(Company, null)).ReadAsync(Company));
        Assert.Equal(new DateOnly(2027, 1, 15), SettingsFinanceOpeningLateTransferDefaultsV1.DecidedDefaultLastDay);
        Assert.Equal(FinanceOpeningLateTransferDeadlineStatusV1.Unavailable, (await new SettingsFinanceOpeningLateTransferDeadlinePortV1(
            new Deadline(Company, new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.AccessDenied))).ReadAsync(Company)).Status);
        Assert.Equal(FinanceOpeningLateTransferDeadlineStatusV1.Unavailable, (await new SettingsFinanceOpeningLateTransferDeadlinePortV1(
            new Deadline(TestCompanyIds.CompanyB, null)).ReadAsync(Company)).Status);
    }

    private static AccountingFinanceOpeningJournalGatePortV1 Gate(IReadOnlyList<AccountingOpeningJournalPostedRowV1> posted,
        IAccountingPeriodStore periods) => new(new Openings(posted), periods, Resolved());

    private static CompanyContext Resolved()
    {
        var company = new CompanyContext();
        company.Set(Company);
        return company;
    }

    private static AccountingPeriodRecord Period(bool closed)
    {
        var preparer = Guid.NewGuid();
        var approver = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        return new AccountingPeriodRecord(AccountingPeriod.Restore(Guid.NewGuid(), Company, new DateOnly(2026, 12, 1), OpeningDate, preparer,
            at, approver, at.AddHours(1), closed ? preparer : null, closed ? at.AddDays(40) : null), 1);
    }

    private sealed class Openings(IReadOnlyList<AccountingOpeningJournalPostedRowV1>? posted) : IAccountingOpeningJournalLedgerReadV1
    {
        public Task<IReadOnlyList<AccountingOpeningJournalPostedRowV1>> ListPostedAsync(CancellationToken cancellationToken = default) =>
            posted is null ? throw new InvalidOperationException("SENTETIK") : Task.FromResult(posted);

        public Task<IReadOnlyList<AccountingOpeningJournalPendingRowV1>> ListPendingDraftsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AccountingOpeningJournalPendingRowV1>>([]);
    }

    private sealed class Deadline(Guid company, Exception? failure) : ISettingsFinanceOpeningLateTransferDeadlineProviderV1
    {
        public Task<SettingsFinanceOpeningLateTransferDeadlineV1> GetOpeningLateTransferDeadlineAsync(Guid companyId,
            CancellationToken cancellationToken = default) => failure is not null ? throw failure
            : Task.FromResult(new SettingsFinanceOpeningLateTransferDeadlineV1(company,
                SettingsFinanceOpeningLateTransferDefaultsV1.DecidedDefaultLastDay, 0));
    }

    /// <summary>SENTETIK period store: only the covering read answers; every other member is not used by the gate.</summary>
    public class Periods : DispatchProxy
    {
        private AccountingPeriodRecord? record;
        private bool throws;

        internal static IAccountingPeriodStore Covering(AccountingPeriodRecord? record)
        {
            var proxy = Create<IAccountingPeriodStore, Periods>();
            ((Periods)(object)proxy).record = record;
            return proxy;
        }

        internal static IAccountingPeriodStore Throwing()
        {
            var proxy = Create<IAccountingPeriodStore, Periods>();
            ((Periods)(object)proxy).throws = true;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == nameof(IAccountingPeriodStore.FindPeriodCoveringAsync)
                ? throws ? Task.FromException<AccountingPeriodRecord?>(new InvalidOperationException("SENTETIK")) : Task.FromResult(record)
                : throw new NotSupportedException(targetMethod?.Name);
    }
}
