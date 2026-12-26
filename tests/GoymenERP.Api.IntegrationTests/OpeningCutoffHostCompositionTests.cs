using GoymenERP.Api.AccountingRuntime;
using GoymenERP.Api.Shell;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Q-19 küçük paket (a) parça 3: the real host composition answers Finance's opening cutoff read from Accounting's approved
/// definition, never from Finance's not_registered default (which would stop every dated Finance write with 503), in either
/// registration order. SENTETIK: no database, no host, no HTTP — only the registration semantics.
/// </summary>
public sealed class OpeningCutoffHostCompositionTests
{
    [Fact]
    public void The_host_replaces_the_finance_default_cutoff_read_whichever_registers_first()
    {
        var financeFirst = new ServiceCollection();
        financeFirst.AddFinanceServices();
        financeFirst.AddTrainCompletionOwnerBindings();
        var hostFirst = new ServiceCollection();
        hostFirst.AddTrainCompletionOwnerBindings();
        hostFirst.AddFinanceServices();

        foreach (var services in new[] { financeFirst, hostFirst })
        {
            var cutoff = Assert.Single(services, item => item.ServiceType == typeof(IFinanceOpeningCutoffDateReadPortV1));
            Assert.Equal(typeof(AccountingFinanceOpeningCutoffDatePortV1), cutoff.ImplementationType);
            Assert.Equal(ServiceLifetime.Scoped, cutoff.Lifetime);
            var dependence = Assert.Single(services, item => item.ServiceType == typeof(IAccountingOpeningCutoffDependencePortV1));
            Assert.Equal(typeof(FinanceAccountingOpeningCutoffDependencePortV1), dependence.ImplementationType);
            // Finance owns the real count of cutoff-dependent acceptances; its own port is registered once, never missing.
            Assert.Single(services, item => item.ServiceType == typeof(IFinanceOpeningCutoffDependentAcceptanceReadPortV1));
            // YOL-D259: without this adapter the cut-off guard answers 503 to every opening record on or before the cut-off.
            Assert.Equal(typeof(AccountingFinanceOpeningReleasePortV1),
                Assert.Single(services, item => item.ServiceType == typeof(IFinanceOpeningReleaseReadPortV1)).ImplementationType);
            Assert.Equal(typeof(InventoryAccountingOpeningCountDatesPortV1),
                Assert.Single(services, item => item.ServiceType == typeof(IAccountingOpeningCountDatesPortV1)).ImplementationType);
        }
    }

    [Fact]
    public async Task The_real_host_resolves_the_accounting_backed_cutoff_read_and_finances_dependent_acceptance_port()
    {
        // Program.cs as it runs (in-memory test host, no SQL): Finance's cutoff read is the Accounting-backed adapter, never
        // the not_registered default; Accounting's dependence port wraps Finance's own real dependent-acceptance read.
        await using var factory = new GoymenErpApiFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        Assert.IsType<AccountingFinanceOpeningCutoffDatePortV1>(provider.GetRequiredService<IFinanceOpeningCutoffDateReadPortV1>());
        Assert.IsType<FinanceAccountingOpeningCutoffDependencePortV1>(provider.GetRequiredService<IAccountingOpeningCutoffDependencePortV1>());
        Assert.IsType<FinanceOpeningCutoffDependentAcceptanceReadPort>(
            provider.GetRequiredService<IFinanceOpeningCutoffDependentAcceptanceReadPortV1>());
        Assert.IsType<AccountingFinanceOpeningReleasePortV1>(provider.GetRequiredService<IFinanceOpeningReleaseReadPortV1>());
    }

    /// <summary>
    /// The one place that could open a cut-off silently: whatever keeps Finance from telling (a failure, no answer, its own
    /// "not known", or a refusal without a count) reaches Accounting as unknown, never as "nothing stands in the way".
    /// </summary>
    [Fact]
    public async Task What_Finance_could_not_tell_reaches_Accounting_as_unknown_and_never_as_nothing_in_the_way()
    {
        var day = new DateOnly(2026, 12, 31);
        var first = new DateOnly(2027, 1, 2);
        Func<FinanceCutoffDependentAcceptancesV1>[] unreadable =
        [
            () => throw new InvalidOperationException("SENTETIK okuma hatası"),
            () => null!,
            () => new(false, 0, null, null),
            () => new(false, 3, first, first),
            () => new(true, 0, null, null, DatedRecords: 2, EarliestRecordOn: first),
        ];
        foreach (var inForce in new DateOnly?[] { null, day.AddDays(-1) })
        {
            foreach (var read in unreadable)
                Assert.Equal(AccountingOpeningCutoffDependenceAnswerV1.Unknown, await AskAsync(read, inForce));

            // The readable answers beside them: nothing in the way, invoices, dated records and approved openings.
            Assert.Equal(new AccountingOpeningCutoffDependenceAnswerV1(true, 0, null, null),
                await AskAsync(() => new(true, 0, null, null), inForce));
            Assert.Equal(new AccountingOpeningCutoffDependenceAnswerV1(true, 1, first, first),
                await AskAsync(() => new(true, 1, first, first), inForce));
            Assert.Equal(new AccountingOpeningCutoffDependenceAnswerV1(true, 2, first, first, AccountingOpeningCutoffCodesV1.FinanceDatedRecords),
                await AskAsync(() => new(true, 0, null, null, DatedRecords: 2, EarliestRecordOn: first, LatestRecordOn: first), inForce));
            Assert.Equal(new AccountingOpeningCutoffDependenceAnswerV1(true, 4, null, null, AccountingOpeningCutoffCodesV1.FinanceApprovedOpenings),
                await AskAsync(() => new(true, 0, null, null, ApprovedOpenings: 4), inForce));
        }

        Task<AccountingOpeningCutoffDependenceAnswerV1> AskAsync(Func<FinanceCutoffDependentAcceptancesV1> read, DateOnly? inForce) =>
            new FinanceAccountingOpeningCutoffDependencePortV1(new SyntheticAcceptances(read)).ReadAsync(Guid.NewGuid(), inForce, day);
    }

    private sealed class SyntheticAcceptances(Func<FinanceCutoffDependentAcceptancesV1> read) : IFinanceOpeningCutoffDependentAcceptanceReadPortV1
    {
        public async Task<FinanceCutoffDependentAcceptancesV1> ReadAsync(Guid companyId, DateOnly? newCutoff, CancellationToken ct = default)
        {
            await Task.Yield();
            return read();
        }
    }

    [Theory]
    [InlineData(AccountingOpeningReleaseStateV1.NotReleased, FinanceOpeningReleaseStateV1.NotReleased)]
    [InlineData(AccountingOpeningReleaseStateV1.Released, FinanceOpeningReleaseStateV1.Released)]
    [InlineData(AccountingOpeningReleaseStateV1.Unavailable, FinanceOpeningReleaseStateV1.Unavailable)]
    [InlineData((AccountingOpeningReleaseStateV1)0, FinanceOpeningReleaseStateV1.Unavailable)]
    [InlineData((AccountingOpeningReleaseStateV1)99, FinanceOpeningReleaseStateV1.Unavailable)]
    public void The_release_answer_is_translated_and_an_unknown_one_is_unavailable(
        AccountingOpeningReleaseStateV1 accounting, FinanceOpeningReleaseStateV1 finance) =>
        Assert.Equal(finance, AccountingFinanceOpeningReleasePortV1.Translate(accounting));
}
