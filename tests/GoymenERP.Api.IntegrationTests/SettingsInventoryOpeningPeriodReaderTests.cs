using GoymenERP.Api.Shell;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The host adapter answering Inventory's opening period reader from the same Settings opening period key Finance reads. It
/// never assumes the period open. As Finance: no recorded period ("Dönem kaydı girilmemiş"), a refused or failing read,
/// another company's answer, a version-0 answer or an empty company is <see cref="InventoryOpeningPeriodAnswerV1.NotAvailable"/>
/// (503 for the commands); only a recorded closed period is Closed (409).
/// </summary>
public sealed class SettingsInventoryOpeningPeriodReaderTests
{
    private static readonly Guid CompanyId = Guid.NewGuid();

    [Fact]
    public async Task Open_and_closed_are_answered_with_the_settings_version_and_no_recorded_period_is_not_available()
    {
        var open = await Reader(new(CompanyId, FinanceOpeningPeriodStateV1.Open, 3)).ReadAsync(CompanyId, CancellationToken.None);
        var closed = await Reader(new(CompanyId, FinanceOpeningPeriodStateV1.Closed, 4)).ReadAsync(CompanyId, CancellationToken.None);
        var never = await Reader(new(CompanyId, FinanceOpeningPeriodStateV1.NotRecorded, 0)).ReadAsync(CompanyId, CancellationToken.None);

        Assert.Equal((InventoryOpeningPeriodStateV1.Open, new SettingsFinancePolicyV1(CompanyId, FinanceOpeningPeriodStateV1.Open, 3).VersionText),
            (open.State, open.Version));
        Assert.Equal(InventoryOpeningPeriodStateV1.Closed, closed.State);
        Assert.NotEqual(open.Version, closed.Version);
        Assert.Equal(InventoryOpeningPeriodAnswerV1.NotAvailable, never);
    }

    [Theory]
    [InlineData(CompanyPolicyProblemCodesV1.AccessDenied)]
    [InlineData(CompanyPolicyProblemCodesV1.ProviderUnavailable)]
    [InlineData(CompanyPolicyProblemCodesV1.ProfileInvalid)]
    [InlineData(null)]
    public async Task A_refused_or_failing_read_is_not_available(string? prerequisiteCode)
    {
        var reader = new SettingsInventoryOpeningPeriodReader(new FakePolicies(_ => throw (prerequisiteCode is null
            ? (Exception)new InvalidOperationException("SENTETIK hata")
            : new SettingsPrerequisiteException(prerequisiteCode))));

        Assert.Equal(InventoryOpeningPeriodAnswerV1.NotAvailable, await reader.ReadAsync(CompanyId, CancellationToken.None));
    }

    [Fact]
    public async Task Another_companys_answer_an_open_version_zero_or_an_empty_company_is_not_available()
    {
        var called = false;
        var emptyCompany = new SettingsInventoryOpeningPeriodReader(new FakePolicies(_ =>
        {
            called = true;
            return new SettingsFinancePolicyV1(Guid.Empty, FinanceOpeningPeriodStateV1.Open, 1);
        }));

        Assert.Equal(InventoryOpeningPeriodAnswerV1.NotAvailable,
            await Reader(new(Guid.NewGuid(), FinanceOpeningPeriodStateV1.Open, 1)).ReadAsync(CompanyId, CancellationToken.None));
        Assert.Equal(InventoryOpeningPeriodAnswerV1.NotAvailable,
            await Reader(new(CompanyId, FinanceOpeningPeriodStateV1.Open, 0)).ReadAsync(CompanyId, CancellationToken.None));
        Assert.Equal(InventoryOpeningPeriodAnswerV1.NotAvailable, await emptyCompany.ReadAsync(Guid.Empty, CancellationToken.None));
        Assert.False(called);
    }

    [Fact]
    public async Task Cancellation_propagates()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var reader = new SettingsInventoryOpeningPeriodReader(new FakePolicies(token =>
        {
            token.ThrowIfCancellationRequested();
            return new SettingsFinancePolicyV1(CompanyId, FinanceOpeningPeriodStateV1.Open, 1);
        }));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(CompanyId, cancellation.Token));
    }

    private static SettingsInventoryOpeningPeriodReader Reader(SettingsFinancePolicyV1 answer) => new(new FakePolicies(_ => answer));

    private sealed class FakePolicies(Func<CancellationToken, SettingsFinancePolicyV1> answer) : ISettingsFinancePolicyProviderV1
    {
        public Task<SettingsFinancePolicyV1> GetFinancePolicyAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(answer(cancellationToken));
    }
}
