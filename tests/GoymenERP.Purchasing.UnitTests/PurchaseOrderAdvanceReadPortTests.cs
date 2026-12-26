using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>AG-043: the advance order read refuses an unresolved or another company before any connection.</summary>
public sealed class PurchaseOrderAdvanceReadPortTests
{
    private static readonly Guid CompanyA = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Order = Guid.Parse("cccccccc-0000-4000-8000-000000000001");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_unresolved_or_another_company_is_refused_before_any_connection(bool resolved)
    {
        await using var context = Context(resolved, out var company);
        var port = new PurchaseOrderAdvanceReadPort(context, company);
        var asked = resolved ? Guid.Parse("22222222-2222-4222-8222-222222222222") : CompanyA;
        await Assert.ThrowsAsync<InvalidOperationException>(() => port.ReadAsync(asked, Order));
        await Assert.ThrowsAsync<InvalidOperationException>(() => port.WithParentOrdersAsync(asked, [Order]));
    }

    [Fact]
    public async Task An_empty_identity_is_not_found_and_an_empty_list_has_no_parents_without_any_connection()
    {
        await using var context = Context(true, out var company);
        var port = new PurchaseOrderAdvanceReadPort(context, company);
        Assert.Equal(PurchaseOrderAdvanceAnswerV1.NotFound, await port.ReadAsync(CompanyA, Guid.Empty));
        Assert.Empty(await port.WithParentOrdersAsync(CompanyA, [Guid.Empty]));
    }

    private static PurchasingDbContext Context(bool resolved, out CompanyContext company)
    {
        company = new CompanyContext();
        if (resolved) company.Set(CompanyA);
        return new PurchasingDbContext(new DbContextOptionsBuilder<PurchasingDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
    }
}
