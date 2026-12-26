using GoymenERP.Api.SettingsRuntime;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-15 (K3-REVIEW-A P2-1 on #1480): the host money source tells "no profile in force" (a business answer stored under the
/// key) from a Settings failure or malformed answer (503, never stored) and from an access denial (403).
/// </summary>
public sealed class OrganizationFixedAssetMoneySourceTests
{
    private static readonly Guid Company = Guid.Parse("0f1a0000-0000-4000-8000-000000000001");
    private static readonly Guid Currency = Guid.Parse("0f1a0000-0000-4000-8000-000000000002");
    private static readonly DateOnly On = new(2026, 12, 19);

    [Theory]
    [InlineData(SettingsPrerequisiteCodesV1.MoneyProfileNotFound, OrganizationFixedAssetMoneyOutcomeV1.NotFound)]
    [InlineData("settings_provider_unavailable", OrganizationFixedAssetMoneyOutcomeV1.Unavailable)]
    [InlineData("settings_profile_invalid", OrganizationFixedAssetMoneyOutcomeV1.Unavailable)]
    public async Task A_Settings_refusal_is_not_found_only_when_no_profile_exists(string code, OrganizationFixedAssetMoneyOutcomeV1 expected)
    {
        var source = new OrganizationFixedAssetMoneySourceV1(new Provider(() => throw new SettingsPrerequisiteException(code)));
        var answer = await source.GetAsync(Company, Currency, On, CancellationToken.None);
        Assert.Equal((expected, (OrganizationFixedAssetMoneyProfileV1?)null), (answer.Outcome, answer.Profile));
    }

    [Fact]
    public async Task A_Settings_access_denial_is_unauthorized()
    {
        var source = new OrganizationFixedAssetMoneySourceV1(new Provider(() => throw new SettingsPrerequisiteException("settings_access_denied")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => source.GetAsync(Company, Currency, On, CancellationToken.None));
    }

    [Fact]
    public async Task Only_an_active_profile_of_the_same_company_in_force_on_the_date_is_found()
    {
        var good = Profile(Company, isActive: true, from: On.AddDays(-1), through: null, scale: 2);
        Assert.Equal((OrganizationFixedAssetMoneyOutcomeV1.Found, 2), await Answer(good));
        Assert.Equal((OrganizationFixedAssetMoneyOutcomeV1.NotFound, -1), await Answer(good with { IsActive = false }));
        Assert.Equal((OrganizationFixedAssetMoneyOutcomeV1.NotFound, -1), await Answer(good with { EffectiveFrom = On.AddDays(1) }));
        Assert.Equal((OrganizationFixedAssetMoneyOutcomeV1.NotFound, -1), await Answer(good with { EffectiveThrough = On.AddDays(-1) }));
        Assert.Equal((OrganizationFixedAssetMoneyOutcomeV1.Unavailable, -1), await Answer(good with { CompanyId = Guid.NewGuid() }));
        Assert.Equal((OrganizationFixedAssetMoneyOutcomeV1.Unavailable, -1), await Answer(good with { Scale = 29 }));
        Assert.Equal((OrganizationFixedAssetMoneyOutcomeV1.Unavailable, -1), await Answer(good with { Operation = "other.v1" }));
    }

    private static async Task<(OrganizationFixedAssetMoneyOutcomeV1, int)> Answer(MoneyProfileV1 profile)
    {
        var answer = await new OrganizationFixedAssetMoneySourceV1(new Provider(() => profile)).GetAsync(Company, Currency, On, CancellationToken.None);
        return (answer.Outcome, answer.Profile?.Scale ?? -1);
    }

    private static MoneyProfileV1 Profile(Guid company, bool isActive, DateOnly from, DateOnly? through, int scale) =>
        new(company, Currency, "TRY", OrganizationFixedAssetAcquisitionV1.OperationV1, new ProfileVersionV1(Guid.NewGuid(), 1), scale,
            isActive, from, through);

    private sealed class Provider(Func<MoneyProfileV1> answer) : ISettingsPrerequisiteProvider
    {
        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => Task.FromResult(answer());

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
