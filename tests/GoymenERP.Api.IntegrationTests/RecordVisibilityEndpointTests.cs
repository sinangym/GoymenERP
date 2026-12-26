using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-006: the read behind the "only your own records" sentence. Every value is SENTETIK.</summary>
public sealed class RecordVisibilityEndpointTests
{
    private static readonly Guid Company = Guid.Parse("a0000000-0000-4000-8000-000000000001");

    // Catalogued names stand in for the three proposed ones, which nobody can hold before the role decision.
    private static readonly (string, string)[] Known =
        [("sales", ErpPermissions.SalesDraftsRead), ("purchasing", ErpPermissions.PurchasingOrdersRead), ("logistics", ErpPermissions.SalesInvoicesRead)];

    [Fact]
    public async Task Only_a_company_wide_grant_leaves_a_module_unmarked()
    {
        var (status, body) = await AskAsync(app => RecordVisibilityEndpoints.Map(app, Known), permission =>
            permission == ErpPermissions.SalesDraftsRead ? Scope(true) : permission == ErpPermissions.PurchasingOrdersRead ? Scope(false) : PermissionScope.Denied);
        Assert.Equal(HttpStatusCode.OK, status);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(["companyId", "narrowedModules"], json.RootElement.EnumerateObject().Select(member => member.Name));
        Assert.Equal(Company, json.RootElement.GetProperty("companyId").GetGuid());
        Assert.Equal(["purchasing", "logistics"], json.RootElement.GetProperty("narrowedModules").EnumerateArray().Select(value => value.GetString()));
    }

    [Fact]
    public async Task While_the_names_are_not_catalogued_no_list_is_called_narrowed()
    {
        var (status, body) = await AskAsync(app => app.MapRecordVisibilityV1(), _ => PermissionScope.Denied);
        Assert.Equal((HttpStatusCode.OK, $$"""{"companyId":"{{Company}}","narrowedModules":[]}"""), (status, body));
    }

    [Fact]
    public async Task A_failing_authority_read_is_said_and_not_answered_as_unmarked()
    {
        var (status, body) = await AskAsync(app => RecordVisibilityEndpoints.Map(app, Known), _ => throw new InvalidOperationException("SENTETIK"));
        Assert.Equal((HttpStatusCode.ServiceUnavailable, ""), (status, body));
    }

    private static PermissionScope Scope(bool companyWide) => new(true, companyWide, new HashSet<string> { "SENTETIK" }, new HashSet<Guid>(),
        new HashSet<Guid>(), new HashSet<Guid>());

    private static async Task<(HttpStatusCode, string)> AskAsync(Action<IEndpointRouteBuilder> map, Func<string, PermissionScope> grant)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthorization(options => options.DefaultPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
            .RequireAssertion(_ => true).Build());
        builder.Services.AddScoped<ICompanyContext, FixedCompany>();
        builder.Services.AddSingleton<ICurrentUser, FixedUser>();
        builder.Services.AddSingleton<IErpAuthorityRevalidationService>(new Authority(grant));
        await using var app = builder.Build();
        app.UseAuthorization();
        map(app);
        await app.StartAsync();
        using var response = await app.GetTestClient().GetAsync("/api/v1/record-visibility");
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private sealed class Authority(Func<string, PermissionScope> grant) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(companyId == Company ? grant(permission) : PermissionScope.Denied);
    }

    private sealed class FixedCompany : ICompanyContext
    {
        public bool IsResolved => true;
        public Guid CompanyId => Company;
        public void Set(Guid companyId) => throw new NotSupportedException();
    }

    private sealed class FixedUser : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "f0420000-0000-4000-8000-000000000001";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }
}
