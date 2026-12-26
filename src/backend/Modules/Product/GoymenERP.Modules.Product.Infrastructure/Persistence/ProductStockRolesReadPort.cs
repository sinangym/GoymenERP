using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application.Contracts;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>The stored marks of the current cards, read once; see <see cref="IProductStockRolesReadPortV1"/>.</summary>
public sealed class ProductStockRolesReadPort(ICompanyContext company, ICurrentUser user, IProductStockDisplayRecordReader records,
    ILogger<ProductStockRolesReadPort>? logger = null) : IProductStockRolesReadPortV1
{
    public async Task<IReadOnlyList<ProductStockRolesAnswerV1>> ReadAsync(IReadOnlyCollection<Guid> productIds,
        CancellationToken cancellationToken = default)
    {
        var ids = Requested(productIds);
        cancellationToken.ThrowIfCancellationRequested();
        if (ids.Length == 0) return [];
        if (Scope() is not { } scope) return Unavailable(ids);
        IReadOnlyList<ProductStoredRecord> rows;
        try { rows = await records.ReadForStockDisplayAsync(scope, ids.ToHashSet(), cancellationToken); }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception)
        {
            logger?.LogWarning(exception, "Product stock roles could not be read for {ProductCount} products", ids.Length);
            return Unavailable(ids);
        }
        // The answer belongs to the company and person that asked.
        if (Scope() != scope) return Unavailable(ids);
        var found = rows.ToLookup(row => row.Id);
        return [.. ids.Select(id => Answer(id, [.. found[id]]))];
    }

    internal static Guid[] Requested(IReadOnlyCollection<Guid> productIds)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        if (productIds.Count > IProductStockRolesReadPortV1.MaximumProducts || productIds.Contains(Guid.Empty))
            throw new ArgumentException("At most 200 named products are read at once.", nameof(productIds));
        return [.. productIds.Distinct()];
    }

    internal static IReadOnlyList<ProductStockRolesAnswerV1> Unavailable(IEnumerable<Guid> ids) =>
        [.. ids.Select(id => new ProductStockRolesAnswerV1(id, ProductStockRolesOutcomeV1.Unavailable))];

    private ProductStockRolesAnswerV1 Answer(Guid id, IReadOnlyList<ProductStoredRecord> rows)
    {
        if (rows.Count == 0) return new(id, ProductStockRolesOutcomeV1.NotFound);
        try
        {
            var card = rows.Single().RestoreProduct();
            return new(id, ProductStockRolesOutcomeV1.Found, card.Version.ToString(CultureInfo.InvariantCulture),
                card.Roles.Sellable.Value, card.Roles.ProductionInput.Value);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            // One damaged card does not hide the others.
            logger?.LogWarning(exception, "Product {ProductId} could not be restored for its stock roles", id);
            return new(id, ProductStockRolesOutcomeV1.Unavailable);
        }
    }

    private ProductStockDisplayReadScope? Scope() =>
        company.IsResolved && company.CompanyId != Guid.Empty && user.IsAuthenticated && !string.IsNullOrWhiteSpace(user.UserId)
        && user.CanAccessCompany(company.CompanyId) ? new(company.CompanyId, user.UserId) : null;
}

internal sealed class UnavailableProductStockRolesReadPort : IProductStockRolesReadPortV1
{
    public Task<IReadOnlyList<ProductStockRolesAnswerV1>> ReadAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(ProductStockRolesReadPort.Unavailable(ProductStockRolesReadPort.Requested(productIds)));
    }
}
