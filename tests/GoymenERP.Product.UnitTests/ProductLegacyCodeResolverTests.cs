using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Product.UnitTests;

/// <summary>
/// P2-b review A P2-1: an old code the registration column (Windows-1252, BIN2) cannot hold was never registered, so the
/// resolver leaves it out of the answer (the opening file reports it as an unknown product line) instead of refusing the
/// whole batch with 400; an untrimmed, duplicated or over-limit request is still a refused query. No database is reached
/// when no queryable code remains (the context points at an unreachable server). SENTETIK codes only.
/// </summary>
public sealed class ProductLegacyCodeResolverTests
{
    private static readonly Guid Company = Guid.Parse("22222222-2222-4222-8222-222222222222");

    [Fact]
    public async Task Codes_the_registration_column_cannot_hold_are_absent_never_a_whole_batch_refusal()
    {
        await using var database = Unreachable();
        var authority = new Authority();
        var resolver = new ProductLegacyCodeResolverService(database, Resolved(), new User(), authority);

        var answer = await resolver.ResolveAsync(["SENTETIK-中文", "SENTETIK-\U0001F600", new string('9', 400)]);

        Assert.Empty(answer);
        Assert.Equal(1, authority.Calls);
    }

    [Theory]
    [InlineData(" SENTETIK-1")]
    [InlineData("SENTETIK-1 ")]
    public async Task An_untrimmed_code_is_still_a_refused_query(string code)
    {
        await using var database = Unreachable();
        var resolver = new ProductLegacyCodeResolverService(database, Resolved(), new User(), new Authority());

        var refused = await Assert.ThrowsAsync<ProductOperationException>(() => resolver.ResolveAsync([code]));

        Assert.Equal((ProductLegacyCodeResolverService.InvalidQueryCode, 400), (refused.Code, refused.StatusCode));
    }

    [Fact]
    public async Task Duplicated_or_more_than_one_thousand_codes_are_still_a_refused_query()
    {
        await using var database = Unreachable();
        var resolver = new ProductLegacyCodeResolverService(database, Resolved(), new User(), new Authority());

        var duplicated = await Assert.ThrowsAsync<ProductOperationException>(() => resolver.ResolveAsync(["SENTETIK-1", "SENTETIK-1"]));
        var tooMany = await Assert.ThrowsAsync<ProductOperationException>(
            () => resolver.ResolveAsync([.. Enumerable.Range(1, 1001).Select(index => $"SENTETIK-{index}")]));

        Assert.Equal(400, duplicated.StatusCode);
        Assert.Equal(400, tooMany.StatusCode);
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

    private sealed class Authority : IErpAuthorityRevalidationService
    {
        public int Calls { get; private set; }

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Calls++;
            Assert.Equal((ProductPermissionManifestV1.OperationalSelectionRead, Company), (permission, companyId));
            return Task.FromResult(new PermissionScope(true, true, new HashSet<string>(StringComparer.Ordinal) { "SYNTHETIC-SELECTION" },
                new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
}
