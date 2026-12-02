using GoymenERP.Api.OrganizationRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Organization.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>Synthetic owner ports exercise disclosure fences, not real SQL or bootstrap acceptance.</summary>
public sealed class CompanySetupStatusReaderV1Tests
{
    private static readonly Guid Actor = Guid.NewGuid(), Company = Guid.NewGuid();
    [Fact]
    public async Task Missing_context_and_unregistered_host_owners_are_unknown_not_ready()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var owner = new Companies(); var authority = new Authority();
        var reader = new CompanySetupStatusReaderV1(owner, authority, new User(), new CompanyContext(), services, TimeProvider.System);
        var result = await reader.ReadAsync(0);
        var item = Assert.Single(result.Items);
        Assert.Equal("ContextUnavailable", item.HolidayCalendar);
        Assert.Equal("9007199254740993", item.Version);
        Assert.Null(result.Host.ProductRuntimeEnabled);
        Assert.Null(result.Host.OutboxDispatcherEnabled);
        Assert.Null(result.Host.AccountingAdmissionEnabled);
        Assert.Equal(2, owner.Reads);
    }
    [Fact]
    public async Task Missing_group_authority_does_not_read_the_company_owner()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var owner = new Companies();
        var reader = new CompanySetupStatusReaderV1(owner, new Authority { Fault = "revoked" }, new User(), new CompanyContext(), services, TimeProvider.System);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ReadAsync(0));
        Assert.Equal(0, owner.Reads);
    }
    [Theory]
    [InlineData("revoked")]
    [InlineData("revision")]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task Late_scope_or_owner_change_refuses_the_entire_observation(string fault)
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var authority = new Authority(); var owner = new Companies();
        owner.AfterRead = () => { if (owner.Reads == 2) { if (fault == "company") owner.Changed = true; else authority.Fault = fault; } };
        var reader = new CompanySetupStatusReaderV1(owner, authority, new User(), new CompanyContext(), services, TimeProvider.System);
        if (fault == "company") await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync(0));
        else await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ReadAsync(0));
    }
    private sealed class Authority : ICompanySetupGroupAuthorityV1
    {
        internal string? Fault;
        public Task<CompanySetupGroupAuthoritySnapshotV1> ReadAsync(CompanySetupGroupOperationV1 operation, CancellationToken cancellationToken = default)
            => Task.FromResult(new CompanySetupGroupAuthoritySnapshotV1(Fault != "revoked", operation, Fault == "actor" ? Guid.NewGuid() : Actor, Fault == "revision" ? "2" : "1"));
    }
    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string UserId => Actor.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>();
        public bool CanAccessCompany(Guid companyId) => false;
    }
    private sealed class Companies : IOrganizationCompanyOpeningV1
    {
        internal int Reads; internal bool Changed; internal Action? AfterRead;
        public Task<CompanySetupStatusCompaniesV1> ReadStatusCompaniesAsync(int pageIndex, CancellationToken cancellationToken = default)
        {
            Reads++; AfterRead?.Invoke();
            return Task.FromResult(new CompanySetupStatusCompaniesV1(pageIndex, false,
                [new(Company, "SENTETIK", "SENTETIK company", "Active", Changed ? 9007199254740994 : 9007199254740993)]));
        }
        public Task<CompanySetupCapabilitiesV1> ReadCapabilitiesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<CompanySetupCompanyV1>> ReadPendingAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<CompanyOpeningResultV1> OpenAsync(OpenCompanyV1 request, CompanyOpeningMetadataV1 metadata, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
