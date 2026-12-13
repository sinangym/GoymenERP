using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using ProductContracts = GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// Host-owned translation from Purchasing's command-time consumer port to Product's owner contract.
/// It grants nothing and never turns an owner failure into a positive selection.
/// </summary>
public class ProductPurchaseEligibilityPort(ProductContracts.IProductPurchaseEligibilityV1 products)
    : IProductPurchaseEligibilityPortV1
{
    public async Task<ProductPurchaseEligibilityAnswerV1> EvaluateAsync(
        ProductPurchaseSelectionV1 selection,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var answer = await products.EvaluateAsync(
                new ProductContracts.ProductPurchaseSelectionV1(
                    selection.ProductId,
                    selection.ExpectedProductVersion,
                    selection.UnitId,
                    selection.EffectiveOn),
                cancellationToken);

            if (answer.Snapshot is { } snapshot
                && answer.Errors.Count == 0
                && !string.IsNullOrWhiteSpace(snapshot.ProductVersion))
            {
                return new(ProductPurchaseEligibilityOutcomeV1.Eligible, snapshot.ProductVersion, [], snapshot.IsService);
            }

            if (answer.Snapshot is null && answer.Errors.Count > 0)
            {
                return new(
                    ProductPurchaseEligibilityOutcomeV1.Refused,
                    null,
                    answer.Errors.Select(error => new PurchasingFieldError(error.Field, error.Code)).ToArray());
            }

            return Unavailable();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ProductContracts.ProductOperationException exception) when (
            exception.StatusCode == StatusCodes.Status403Forbidden)
        {
            return Denied();
        }
        catch (SettingsPrerequisiteException exception) when (
            string.Equals(exception.Code, "settings_access_denied", StringComparison.Ordinal))
        {
            return Denied();
        }
        catch (Exception)
        {
            return Unavailable();
        }
    }

    private static ProductPurchaseEligibilityAnswerV1 Denied() =>
        new(ProductPurchaseEligibilityOutcomeV1.Denied, null, []);

    private static ProductPurchaseEligibilityAnswerV1 Unavailable() =>
        new(ProductPurchaseEligibilityOutcomeV1.Unavailable, null, []);
}

/// <summary>Same owner translation, bound only to ALS-D131's dedicated Product surface; no general-read alias.</summary>
public sealed class ProductUnorderedAcceptanceEligibilityPort : ProductPurchaseEligibilityPort, IPurchaseUnorderedProductEligibilityPortV1
{
    private readonly ProductContracts.IProductUnorderedAcceptanceSelectionV1 unordered;
    public ProductUnorderedAcceptanceEligibilityPort(ProductContracts.IProductUnorderedAcceptanceSelectionV1 products) : base(products) => unordered = products;
    public async Task<PurchaseUnorderedBaseUnitEligibilityV1> EvaluateBaseUnitAsync(ProductPurchaseSelectionV1 selection, CancellationToken token = default)
    {
        try
        {
            var answer = await unordered.EvaluateBaseUnitAsync(new(selection.ProductId, selection.ExpectedProductVersion, selection.EffectiveOn), token);
            if (answer is { Snapshot: { } source, Errors.Count: 0 }
                && source.Category == ProductContracts.ProductStockCategoryV2.StockableNonSteelMaterial
                && source.CompanyId != Guid.Empty && source.ProductId == selection.ProductId && source.ProductVersion == selection.ExpectedProductVersion
                && source.UnitId == selection.UnitId && source.EffectiveOn == selection.EffectiveOn && source.FamilyId != Guid.Empty
                && !string.IsNullOrWhiteSpace(source.FamilyRuleSet) && !string.IsNullOrWhiteSpace(source.FamilySourceRef)
                && source.TemplateId != Guid.Empty && !string.IsNullOrWhiteSpace(source.TemplateVersion))
                return new(ProductPurchaseEligibilityOutcomeV1.Eligible, new(source.CompanyId, source.ProductId, source.ProductVersion,
                    source.UnitId, source.UnitProfileId, source.UnitProfileVersion, source.QuantityScale, source.IsKilogram, source.EffectiveOn), []);
            if (answer is { Snapshot: null, Errors.Count: > 0 })
                return new(ProductPurchaseEligibilityOutcomeV1.Refused, null, answer.Errors.Select(x => new PurchasingFieldError(x.Field, x.Code)).ToArray());
            return new(ProductPurchaseEligibilityOutcomeV1.Unavailable, null, []);
        }
        catch (OperationCanceledException) { throw; }
        catch (ProductContracts.ProductOperationException error) when (error.StatusCode == 403)
        { return new(ProductPurchaseEligibilityOutcomeV1.Denied, null, []); }
        catch (SettingsPrerequisiteException error) when (error.Code == "settings_access_denied")
        { return new(ProductPurchaseEligibilityOutcomeV1.Denied, null, []); }
        catch { return new(ProductPurchaseEligibilityOutcomeV1.Unavailable, null, []); }
    }
}
