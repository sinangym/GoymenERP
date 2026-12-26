using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>
/// AK-1 (SAT-D437, KLN-D119): the Product owner's theoretical kilograms per unit. It is a view over the owner's existing
/// B-07 source (<see cref="IProductPurchaseUnitConversionV1"/>, implemented by <see cref="ProductPurchaseUnitConversionService"/>):
/// the card's unit references, dimension row, kg/m weight table, the Settings unit profiles, unit semantics and the
/// density/rounding policy, combined by the shared calculator (<c>ProductUnitConversionCalculatorV1</c>). This class adds no
/// formula and no rounding; it selects the requested unit, checks the answer belongs to the request and the resolved company,
/// and hands over the figure with its version evidence. Every missing or contradictory input is a no-source / refused /
/// unavailable answer (fail-closed), never a zero.
/// </summary>
public sealed class ProductTheoreticalKilogramsPerUnitReadPort(IProductPurchaseUnitConversionV1 source, ICompanyContext company)
    : IProductTheoreticalKilogramsPerUnitReadPortV1
{
    public async Task<ProductTheoreticalKilogramsPerUnitAnswerV1> ReadAsync(Guid productId, Guid unitId, DateOnly effectiveOn,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (productId == Guid.Empty) throw new ArgumentException("The product is named.", nameof(productId));
        if (unitId == Guid.Empty) throw new ArgumentException("The unit is named.", nameof(unitId));
        if (!company.IsResolved || company.CompanyId == Guid.Empty)
            return ProductTheoreticalKilogramsPerUnitAnswerV1.Without(ProductTheoreticalKilogramsPerUnitOutcomeV1.Denied);
        var companyId = company.CompanyId;

        var read = await source.ReadAsync(productId, effectiveOn, cancellationToken);
        if (!company.IsResolved || company.CompanyId != companyId)
            return ProductTheoreticalKilogramsPerUnitAnswerV1.Without(ProductTheoreticalKilogramsPerUnitOutcomeV1.Denied);
        switch (read?.Outcome)
        {
            case ProductPurchaseUnitConversionOutcomeV1.Available:
                break;
            case ProductPurchaseUnitConversionOutcomeV1.NotFound:
                return ProductTheoreticalKilogramsPerUnitAnswerV1.Without(ProductTheoreticalKilogramsPerUnitOutcomeV1.NotFound);
            case ProductPurchaseUnitConversionOutcomeV1.Denied:
                return ProductTheoreticalKilogramsPerUnitAnswerV1.Without(ProductTheoreticalKilogramsPerUnitOutcomeV1.Denied);
            default:
                return Unavailable();
        }

        var card = read.Source;
        if (card is null || card.ContractVersion != ProductPurchaseUnitConversionContractV1.Version
            || card.CompanyId != companyId || card.ProductId != productId || card.Units is null)
            return Unavailable();

        return Answer(card, companyId, productId, unitId) with { TracksPieces = card.TracksPieces };
    }

    private static ProductTheoreticalKilogramsPerUnitAnswerV1 Answer(ProductPurchaseUnitConversionSourceV1 card, Guid companyId,
        Guid productId, Guid unitId)
    {
        var matches = card.Units.Where(unit => unit is not null && unit.UnitId == unitId).ToArray();
        if (matches.Length == 0 && card.OffCardPiece is { KgPerUnit: > 0m } piece && piece.UnitId == unitId)
            return Evidence(card, piece, companyId, productId, unitId) is { } offCard
                ? ProductTheoreticalKilogramsPerUnitAnswerV1.Found(piece.KgPerUnit.Value, offCard) with { UnitOnCard = false }
                : Unavailable();
        if (matches.Length == 0)
            return ProductTheoreticalKilogramsPerUnitAnswerV1.Without(ProductTheoreticalKilogramsPerUnitOutcomeV1.NoSource,
                ProductTheoreticalKilogramsPerUnitCodesV1.UnitNotOnCard);
        if (matches.Length != 1) return Unavailable();

        var requested = matches[0];
        if (requested.KgPerUnit is not > 0m)
        {
            // BS-13: a weight-table conflict on a formula unit is shown as a refusal, never resolved by picking a row.
            if (requested.Kind is not (ProductPhysicalUnitKindV1.Metre or ProductPhysicalUnitKindV1.Piece)
                || !string.Equals(card.Reason, ProductPurchaseUnitConversionService.WeightConflictReason, StringComparison.Ordinal))
                return ProductTheoreticalKilogramsPerUnitAnswerV1.Without(ProductTheoreticalKilogramsPerUnitOutcomeV1.NoSource,
                    ProductTheoreticalKilogramsPerUnitCodesV1.NoSource);
            // SAT-D477: the refusal stays; when both directions are known it also names the entered direction's figure.
            var conflictUnits = card.OrientationConflict?.Units?.Where(unit => unit is not null && unit.UnitId == unitId).ToArray() ?? [];
            if (conflictUnits.Length == 1 && conflictUnits[0] is { EnteredKgPerUnit: > 0m, ReversedKgPerUnit: > 0m } conflictUnit
                && card.OrientationConflict is { EnteredKgPerMetre: > 0m, ReversedKgPerMetre: > 0m } orientation
                && orientation.EnteredKgPerMetre != orientation.ReversedKgPerMetre
                && Evidence(card, requested, companyId, productId, unitId) is { } conflictEvidence)
                return ProductTheoreticalKilogramsPerUnitAnswerV1.RefusedWithTableConflict(new(conflictUnit.EnteredKgPerUnit,
                    conflictUnit.ReversedKgPerUnit, orientation.EnteredKgPerMetre, orientation.ReversedKgPerMetre,
                    ProductTheoreticalKilogramsPerUnitTableConflictV1.EnteredOrientation, conflictEvidence));
            return ProductTheoreticalKilogramsPerUnitAnswerV1.Without(ProductTheoreticalKilogramsPerUnitOutcomeV1.Refused,
                ProductTheoreticalKilogramsPerUnitCodesV1.WeightConflict);
        }

        return Evidence(card, requested, companyId, productId, unitId) is { } evidence
            ? ProductTheoreticalKilogramsPerUnitAnswerV1.Found(requested.KgPerUnit.Value, evidence)
            : Unavailable();
    }

    /// <summary>The figure's source evidence; null when any part is not provable (a figure then is not given).</summary>
    private static ProductTheoreticalKilogramsPerUnitEvidenceV1? Evidence(ProductPurchaseUnitConversionSourceV1 card,
        ProductPurchaseConversionUnitV1 requested, Guid companyId, Guid productId, Guid unitId)
    {
        // A figure exists only for a usable profile and a found unit meaning; anything less is not a provable figure.
        if (requested.Kind is not { } kind || !Enum.IsDefined(kind) || requested.UnitProfileId is not { } profileId
            || profileId == Guid.Empty || requested.UnitProfileVersion is not >= 1
            || string.IsNullOrWhiteSpace(requested.UnitSourceVersion) || string.IsNullOrWhiteSpace(card.ProductVersion)
            || string.IsNullOrWhiteSpace(card.FormulaVersion)
            || (card.PolicyId is null) != (card.PolicyVersion is null)
            || (card.PolicyId is null) != (card.PolicyDensityGramsPerCubicCentimetre is null)
            || card.PolicyId == Guid.Empty || card.PolicyVersion is < 1 || card.PolicyDensityGramsPerCubicCentimetre is <= 0m)
            return null;

        return new ProductTheoreticalKilogramsPerUnitEvidenceV1(companyId, productId, unitId, kind, card.ProductVersion,
            card.FormulaVersion, card.DimensionVersion, card.WeightTableVersion, card.WeightTableSource, card.PolicyId,
            card.PolicyVersion, card.PolicyDensityGramsPerCubicCentimetre, profileId, requested.UnitProfileVersion.Value,
            requested.UnitSourceVersion);
    }

    private static ProductTheoreticalKilogramsPerUnitAnswerV1 Unavailable() =>
        ProductTheoreticalKilogramsPerUnitAnswerV1.Without(ProductTheoreticalKilogramsPerUnitOutcomeV1.Unavailable,
            ProductTheoreticalKilogramsPerUnitCodesV1.Unavailable);
}
