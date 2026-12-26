using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>
/// What the "Ebat/kalınlık" service needs of the shared card to compare a row with it (<see cref="ProductCardSectionMatchV1"/>): the card's
/// family and attributes with the released definition. Read-only; the caller owns the authority.
/// </summary>
internal sealed class ProductCardSectionReader(ProductDbContext context)
{
    /// <summary>The comparison of <paramref name="row"/> with the stored card; null when the card has no family (nothing to compare).</summary>
    public async Task<ProductCardSectionMatchResultV1?> CompareAsync(Guid productId, ProductDimensionReadV1 row, CancellationToken cancellationToken)
    {
        var card = await context.Products.AsNoTracking().SingleOrDefaultAsync(product => product.Id == productId, cancellationToken);
        if (card?.FamilyId is not { } familyId) return null;
        var definition = await new SqlProductFamilyDefinitionSource(context).GetAsync(cancellationToken);
        ProductFamilyDefinitionRulesV2.RequireWellFormed(definition);
        return ProductCardSectionMatchV1.Of(definition, familyId, card.ToRecord().RestoreReferences().Attributes, row);
    }
}
