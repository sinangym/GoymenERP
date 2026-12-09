using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Product.UnitTests;

/// <summary>
/// B5 review A P2-2: the current-code resolver the stock opening batch uses. Authority is measured before any row is read
/// (a refusal is the one 403, the database is never reached); an untrimmed, duplicated, empty or over-limit request is a
/// refused query (400); a code the code column cannot hold is absent from the answer, never a refusal of the batch. No
/// database is reached in these facts (the context points at an unreachable server). SENTETIK codes only.
/// </summary>
public sealed class ProductCurrentCodeResolverTests
{
    private static readonly Guid Company = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid OtherCompany = Guid.Parse("33333333-3333-4333-8333-333333333333");

    [Fact]
    public async Task A_caller_without_the_selection_read_is_refused_with_403_before_any_read()
    {
        await using var database = Unreachable();
        var authority = new Authority(granted: false);
        var resolver = new ProductCurrentCodeResolverService(database, Resolved(), new User(), authority);

        var refused = await Assert.ThrowsAsync<ProductOperationException>(() => resolver.ResolveAsync(["SENTETIK-1"]));

        Assert.Equal((ProductSalesEligibilityService.AccessDeniedCode, 403), (refused.Code, refused.StatusCode));
        Assert.Equal(1, authority.Calls);
    }

    [Fact]
    public async Task A_caller_outside_the_resolved_company_is_refused_without_asking_the_authority()
    {
        await using var database = Unreachable();
        var authority = new Authority(granted: true);
        var context = new CompanyContext();
        context.Set(OtherCompany);
        var resolver = new ProductCurrentCodeResolverService(database, context, new User(), authority);

        var refused = await Assert.ThrowsAsync<ProductOperationException>(() => resolver.ResolveAsync(["SENTETIK-1"]));

        Assert.Equal(403, refused.StatusCode);
        Assert.Equal(0, authority.Calls);
    }

    [Fact]
    public async Task Codes_the_code_column_cannot_hold_are_absent_never_a_whole_batch_refusal()
    {
        await using var database = Unreachable();
        var authority = new Authority(granted: true);
        var resolver = new ProductCurrentCodeResolverService(database, Resolved(), new User(), authority);

        var answer = await resolver.ResolveAsync(["SENTETIK-中文", "SENTETIK-\U0001F600", new string('9', 400)]);

        Assert.Empty(answer);
        Assert.Equal(1, authority.Calls);
    }

    [Theory]
    [InlineData(" SENTETIK-1")]
    [InlineData("SENTETIK-1 ")]
    public async Task An_untrimmed_code_is_a_refused_query(string code)
    {
        await using var database = Unreachable();
        var resolver = new ProductCurrentCodeResolverService(database, Resolved(), new User(), new Authority(granted: true));

        var refused = await Assert.ThrowsAsync<ProductOperationException>(() => resolver.ResolveAsync([code]));

        Assert.Equal((ProductCurrentCodeResolverService.InvalidQueryCode, 400), (refused.Code, refused.StatusCode));
    }

    [Fact]
    public async Task An_empty_duplicated_or_more_than_one_thousand_code_request_is_a_refused_query()
    {
        await using var database = Unreachable();
        var resolver = new ProductCurrentCodeResolverService(database, Resolved(), new User(), new Authority(granted: true));

        var empty = await Assert.ThrowsAsync<ProductOperationException>(() => resolver.ResolveAsync([]));
        var duplicated = await Assert.ThrowsAsync<ProductOperationException>(() => resolver.ResolveAsync(["SENTETIK-1", "SENTETIK-1"]));
        var tooMany = await Assert.ThrowsAsync<ProductOperationException>(
            () => resolver.ResolveAsync([.. Enumerable.Range(1, 1001).Select(index => $"SENTETIK-{index}")]));

        Assert.All([empty, duplicated, tooMany], refused =>
            Assert.Equal((ProductCurrentCodeResolverService.InvalidQueryCode, 400), (refused.Code, refused.StatusCode)));
    }

    [Fact]
    public async Task A_failed_read_under_a_withdrawn_authority_is_reported_as_the_403_not_the_storage_error()
    {
        await using var database = Unreachable();
        // Granted for the first measure, withdrawn for the measure the failed read triggers.
        var authority = new Authority(granted: true, withdrawAfterFirstCall: true);
        var resolver = new ProductCurrentCodeResolverService(database, Resolved(), new User(), authority);

        var refused = await Assert.ThrowsAsync<ProductOperationException>(() => resolver.ResolveAsync(["SENTETIK-1"]));

        Assert.Equal((ProductSalesEligibilityService.AccessDeniedCode, 403), (refused.Code, refused.StatusCode));
        Assert.Equal(2, authority.Calls);
    }

    private static ProductDbContext Unreachable() => new(new DbContextOptionsBuilder<ProductDbContext>()
        .UseSqlServer("Server=SENTETIK.invalid;Database=SENTETIK;Connect Timeout=1;").Options);

    private static CompanyContext Resolved()
    {
        var context = new CompanyContext();
        context.Set(Company);
        return context;
    }

    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string UserId => "SENTETIK opening preparer";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid id) => id == Company;
    }

    private sealed class Authority(bool granted, bool withdrawAfterFirstCall = false) : IErpAuthorityRevalidationService
    {
        public int Calls { get; private set; }

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Calls++;
            Assert.Equal((ProductPermissionManifestV1.OperationalSelectionRead, Company), (permission, companyId));
            var isGranted = granted && !(withdrawAfterFirstCall && Calls > 1);
            return Task.FromResult(new PermissionScope(isGranted, isGranted, new HashSet<string>(StringComparer.Ordinal) { "SYNTHETIC-SELECTION" },
                new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
}
