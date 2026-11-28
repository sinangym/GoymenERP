using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ProductContracts = GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed class PurchasingProductCandidateHttpAcceptanceTests(GoymenErpApiFactory factory)
    : IClassFixture<GoymenErpApiFactory>
{
    private static readonly DateOnly EffectiveOn = new(2026, 9, 23);
    private static readonly Guid ProductId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly Guid UnitId = Guid.Parse("88888888-8888-8888-8888-888888888888");
    private static readonly Guid ProfileId = Guid.Parse("99999999-9999-9999-9999-999999999999");

    [Fact]
    public async Task Unordered_form_permission_admits_only_the_dedicated_bounded_candidate_path_not_general_order_creation()
    {
        var authority = new ControlledAuthority { AllowedPermission = PurchasingPermissionManifestV1.GoodsReceiptsRecord };
        var owner = new StubCandidates(new([new(ProductId, "7", "PRD-7", "Bant", UnitId, "kg", ProfileId, "3")], false));
        using var host = CreateHost(authority, owner); using var client = CreateClient(host);
        using var response = await client.GetAsync(PurchasingProductCandidateEndpoints.UnorderedPath + "?effectiveOn=2026-09-23&limit=12");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); AssertPrivateNoStore(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "productId", "productVersion", "code", "name", "unitId", "unitCode", "profileId", "profileVersion" },
            Assert.Single(json.RootElement.GetProperty("items").EnumerateArray()).EnumerateObject().Select(p => p.Name));
        Assert.Single(owner.Queries);
        using var ordinary = await client.GetAsync(PurchasingProductCandidateEndpoints.Path + "?effectiveOn=2026-09-23");
        Assert.Equal(HttpStatusCode.Forbidden, ordinary.StatusCode); Assert.Single(owner.Queries);
    }

    [Theory]
    [InlineData("ordinary-permission")] [InlineData("scoped")] [InlineData("revoked")]
    public async Task Unordered_form_requires_its_current_company_wide_record_authority(string fault)
    {
        var authority = new ControlledAuthority { AllowedPermission = fault == "ordinary-permission"
            ? PurchasingPermissionManifestV1.OrdersCreate : PurchasingPermissionManifestV1.GoodsReceiptsRecord,
            CompanyWide = fault != "scoped" };
        var owner = new StubCandidates(new([], false)) { During = fault == "revoked" ? () => authority.Granted = false : null };
        using var host = CreateHost(authority, owner); using var client = CreateClient(host);
        using var response = await client.GetAsync(PurchasingProductCandidateEndpoints.UnorderedPath + "?effectiveOn=2026-09-23");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode); AssertPrivateNoStore(response);
        if (fault != "revoked") Assert.Empty(owner.Queries); else Assert.Single(owner.Queries);
    }

    [Fact]
    public async Task Authorized_consumer_gets_exact_purchase_candidates_with_private_no_store()
    {
        var authority = new ControlledAuthority();
        var owner = new StubCandidates(new([
            new(ProductId, "7", "PRD-7", "Bant", UnitId, "kg", ProfileId, "3")
        ], true));
        using var host = CreateHost(authority, owner);
        using var client = CreateClient(host);

        using var response = await client.GetAsync(PurchasingProductCandidateEndpoints.Path
            + "?q=%20BANT%20&effectiveOn=2026-09-23&limit=12");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertPrivateNoStore(response);
        Assert.Equal(new ProductContracts.ProductPurchaseCandidateQueryV1(" BANT ", EffectiveOn, 12), Assert.Single(owner.Queries));
        Assert.True(authority.FreshCalls >= 2);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(document.RootElement.GetProperty("searchWindowFull").GetBoolean());
        var item = Assert.Single(document.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("7", item.GetProperty("productVersion").GetString());
        Assert.Equal(UnitId, item.GetProperty("unitId").GetGuid());
        Assert.Equal("kg", item.GetProperty("unitCode").GetString());
        Assert.Equal("3", item.GetProperty("profileVersion").GetString());
    }

    [Fact]
    public async Task Missing_consumer_permission_refuses_before_owner_read()
    {
        var authority = new ControlledAuthority { Granted = false };
        var owner = new StubCandidates(new([], false));
        using var host = CreateHost(authority, owner);
        using var client = CreateClient(host);

        using var response = await client.GetAsync(PurchasingProductCandidateEndpoints.Path + "?effectiveOn=2026-09-23");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertPrivateNoStore(response);
        Assert.Empty(owner.Queries);
    }

    [Fact]
    public async Task Grant_revoked_after_owner_read_is_refused_without_candidate_disclosure()
    {
        var authority = new ControlledAuthority();
        var owner = new StubCandidates(new([
            new(ProductId, "7", "PRIVATE-CODE", "PRIVATE-NAME", UnitId, "kg", ProfileId, "3")
        ], false)) { During = () => authority.Granted = false };
        using var host = CreateHost(authority, owner);
        using var client = CreateClient(host);

        using var response = await client.GetAsync(PurchasingProductCandidateEndpoints.Path + "?effectiveOn=2026-09-23");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertPrivateNoStore(response);
        Assert.True(authority.FreshCalls >= 2);
        Assert.DoesNotContain("PRIVATE-", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("validation", 400, "validation_failed")]
    [InlineData("unavailable", 503, "service_unavailable")]
    public async Task Owner_failures_are_redacted_at_the_purchasing_boundary(string failure, int status, string code)
    {
        var authority = new ControlledAuthority();
        var owner = new StubCandidates(new([], false)) { Failure = failure };
        using var host = CreateHost(authority, owner);
        using var client = CreateClient(host);

        using var response = await client.GetAsync(PurchasingProductCandidateEndpoints.Path + "?effectiveOn=2026-09-23");

        Assert.Equal(status, (int)response.StatusCode);
        AssertPrivateNoStore(response);
        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        Assert.Equal(code, document.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain("private_owner_detail", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Strict_query_refuses_unknown_or_out_of_range_values_before_owner_read()
    {
        var authority = new ControlledAuthority();
        var owner = new StubCandidates(new([], false));
        using var host = CreateHost(authority, owner);
        using var client = CreateClient(host);

        using var unknown = await client.GetAsync(PurchasingProductCandidateEndpoints.Path
            + "?effectiveOn=2026-09-23&unknown=x");
        using var outOfRange = await client.GetAsync(PurchasingProductCandidateEndpoints.Path
            + "?effectiveOn=2026-09-23&limit=101");

        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, outOfRange.StatusCode);
        AssertPrivateNoStore(unknown);
        AssertPrivateNoStore(outOfRange);
        Assert.Empty(owner.Queries);
    }

    [Theory]
    [InlineData("suppliers")] [InlineData("services")] [InlineData("units")]
    public async Task Unordered_native_form_lists_only_narrow_owner_fields_under_receipt_authority(string kind)
    {
        var authority = new ControlledAuthority { AllowedPermission = PurchasingPermissionManifestV1.GoodsReceiptsRecord };
        var masters = new FormMasters();
        using var host = CreateHost(authority, new StubCandidates(new([], false)), services => AddFormMasters(services, masters));
        using var client = CreateClient(host);
        using var response = await client.GetAsync(PurchasingEndpoints.UnorderedAcceptancesPath + "/form-" + kind
            + (kind == "units" ? "?effectiveOn=2026-09-23" : ""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); AssertPrivateNoStore(response);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var item = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
        Assert.DoesNotContain(item.EnumerateObject(), field => new[]{"price","cost","balance","iban","taxIdentityNumber"}.Contains(field.Name));
        if(kind == "suppliers") Assert.Equal(TestCompanyIds.CompanyA, item.GetProperty("companyId").GetGuid());
        if(kind == "services") Assert.Equal("9007199254740993", item.GetProperty("serviceTypeVersion").GetString());
        if(kind == "units") Assert.Equal("9007199254740993", item.GetProperty("profileVersion").GetString());
        Assert.True(authority.FreshCalls >= 2);
    }
    [Theory]
    [InlineData("suppliers")] [InlineData("services")] [InlineData("units")]
    public async Task Unordered_form_rechecks_authority_after_actual_owner_read_and_releases_no_departed_data(string kind)
    {
        var authority = new ControlledAuthority { AllowedPermission = PurchasingPermissionManifestV1.GoodsReceiptsRecord };
        var masters = new FormMasters { During = () => authority.Granted = false };
        using var host = CreateHost(authority, new StubCandidates(new([], false)), services => AddFormMasters(services, masters));
        using var client = CreateClient(host);
        using var response = await client.GetAsync(PurchasingEndpoints.UnorderedAcceptancesPath + "/form-" + kind
            + (kind == "units" ? "?effectiveOn=2026-09-23" : ""));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode); AssertPrivateNoStore(response);
        Assert.DoesNotContain("Synthetic form", await response.Content.ReadAsStringAsync());
    }
    [Fact]
    public async Task Unordered_form_denies_order_permission_and_malformed_query_without_owner_dispatch()
    {
        var masters = new FormMasters();
        using var host = CreateHost(new ControlledAuthority(), new StubCandidates(new([], false)), services => AddFormMasters(services, masters));
        using var client = CreateClient(host);
        using var denied = await client.GetAsync(PurchasingEndpoints.UnorderedAcceptancesPath + "/form-suppliers?unknown=x");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode); Assert.Equal(0, masters.Calls);
    }
    private static void AddFormMasters(IServiceCollection services, FormMasters masters)
    {
        services.RemoveAll<ICounterpartyUnorderedSupplierSelectionV1>(); services.AddSingleton<ICounterpartyUnorderedSupplierSelectionV1>(masters);
        services.RemoveAll<ISettingsReferenceListReaderV1>(); services.AddSingleton<ISettingsReferenceListReaderV1>(masters);
        services.RemoveAll<ISettingsUnitIdentityCatalogV1>(); services.AddSingleton<ISettingsUnitIdentityCatalogV1>(masters);
        services.RemoveAll<ISettingsPrerequisiteProvider>(); services.AddSingleton<ISettingsPrerequisiteProvider>(masters);
    }
    private sealed class FormMasters : ICounterpartyUnorderedSupplierSelectionV1, ISettingsReferenceListReaderV1,
        ISettingsUnitIdentityCatalogV1, ISettingsPrerequisiteProvider
    {
        public Action? During; public int Calls;
        private void Read() { Calls++; During?.Invoke(); }
        public Task<CounterpartyUnorderedSupplierPageV1> SearchAsync(string? query, int limit, CancellationToken token=default)
        { Read(); return Task.FromResult(new CounterpartyUnorderedSupplierPageV1([new(ProductId, ProductId, TestCompanyIds.CompanyA,
            "Synthetic form", "Synthetic form", "1", "2")], false)); }
        public Task<CounterpartyUnorderedSupplierV1?> ReadAsync(Guid partyId, Guid accountId, CancellationToken token=default)=>throw new NotSupportedException();
        public Task<SettingsReferenceListV1> ListAsync(Guid companyId,SettingsReferenceListKindV1 kind,CancellationToken cancellationToken=default)
        { Read();return Task.FromResult(new SettingsReferenceListV1(companyId,kind,true,[new(ProductId,"SYN","Synthetic form",true,9007199254740993L)])); }
        public Task<SettingsReferenceListLookupV1> GetAsync(Guid companyId,SettingsReferenceListKindV1 kind,Guid entryId,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task<IReadOnlyList<UnitIdentityV1>> ListAsync(CancellationToken cancellationToken=default)
        { Read();return Task.FromResult<IReadOnlyList<UnitIdentityV1>>([new(UnitId,"kg","mass",true)]); }
        public Task<UnitIdentityV1?> ReadAsync(Guid unitId,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId,DateOnly effectiveOn,CancellationToken cancellationToken=default)
        { Read();return Task.FromResult(new UnitProfileV1(TestCompanyIds.CompanyA,unitId,"kg","mass",true,new(ProductId,9007199254740993L),3,true,effectiveOn,null)); }
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId,string operation,DateOnly effectiveOn,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation,DateOnly occurredOn,DateOnly? valueOn,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
    }
    private WebApplicationFactory<Program> CreateHost(ControlledAuthority authority, StubCandidates owner, Action<IServiceCollection>? additional = null) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IErpAuthorizationService>();
            services.AddSingleton<IErpAuthorizationService>(authority);
            services.RemoveAll<IErpAuthorityRevalidationService>();
            services.AddSingleton<IErpAuthorityRevalidationService>(authority);
            services.RemoveAll<ProductContracts.IProductPurchaseCandidatesV1>();
            services.AddSingleton<ProductContracts.IProductPurchaseCandidatesV1>(owner);
            services.RemoveAll<ProductContracts.IProductUnorderedAcceptanceSelectionV1>();
            services.AddSingleton<ProductContracts.IProductUnorderedAcceptanceSelectionV1>(owner);
            additional?.Invoke(services);
        }));

    private static HttpClient CreateClient(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", TestUsers.GroupAdmin);
        client.DefaultRequestHeaders.Add("X-Company-Id", TestCompanyIds.CompanyA.ToString("D"));
        return client;
    }

    private static void AssertPrivateNoStore(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Contains("no-cache", response.Headers.Pragma.ToString(), StringComparison.Ordinal);
    }

    private sealed class StubCandidates(ProductContracts.ProductPurchaseCandidatesV1 result)
        : ProductContracts.IProductUnorderedAcceptanceSelectionV1
    {
        public Task<ProductContracts.ProductPurchaseEligibilityV1> EvaluateAsync(ProductContracts.ProductPurchaseSelectionV1 selection,
            CancellationToken cancellationToken) => throw new NotSupportedException("Candidate HTTP read must not execute a save or eligibility command.");
        public List<ProductContracts.ProductPurchaseCandidateQueryV1> Queries { get; } = [];
        public Action? During { get; init; }
        public string? Failure { get; init; }

        public Task<ProductContracts.ProductPurchaseCandidatesV1> SearchAsync(
            ProductContracts.ProductPurchaseCandidateQueryV1 query,
            CancellationToken cancellationToken)
        {
            Queries.Add(query);
            During?.Invoke();
            return Failure switch
            {
                "validation" => Task.FromException<ProductContracts.ProductPurchaseCandidatesV1>(
                    new ProductContracts.ProductValidationException([new("q", "private_owner_detail")])),
                "unavailable" => Task.FromException<ProductContracts.ProductPurchaseCandidatesV1>(
                    new ProductContracts.ProductOperationException("private_owner_detail", 503)),
                _ => Task.FromResult(result),
            };
        }
    }

    private sealed class ControlledAuthority : IErpAuthorizationService, IErpAuthorityRevalidationService
    {
        public bool Granted { get; set; } = true;
        public bool CompanyWide { get; init; } = true;
        public string AllowedPermission { get; init; } = PurchasingPermissionManifestV1.OrdersCreate;
        public int FreshCalls { get; private set; }

        public Task<bool> HasPermissionAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult(Granted);

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default)
        {
            FreshCalls++;
            var allowed = Granted
                && permission == AllowedPermission
                && companyId == TestCompanyIds.CompanyA;
            return Task.FromResult(allowed
                ? new PermissionScope(true, CompanyWide, new HashSet<string>(StringComparer.Ordinal),
                    new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
        }

        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId,
            IReadOnlyCollection<string> permissions, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}

public sealed class ProductPurchaseEligibilityPortTests
{
    private static readonly Guid ProductId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    private static readonly Guid UnitId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
    private static readonly DateOnly EffectiveOn = new(2026, 9, 23);
    private static ProductPurchaseSelectionV1 Selection => new(ProductId, "7", UnitId, EffectiveOn);

    [Fact]
    public async Task Eligible_and_refused_owner_answers_preserve_the_consumer_contract()
    {
        var source = new StubEligibility(new(
            new(ProductId, "7", "PRD-7", "Bant", new(Guid.NewGuid(), UnitId, "kg", Guid.NewGuid(), "3"), EffectiveOn),
            []));
        var port = new ProductPurchaseEligibilityPort(source);

        var eligible = await port.EvaluateAsync(Selection);
        Assert.Equal((ProductPurchaseEligibilityOutcomeV1.Eligible, "7", 0),
            (eligible.Outcome, eligible.ProductVersion, eligible.Errors.Count));

        source.Answer = new(null, [new("expectedProductVersion", "version_conflict")]);
        var refused = await port.EvaluateAsync(Selection);
        Assert.Equal(ProductPurchaseEligibilityOutcomeV1.Refused, refused.Outcome);
        Assert.Null(refused.ProductVersion);
        Assert.Equal(new PurchasingFieldError("expectedProductVersion", "version_conflict"), Assert.Single(refused.Errors));
    }

    [Theory]
    [InlineData("product-denied", ProductPurchaseEligibilityOutcomeV1.Denied)]
    [InlineData("settings-denied", ProductPurchaseEligibilityOutcomeV1.Denied)]
    [InlineData("product-unavailable", ProductPurchaseEligibilityOutcomeV1.Unavailable)]
    [InlineData("settings-invalid", ProductPurchaseEligibilityOutcomeV1.Unavailable)]
    [InlineData("corrupt", ProductPurchaseEligibilityOutcomeV1.Unavailable)]
    public async Task Owner_failures_are_fail_closed_without_error_metadata(
        string fault,
        ProductPurchaseEligibilityOutcomeV1 expected)
    {
        var source = new StubEligibility(null) { Failure = fault };
        var answer = await new ProductPurchaseEligibilityPort(source).EvaluateAsync(Selection);
        Assert.Equal(expected, answer.Outcome);
        Assert.Null(answer.ProductVersion);
        Assert.Empty(answer.Errors);
    }

    private sealed class StubEligibility(ProductContracts.ProductPurchaseEligibilityV1? answer)
        : ProductContracts.IProductPurchaseEligibilityV1
    {
        public ProductContracts.ProductPurchaseEligibilityV1? Answer { get; set; } = answer;
        public string? Failure { get; init; }

        public Task<ProductContracts.ProductPurchaseEligibilityV1> EvaluateAsync(
            ProductContracts.ProductPurchaseSelectionV1 selection,
            CancellationToken cancellationToken) => Failure switch
        {
            "product-denied" => Task.FromException<ProductContracts.ProductPurchaseEligibilityV1>(
                new ProductContracts.ProductOperationException("private_owner_detail", 403)),
            "settings-denied" => Task.FromException<ProductContracts.ProductPurchaseEligibilityV1>(
                new SettingsPrerequisiteException("settings_access_denied")),
            "product-unavailable" => Task.FromException<ProductContracts.ProductPurchaseEligibilityV1>(
                new ProductContracts.ProductOperationException("private_owner_detail", 503)),
            "settings-invalid" => Task.FromException<ProductContracts.ProductPurchaseEligibilityV1>(
                new SettingsPrerequisiteException("settings_profile_invalid")),
            "corrupt" => Task.FromException<ProductContracts.ProductPurchaseEligibilityV1>(
                new InvalidOperationException("private_owner_detail")),
            _ => Task.FromResult(Answer!),
        };
    }
}
