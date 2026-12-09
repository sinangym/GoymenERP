using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>
/// Product-owned runtime for <see cref="IProductCurrentCodeResolverV1"/> (B5). Authority is the operational selection
/// read's, measured through the central port before the read and again after it; the refusal is the one
/// <c>product_access_denied</c> 403 before any row is read. One no-tracking query over the cards' current codes; at most 1000
/// distinct codes per call (a code the code column cannot hold is absent from the answer, never a refusal of the batch).
/// </summary>
public sealed class ProductCurrentCodeResolverService(ProductDbContext database, ICompanyContext companyContext,
    ICurrentUser currentUser, IErpAuthorityRevalidationService authority) : IProductCurrentCodeResolverV1
{
    public const string InvalidQueryCode = "product_current_code_invalid_query";
    private const int MaximumCodes = 1000;

    public async Task<IReadOnlyList<ProductCurrentCodeV1>> ResolveAsync(IReadOnlyCollection<string> productCodes,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireScopeAsync(cancellationToken);
        ArgumentNullException.ThrowIfNull(productCodes);
        var requested = productCodes.ToArray();
        if (requested.Length is < 1 or > MaximumCodes
            || requested.Any(code => code is null || code != code.Trim())
            || requested.Distinct(StringComparer.Ordinal).Count() != requested.Length)
            throw new ProductOperationException(InvalidQueryCode, 400);
        requested = [.. requested.Where(ProductCodeRegistration.IsStorageCompatibleLegacyCode)];
        if (requested.Length == 0) return [];

        List<ProductCurrentCodeV1> rows;
        try
        {
            rows = await database.Products.AsNoTracking()
                .Where(product => requested.Contains(product.Code))
                .OrderBy(product => product.Code)
                .Select(product => new { product.Code, product.Id, product.Version, product.Lifecycle })
                .Select(row => new ProductCurrentCodeV1(row.Code, row.Id, row.Version.ToString(CultureInfo.InvariantCulture),
                    row.Lifecycle))
                .ToListAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // A failure observed under a stale or no-longer-permitted caller can disclose as much as a success.
            await RequireSameScopeAsync(scope, cancellationToken);
            throw;
        }

        await RequireSameScopeAsync(scope, cancellationToken);
        return rows;
    }

    private async Task<(Guid CompanyId, string ActorId)> RequireScopeAsync(CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId)
            || !companyContext.IsResolved || companyContext.CompanyId == Guid.Empty
            || !currentUser.CanAccessCompany(companyContext.CompanyId))
            throw new ProductOperationException(ProductSalesEligibilityService.AccessDeniedCode, 403);
        var companyId = companyContext.CompanyId;
        var permission = await authority.RevalidatePermissionScopeAsync(
            ProductPermissionManifestV1.OperationalSelectionRead, companyId, cancellationToken);
        if (permission is not { IsGranted: true })
            throw new ProductOperationException(ProductSalesEligibilityService.AccessDeniedCode, 403);
        return (companyId, currentUser.UserId);
    }

    private async Task RequireSameScopeAsync((Guid CompanyId, string ActorId) scope, CancellationToken cancellationToken)
    {
        var current = await RequireScopeAsync(cancellationToken);
        if (current.CompanyId != scope.CompanyId || !string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new ProductOperationException(ProductSalesEligibilityService.AccessDeniedCode, 403);
    }
}
