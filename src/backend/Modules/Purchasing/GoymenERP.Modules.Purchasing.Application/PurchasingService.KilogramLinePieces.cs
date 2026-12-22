using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// AG-020 / KIM-D66 / KIM-D128 (KLN-D119): the counted pieces of a KILOGRAM order line's delivery. The price, the order remainder
/// and the acceptance stay in kilograms; the pieces go to the stock label beside the kilograms, so pipes bought by weight can later
/// be reserved, shipped and counted in pieces. The count is the user's; it is never derived from the kilograms.
/// </summary>
public sealed partial class PurchasingService
{
    /// <summary>Whether the product card has the ADET unit (then the count is needed). Unwired or unreadable is 503, denied 403.</summary>
    private async Task<bool> PieceCountRequiredAsync(Scope scope, string? permission, Guid productId, CancellationToken cancellationToken)
    {
        var port = productPieceUnits ?? throw ReceiptUnavailable();
        return await GuardedAsync(scope, permission, () => port.ReadAsync(productId, cancellationToken), cancellationToken) switch
        {
            PurchaseProductPieceUnitAnswerV1.OnCard => true,
            PurchaseProductPieceUnitAnswerV1.NotOnCard => false,
            PurchaseProductPieceUnitAnswerV1.Denied => throw new PurchasingServiceException(403, "forbidden"),
            _ => throw ReceiptUnavailable(),
        };
    }

    /// <summary>The refusal of a missing or an unexpected count; null when the count fits the card.</summary>
    private static PurchasingServiceException? PieceCountRefusal(bool required, params (int? Pieces, string Field)[] counts)
    {
        var wrong = counts.Where(count => count.Pieces is null == required).ToArray();
        if (wrong.Length == 0) return null;
        var code = required ? PurchaseGoodsReceiptCodesV1.PieceCountRequired : PurchaseGoodsReceiptCodesV1.PieceCountNotExpected;
        return new PurchasingServiceException(400, code, [.. wrong.Select(count => new PurchasingFieldError(count.Field, code))]);
    }

    /// <summary>
    /// The weighed kilograms against the counted pieces × the Product owner's kg per piece, under the Ayarlar tolerance. Only a
    /// warning (BS-16/BS-17), so a card without a kg per piece, an unreadable source or a policy that cannot be used gives no
    /// comparison instead of stopping the delivery. A revoked authority still stops it.
    /// </summary>
    private async Task<PurchaseGoodsReceiptPieceKilogramsV1?> CompareCountedPiecesAsync(Scope scope, string? permission, Guid productId,
        DateOnly effectiveOn, long pieces, decimal measuredKg, CancellationToken cancellationToken)
    {
        if (theoreticalKilograms is not { } port || pieces is < 1 or > int.MaxValue) return null;
        try
        {
            var answer = await GuardedAsync(scope, permission,
                () => port.ReadAsync(productId, SettingsUnitIdentitiesV1.Piece, effectiveOn, cancellationToken),
                cancellationToken);
            if (answer is not { Outcome: PurchaseTheoreticalKilogramsPerUnitOutcomeV1.Found, KilogramsPerUnit: { } perUnit and > 0m }) return null;
            var theoretical = PurchasePieceKilograms.TheoreticalKilograms(pieces, perUnit);
            return theoretical <= 0m ? null : new PieceReceiptFacts((int)pieces, perUnit, theoretical, measuredKg)
                .Compare(await ReadReceiptPolicyAsync(scope, permission, cancellationToken));
        }
        catch (OperationCanceledException) { throw; }
        catch (PurchasingServiceException exception) when (exception.Status == 403) { throw; }
        catch (Exception exception) when (exception is not UnauthorizedAccessException) { return null; }
    }

    /// <summary>A recorded comparison of a kilogram line belongs to this receipt: the same counted pieces and weighed kilograms.</summary>
    private static bool DescribesCount(RecordPurchaseGoodsReceiptV1 request, PurchaseGoodsReceiptPieceKilogramsV1? recorded) => recorded is null
        || recorded.PieceCount == request.PieceCount && recorded.MeasuredQuantityKg == request.MeasuredQuantityKg;
}
