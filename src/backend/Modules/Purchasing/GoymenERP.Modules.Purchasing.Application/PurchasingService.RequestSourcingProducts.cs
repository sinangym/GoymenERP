using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// UX: each sourcing line names its product (code, name) and, when the purchase eligibility owner answers
/// it purchasable in the line's unit today, the version an order line would use. One display read per distinct product and one
/// eligibility read per distinct product and unit, each fenced on the Purchasing read. Any owner failure only leaves that field
/// null with its reason: the sourcing numbers are never refused for a name.
/// </summary>
public sealed partial class PurchasingService
{
    private IPurchasingProductDisplayPortV1? productDisplays;

    /// <summary>Composes the product identity read of the sourcing view (null leaves the lines without code and name).</summary>
    public PurchasingService WithProductDisplays(IPurchasingProductDisplayPortV1? source)
    {
        productDisplays = source;
        return this;
    }

    private async Task<IReadOnlyList<PurchaseRequestLineSourcingViewV1>> WithProductsAsync(Scope scope,
        IReadOnlyList<PurchaseRequestLineSourcingViewV1> lines, CancellationToken cancellationToken)
    {
        var permission = bindings.ReadPermission;
        var displays = new Dictionary<Guid, PurchasingProductDisplayV1?>();
        foreach (var productId in lines.Select(line => line.ProductId).Distinct())
        {
            displays[productId] = await DisplayAsync(scope, permission, productId, cancellationToken);
        }

        var today = BusinessDateOf(timeProvider.GetUtcNow());
        var eligibility = new Dictionary<(Guid Product, Guid Unit), (string? Version, string? Reason)>();
        foreach (var (productId, unitId) in lines.Select(line => (line.ProductId, line.UnitId)).Distinct())
        {
            var display = displays[productId];
            eligibility[(productId, unitId)] = display switch
            {
                null => (null, PurchaseRequestSourcingProductReasonsV1.DisplayUnavailable),
                { Outcome: PurchasingProductDisplayOutcomeV1.Forbidden } => (null, PurchaseRequestSourcingProductReasonsV1.DisplayForbidden),
                { Outcome: PurchasingProductDisplayOutcomeV1.NotFound } => (null, PurchaseRequestSourcingProductReasonsV1.NotFound),
                { Outcome: PurchasingProductDisplayOutcomeV1.Available, ProductVersion: { } version } =>
                    await EligibleAsync(scope, permission, productId, version, unitId, today, cancellationToken),
                _ => (null, PurchaseRequestSourcingProductReasonsV1.DisplayUnavailable),
            };
        }

        return [.. lines.Select(line =>
        {
            var display = displays[line.ProductId] is { Outcome: PurchasingProductDisplayOutcomeV1.Available } shown ? shown : null;
            var (version, reason) = eligibility[(line.ProductId, line.UnitId)];
            return line with { ProductCode = display?.Code, ProductName = display?.Name, PurchasableProductVersion = version,
                ProductUnavailableReason = reason };
        })];
    }

    private async Task<PurchasingProductDisplayV1?> DisplayAsync(Scope scope, string? permission, Guid productId,
        CancellationToken cancellationToken)
    {
        if (productDisplays is not { } source)
        {
            return null;
        }

        try
        {
            var answer = await GuardedAsync(scope, permission, () => source.ReadAsync(scope.CompanyId, productId, cancellationToken),
                cancellationToken);
            return answer is null || answer.ProductId != productId
                || answer.Outcome == PurchasingProductDisplayOutcomeV1.Available
                    && (string.IsNullOrWhiteSpace(answer.Code) || string.IsNullOrWhiteSpace(answer.Name)
                        || string.IsNullOrWhiteSpace(answer.ProductVersion))
                ? null : answer;
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or PurchasingServiceException))
        {
            return null;
        }
    }

    private async Task<(string? Version, string? Reason)> EligibleAsync(Scope scope, string? permission, Guid productId,
        string version, Guid unitId, DateOnly today, CancellationToken cancellationToken)
    {
        if (products is not { } source)
        {
            return (null, PurchaseRequestSourcingProductReasonsV1.EligibilityUnavailable);
        }

        ProductPurchaseEligibilityAnswerV1? answer;
        try
        {
            answer = await GuardedAsync(scope, permission,
                () => source.EvaluateAsync(new ProductPurchaseSelectionV1(productId, version, unitId, today), cancellationToken),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or PurchasingServiceException))
        {
            return (null, PurchaseRequestSourcingProductReasonsV1.EligibilityUnavailable);
        }

        return answer switch
        {
            { Outcome: ProductPurchaseEligibilityOutcomeV1.Eligible, ProductVersion: { } eligible } when !string.IsNullOrWhiteSpace(eligible) =>
                (eligible, null),
            { Outcome: ProductPurchaseEligibilityOutcomeV1.Refused, Errors: { Count: > 0 } errors }
                when errors.FirstOrDefault(error => !string.IsNullOrWhiteSpace(error?.Code)) is { } first => (null, first.Code),
            { Outcome: ProductPurchaseEligibilityOutcomeV1.Denied } => (null, PurchaseRequestSourcingProductReasonsV1.SelectionDenied),
            _ => (null, PurchaseRequestSourcingProductReasonsV1.EligibilityUnavailable),
        };
    }
}
