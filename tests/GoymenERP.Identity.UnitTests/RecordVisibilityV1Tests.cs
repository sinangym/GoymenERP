using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Identity.UnitTests;

/// <summary>AG-006 / ROL-D60: none / own / all, measured by a permission and never by a role name. SENTETIK / NOT_ENV.</summary>
public sealed class RecordVisibilityV1Tests
{
    private const string Known = ErpPermissions.OrganizationContextRead;
    private const string Actor = "SENTETIK-rep-1";
    private static readonly Guid Company = Guid.Parse("7d1f0c52-0000-4000-8000-000000000001");

    [Fact]
    public void Own_sees_a_record_the_actor_prepared_or_is_responsible_for_and_no_other()
    {
        var own = RecordVisibilityV1.Own(Actor);

        Assert.True(own.Sees(Actor));
        Assert.True(own.Sees("SENTETIK-rep-2", Actor));
        Assert.False(own.Sees("SENTETIK-rep-2", null));
        Assert.False(own.Sees(Actor + " "));
        Assert.False(own.Sees());
    }

    [Fact]
    public void An_unknown_actor_owns_nothing_even_a_record_without_an_owner()
    {
        Assert.Same(RecordVisibilityV1.None, RecordVisibilityV1.Own(null));
        Assert.Same(RecordVisibilityV1.None, RecordVisibilityV1.Own(" "));
        Assert.False(RecordVisibilityV1.None.Sees(null, " ", Actor));
        Assert.True(RecordVisibilityV1.All.Sees(null, "SENTETIK-rep-2"));
    }

    [Theory]
    [InlineData(true, true, RecordVisibilityKindV1.All)]
    [InlineData(true, false, RecordVisibilityKindV1.Own)]
    [InlineData(false, true, RecordVisibilityKindV1.Own)]
    [InlineData(false, false, RecordVisibilityKindV1.Own)]
    public async Task Only_a_company_wide_grant_of_the_all_records_name_opens_every_record(bool granted, bool companyWide,
        RecordVisibilityKindV1 expected)
    {
        var authority = new Authority(granted, companyWide);

        var visibility = await RecordVisibilityV1.MeasureAsync(authority, Known, Company, Actor);

        Assert.Equal((expected, true), (visibility.Kind, visibility.IsEnforced));
        Assert.Equal((Known, Company), Assert.Single(authority.Asked));
    }

    [Fact]
    public async Task A_name_outside_the_catalogue_is_reported_as_not_activated_and_an_unbound_name_stays_narrow()
    {
        var authority = new Authority(true, true);

        var uncatalogued = await RecordVisibilityV1.MeasureAsync(authority, "sentetik.records.all.read", Company, Actor);
        var unbound = await RecordVisibilityV1.MeasureAsync(authority, null, Company, Actor);

        Assert.Same(RecordVisibilityV1.NotActivated, uncatalogued);
        Assert.False(uncatalogued.IsEnforced);
        Assert.Equal(RecordVisibilityKindV1.Own, unbound.Kind);
        Assert.Empty(authority.Asked);
        Assert.Equal(["sentetik.records.all.read"],
            RecordVisibilityV1.NotActivatedNames([Known, "sentetik.records.all.read", "sentetik.records.all.read"]));
    }

    [Fact]
    public async Task Without_a_company_or_an_actor_nothing_is_visible_and_nothing_is_asked()
    {
        var authority = new Authority(true, true);

        Assert.Same(RecordVisibilityV1.None, await RecordVisibilityV1.MeasureAsync(authority, Known, Guid.Empty, Actor));
        Assert.Same(RecordVisibilityV1.None, await RecordVisibilityV1.MeasureAsync(authority, Known, Company, " "));
        Assert.Empty(authority.Asked);
    }

    [Fact]
    public async Task A_failing_authority_read_propagates_instead_of_answering_a_scope()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RecordVisibilityV1.MeasureAsync(new Authority(true, true) { Fails = true }, Known, Company, Actor));
    }

    private sealed class Authority(bool granted, bool companyWide) : IErpAuthorityRevalidationService
    {
        public bool Fails { get; init; }
        public List<(string Permission, Guid Company)> Asked { get; } = [];

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            if (Fails) throw new InvalidOperationException("synthetic authority failure");
            Asked.Add((permission, companyId));
            return Task.FromResult(PermissionScope.Denied with { IsGranted = granted, IsCompanyWide = companyWide });
        }
    }
}
