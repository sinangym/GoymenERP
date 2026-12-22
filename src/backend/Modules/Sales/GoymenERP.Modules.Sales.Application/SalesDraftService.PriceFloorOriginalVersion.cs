using System.Globalization;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Sales.Application;

public sealed partial class SalesDraftService
{
    public async Task<SalesPriceFloorOriginalVersionReadResultV1> ReadPriceFloorOriginalVersionAsync(Guid draftId, string expectedVersion,
        Func<CancellationToken, Task> freshConsumerFence, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(freshConsumerFence); cancellationToken.ThrowIfCancellationRequested();
        Scope? scope = null; var permission = bindings.PriceFloorExceptionApprovePermission;
        try
        {
            scope = await RequireAsync(permission, cancellationToken); await Fence(cancellationToken);
            if (draftId == Guid.Empty || !long.TryParse(expectedVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
                || version < 1 || version == long.MaxValue || version.ToString(CultureInfo.InvariantCulture) != expectedVersion)
                return new(SalesPriceFloorDecisionReadStateV1.Unavailable, null);
            if (store is not ISalesPriceFloorDecisionReadStoreV1 reader) return new(SalesPriceFloorDecisionReadStateV1.Unavailable, null);
            var result = await reader.ReadPriceFloorOriginalVersionAsync(draftId, version, scope.ActorId, Fence, cancellationToken);
            await Fence(cancellationToken);
            if (result is { State: SalesPriceFloorDecisionReadStateV1.NotFound, Receipt: null }) return result;
            if (await HidesDraftAsync(scope, permission, draftId, cancellationToken)) return new(SalesPriceFloorDecisionReadStateV1.NotFound, null);
            if (result is not { State: SalesPriceFloorDecisionReadStateV1.Found, Receipt: { } receipt }
                || receipt.CompanyId != scope.CompanyId || receipt.DraftId != draftId || receipt.ActorId != scope.ActorId
                || receipt.ExpectedVersion != version || receipt.ResultVersion != version + 1
                || receipt.OriginalDecisionDigest != SalesPriceFloorDecisionDigestsV1.OriginalDecisionDigest(receipt))
                return new(SalesPriceFloorDecisionReadStateV1.Unavailable, null);
            // No current pending maker/price/row is read: original SoD is already in the genuine immutable receipt.
            return result;
        }
        catch (OperationCanceledException) { throw; }
        catch (SalesDraftServiceException failure) when (failure.Status is 401 or 403)
        { return new(SalesPriceFloorDecisionReadStateV1.Denied, null); }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException or System.Text.Json.JsonException
            or SalesDraftServiceException or SalesDraftStoreException or System.Data.Common.DbException or TimeoutException)
        { return new(SalesPriceFloorDecisionReadStateV1.Unavailable, null); }

        async Task Fence(CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); scope = await RequireStillAsync(scope!, permission, token);
            await freshConsumerFence(token); token.ThrowIfCancellationRequested();
            scope = await RequireStillAsync(scope, permission, token); token.ThrowIfCancellationRequested();
        }
    }
}
