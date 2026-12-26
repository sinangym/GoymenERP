using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>SAT-D564: reads one label of another product beside the ordered one, by the same stock rules a reservation keeps.</summary>
internal sealed partial class InventoryAllocationSuggestionReader : IInventoryDifferentProductReaderV1
{
    async Task<InventoryDifferentProductV1?> IInventoryDifferentProductReaderV1.ReadAsync(Guid salesOrderId, Guid salesOrderLineId,
        InventoryProductVersionV1 ordered, Guid labelId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ordered);
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
            throw new InvalidOperationException("Farklı ürün seçimi yalnız çözümlenmiş şirket bağlamında okunur.");
        var companyId = companyContext.CompanyId;
        var productId = await dbContext.Labels.AsNoTracking().Where(row => row.CompanyId == companyId && row.Id == labelId)
            .Select(row => (Guid?)row.ProductId).SingleOrDefaultAsync(cancellationToken);
        if (productId is null) return null;
        if (productId == ordered.ProductId) throw new InventoryAllocationException(422, InventoryAllocationCodesV1.InvalidReference);

        var label = (await EligibleAsync(companyId, ordered.ProductId, sameProduct: false, cancellationToken, labelId)).Labels.SingleOrDefault()
            ?? throw new InventoryAllocationException(409, InventoryAllocationCodesV1.InsufficientFreeStock);
        if (string.IsNullOrWhiteSpace(label.ProductVersion)) throw new InventoryAllocationException(422, InventoryAllocationCodesV1.InvalidReference);

        var loaded = new InventoryProductVersionV1(label.ProductId, label.ProductVersion);
        var facts = await InventorySimilarityFacts.ReadAsync(products, [ordered, loaded], cancellationToken);
        var trace = (lotTraces is null ? null : await lotTraces.ReadLabelAsync(labelId, cancellationToken))
            ?? throw new InventoryAllocationException(503, InventoryAllocationSuggestionCodesV1.ProductFactsUnavailable);
        return new(companyId, salesOrderId, salesOrderLineId, label.LabelId, label.Version.ToString(CultureInfo.InvariantCulture), label.Code,
            Kilograms.Of(label.UnreservedKg).ToString(), label.UnreservedPieces, document is { PrintsLoadedProduct: true }, Card(facts[ordered]), Card(facts[loaded]),
            facts[ordered].SimilarityKey is { } wanted && facts[loaded].SimilarityKey is { } offered ? wanted == offered : null,
            trace.Complete, trace.Sources);
    }

    private static InventoryComparedProductV1 Card(InventoryProductSimilarityFactsV1 facts) => new(facts.ProductId, facts.ProductVersion,
        facts.ProductCode, facts.ProductName, facts.ThicknessMm, facts.WidthMm, facts.LengthMm, facts.CoatingCode);
}
