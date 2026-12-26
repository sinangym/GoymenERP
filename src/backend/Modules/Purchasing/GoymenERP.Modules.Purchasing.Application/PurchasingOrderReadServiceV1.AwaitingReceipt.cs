using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// The goods-receipt queue (see <see cref="IPurchaseAwaitingReceiptReadPortV1"/>): the order read's own fence
/// (<c>purchasing.orders.read</c>, company-wide, measured again after every read) and the supplier presentation in ONE batch per page,
/// failing closed like the order list. No N+1: one owner query and one Cari batch per page.
/// </summary>
public sealed partial class PurchasingOrderReadServiceV1 : IPurchasingAwaitingReceiptServiceV1
{
    /// <summary>The page bound of the queue (the open-line reader's).</summary>
    public const int MaximumAwaitingReceiptPageSize = 100;

    private const int MaximumAwaitingReceiptCursorLength = 512;

    public async Task<PurchaseAwaitingReceiptListResponseV1> ListAwaitingReceiptAsync(int pageSize, string? cursor,
        CancellationToken cancellationToken = default)
    {
        if (pageSize is < 1 or > MaximumAwaitingReceiptPageSize || cursor is { Length: 0 or > MaximumAwaitingReceiptCursorLength }
            || cursor is not null && string.IsNullOrWhiteSpace(cursor))
        {
            throw new PurchasingServiceException(400, "validation_failed");
        }

        var (scope, page) = await ReadOwnerAsync(async () =>
        {
            try
            {
                return await awaitingReceipts.ListAsync(pageSize, cursor, cancellationToken);
            }
            catch (ArgumentException)
            {
                // A cursor of another company or one that does not decode is the caller's error, never a position.
                throw new PurchasingServiceException(400, "validation_failed");
            }
        }, cancellationToken);
        if (page.Items.Count == 0)
        {
            return new PurchaseAwaitingReceiptListResponseV1([], page.NextCursor);
        }

        if (page.Items.Any(item => item.CompanyId != scope.CompanyId))
        {
            throw Unavailable();
        }

        var displays = await ReadSupplierDisplaysAsync(scope, page.Items.Select(item => item.SupplierPartyId), scope.CompanyId,
            cancellationToken);
        var products = await ReadQueueProductsAsync(scope, page.Items.Select(item => item.ProductId), cancellationToken);
        return new PurchaseAwaitingReceiptListResponseV1([.. page.Items.Select(item =>
        {
            var (code, name, reason) = products[item.ProductId];
            return new PurchaseAwaitingReceiptItemViewV1(item.OrderId, item.DocumentNumber, item.SupplierPartyId,
                displays[item.SupplierPartyId], item.LineId, item.LineNo, item.ProductId, item.ProductVersion, item.UnitId, item.UnitKind,
                item.Ordered, item.Received, item.Remaining, item.DeliveryDate, code, name, reason);
        })], page.NextCursor);
    }

    /// <summary>
    /// The Product owner's code and name, ONE read per distinct product of the page (at most the page size); a product that cannot be
    /// read keeps its row with the reason instead of a name. The order read is measured again after the reads.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, (string? Code, string? Name, string? Reason)>> ReadQueueProductsAsync(ReadScope scope,
        IEnumerable<Guid> productIds, CancellationToken cancellationToken)
    {
        var answers = new Dictionary<Guid, (string? Code, string? Name, string? Reason)>();
        foreach (var productId in productIds.Distinct())
        {
            if (productDisplays is null)
            {
                answers[productId] = (null, null, PurchaseRequestSourcingProductReasonsV1.DisplayUnavailable);
                continue;
            }

            PurchasingProductDisplayV1? display;
            try
            {
                display = await productDisplays.ReadAsync(scope.CompanyId, productId, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                display = null;
            }

            answers[productId] = display switch
            {
                { Outcome: PurchasingProductDisplayOutcomeV1.Available, Code: { Length: > 0 } code, Name: { Length: > 0 } name }
                    when display.ProductId == productId && !string.IsNullOrWhiteSpace(code) && !string.IsNullOrWhiteSpace(name)
                    => (code, name, null),
                { Outcome: PurchasingProductDisplayOutcomeV1.Forbidden } => (null, null, PurchaseRequestSourcingProductReasonsV1.DisplayForbidden),
                { Outcome: PurchasingProductDisplayOutcomeV1.NotFound } => (null, null, PurchaseRequestSourcingProductReasonsV1.NotFound),
                _ => (null, null, PurchaseRequestSourcingProductReasonsV1.DisplayUnavailable),
            };
        }

        await RequireStillAsync(scope, cancellationToken);
        return answers;
    }
}
