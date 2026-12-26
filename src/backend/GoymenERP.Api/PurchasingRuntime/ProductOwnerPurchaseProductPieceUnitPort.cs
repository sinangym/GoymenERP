using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.PurchasingRuntime;

/// <summary>
/// AG-020 / KIM-D128 host adapter: reads the current card's own unit list from the Product owner's purchase record reader and
/// answers only whether the ADET unit is among them. The weight table, dimensions and unit profiles are not asked: a card with an
/// incomplete coefficient source still has (or has not) the unit, and an old kilogram receipt must not start failing because of it.
/// </summary>
public sealed class ProductOwnerPurchaseProductPieceUnitPort(IProductPurchaseRecordReader records, ICompanyContext company,
    ICurrentUser user) : IPurchaseProductPieceUnitPortV1
{
    public async Task<PurchaseProductPieceUnitAnswerV1> ReadAsync(Guid productId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Scope() is not { } scope) return PurchaseProductPieceUnitAnswerV1.Denied;
        if (productId == Guid.Empty) return PurchaseProductPieceUnitAnswerV1.Unavailable;
        ProductStoredRecord? card;
        try { card = await records.ReadAsync(scope, productId, cancellationToken); }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return Scope() == scope ? PurchaseProductPieceUnitAnswerV1.Unavailable : PurchaseProductPieceUnitAnswerV1.Denied; }
        if (Scope() != scope) return PurchaseProductPieceUnitAnswerV1.Denied;
        if (card is null || card.Id != productId) return PurchaseProductPieceUnitAnswerV1.Unavailable;
        var units = card.RestoreReferences().Units;
        return new[] { units?.Stock, units?.Purchase, units?.Sales, units?.Price, units?.Production, units?.Package }
            .Contains(SettingsUnitIdentitiesV1.Piece)
            ? PurchaseProductPieceUnitAnswerV1.OnCard : PurchaseProductPieceUnitAnswerV1.NotOnCard;
    }

    private ProductPurchaseReadScope? Scope() => user.IsAuthenticated && !string.IsNullOrWhiteSpace(user.UserId) && company.IsResolved
        && company.CompanyId != Guid.Empty && user.CanAccessCompany(company.CompanyId) ? new(company.CompanyId, user.UserId) : null;
}
