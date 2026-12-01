using System.Net;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.WorkInbox;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class PurchasingReceiptReversalHttpAcceptanceTests
{
    private const string OwnerFollowUpsPath = "/api/v1/work/owner-follow-ups";

    [Fact]
    public async Task Owner_follow_up_HTTP_reaches_actual_native_owner_with_only_current_decide_and_no_task_or_invoice_browse_grant()
    {
        var authority = new OwnerFollowUpHttpAuthority();
        using var host = OwnerFollowUpHost(authority); using var client = CreateClient(host);
        using var response = await client.GetAsync(OwnerFollowUpsPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); AssertPrivateNoStore(response);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(CompanyA, body.RootElement.GetProperty("companyId").GetGuid());
        Assert.Empty(body.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("nextCursor").ValueKind);
        Assert.True(authority.Calls >= 2);
        Assert.All(authority.Permissions, permission => Assert.Equal(PurchaseUnorderedCommercialReviewContractV1.Permission, permission));
        using var scope = host.Services.CreateScope();
        Assert.IsType<PurchaseUnorderedCommercialFollowUpReadV1>(scope.ServiceProvider.GetRequiredService<IPurchaseUnorderedCommercialFollowUpReadV1>());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Owner_follow_up_HTTP_current_decide_denial_or_late_revocation_releases_no_source(bool revokeLate)
    {
        var authority = new OwnerFollowUpHttpAuthority { Granted = revokeLate, RevokeAtCall = revokeLate ? 2 : null };
        using var host = OwnerFollowUpHost(authority); using var client = CreateClient(host);
        using var response = await client.GetAsync(OwnerFollowUpsPath);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode); AssertPrivateNoStore(response);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("items", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("invoiceId", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("acceptanceId", body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(revokeLate ? 2 : 1, authority.Calls);
    }

    [Fact]
    public async Task Owner_follow_up_HTTP_does_not_carry_company_A_authority_to_another_current_company()
    {
        var authority = new OwnerFollowUpHttpAuthority();
        using var host = OwnerFollowUpHost(authority);
        using var client = CreateClient(host, TestUsers.CompanyB, TestCompanyIds.CompanyB);
        using var response = await client.GetAsync(OwnerFollowUpsPath);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(CompanyA.ToString("D"), await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("?companyId=foreign")] [InlineData("?cursor=a&cursor=b")]
    public async Task Owner_follow_up_HTTP_does_not_accept_context_overrides_or_ambiguous_continuation(string query)
    {
        var authority = new OwnerFollowUpHttpAuthority();
        using var host = OwnerFollowUpHost(authority); using var client = CreateClient(host);
        using var response = await client.GetAsync(OwnerFollowUpsPath + query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode); AssertPrivateNoStore(response);
        Assert.Equal(0, authority.Calls);
    }

    [Fact]
    public async Task Owner_follow_up_HTTP_native_continuation_parser_refuses_fabricated_source_context_after_authority_check()
    {
        var authority = new OwnerFollowUpHttpAuthority();
        using var host = OwnerFollowUpHost(authority); using var client = CreateClient(host);
        using var response = await client.GetAsync(OwnerFollowUpsPath + "?cursor=not-a-native-source-cursor");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode); AssertPrivateNoStore(response);
        Assert.Equal(1, authority.Calls);
    }

    // Real host route -> native owner -> actual company-filtered InMemory context. No SQL acceptance claim.
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> OwnerFollowUpHost(OwnerFollowUpHttpAuthority authority) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IErpAuthorityRevalidationService>();
            services.AddSingleton<IErpAuthorityRevalidationService>(authority);
        }));
    private sealed class OwnerFollowUpHttpAuthority : IErpAuthorityRevalidationService
    {
        public bool Granted = true; public int? RevokeAtCall; public int Calls;
        public List<string> Permissions { get; } = [];
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default)
        {
            Calls++; Permissions.Add(permission);
            var allowed = Granted && (RevokeAtCall is null || Calls < RevokeAtCall)
                && companyId == CompanyA && permission == PurchaseUnorderedCommercialReviewContractV1.Permission;
            return Task.FromResult(new PermissionScope(allowed, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
}
